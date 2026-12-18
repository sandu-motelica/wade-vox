using System.Diagnostics;
using VDS.RDF;
using VDS.RDF.Query;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Security;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Reasoning;

/// <summary>
/// Materializes a small, documented set of SKOS entailments into a collection's own
/// named graph.
///
/// <para><b>Why materialize rather than configure a reasoner.</b> Fuseki can attach a
/// Jena reasoner to a dataset, which would be far less code. It is the wrong choice
/// here, and not for performance reasons. A dataset-level reasoner operates over the
/// union of named graphs, and the union is precisely what this project's authorization
/// model refuses to query, because it merges every user's collection into one. A
/// reasoner there could derive a triple in one user's collection from a triple in
/// another's: the inference layer would become a cross-collection disclosure channel
/// that no endpoint check could see, because the leak would already be in the store.
/// Running the rules per graph keeps every entailment inside the graph whose data
/// produced it.</para>
///
/// <para><b>Why the entailments are asserted rather than computed per query.</b> Two
/// of these four could be expressed as SPARQL property paths at read time. Asserting
/// them means ordinary queries see the hierarchy without each one having to remember
/// to write <c>skos:broader+</c>, and — more useful in review — the entailments are
/// visible in the data, so they can be read, counted and disputed rather than trusted.</para>
///
/// <para><b>Every inferred triple is marked.</b> Alongside the plain triple, a reified
/// statement records which rule produced it and when. Without that marking, recomputing
/// entailments would be indistinguishable from deleting statements a person made, and
/// an export would present derived triples as though a curator had asserted them.</para>
/// </summary>
public sealed class InferenceService
{
    private readonly IRdfStore _store;
    private readonly VoxVocabulary _vocabulary;
    private readonly ILogger<InferenceService> _logger;
    private readonly IReadOnlyList<Rule> _rules;

    /// <summary>
    /// A fixed point is normally reached in two passes: r02 consumes what r01 produced,
    /// r04 consumes what r02 produced. The cap exists so that cyclic data cannot spin
    /// here; the rules themselves filter self-loops, but a cap is cheaper than trusting
    /// that every future rule will.
    /// </summary>
    private const int MaximumRounds = 5;

    public InferenceService(
        IRdfStore store, VoxVocabulary vocabulary, string rulesDirectory,
        ILogger<InferenceService> logger)
    {
        _store = store;
        _vocabulary = vocabulary;
        _logger = logger;
        _rules = LoadRules(rulesDirectory);
    }

    public IReadOnlyList<Rule> Rules => _rules;

    /// <summary>
    /// Runs every rule against one graph until nothing new is produced, and writes
    /// the results back into that same graph.
    /// </summary>
    public async Task<InferenceReport> MaterializeAsync(
        Uri namedGraph, CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        var scope = GraphScope.Of(namedGraph);
        var perRule = new Dictionary<string, int>(StringComparer.Ordinal);
        var rounds = 0;
        var total = 0;

        for (; rounds < MaximumRounds; rounds++)
        {
            var addedThisRound = 0;

            foreach (var rule in _rules)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var inferred = await _store.ConstructAsync(
                    rule.QueryName, SparqlParameters.Empty, scope, cancellationToken);

                if (inferred.Triples.Count == 0) continue;

                // The rules already exclude what is present, so anything returned here
                // is new. Marking happens in the same graph, in one insert, so a crash
                // cannot leave a derived triple without its provenance.
                var payload = WithProvenance(inferred, rule);
                await _store.InsertAsync(payload, namedGraph, cancellationToken);

                addedThisRound += inferred.Triples.Count;
                perRule[rule.Name] = perRule.GetValueOrDefault(rule.Name) + inferred.Triples.Count;
            }

            total += addedThisRound;
            if (addedThisRound == 0) break;
        }

        var elapsed = Stopwatch.GetElapsedTime(started);

        _logger.LogInformation(
            "Materialized {Count} inferred triple(s) in {Graph} over {Rounds} round(s) in {Ms} ms",
            total, namedGraph, rounds + 1, (int)elapsed.TotalMilliseconds);

        return new InferenceReport(total, rounds + 1, perRule, (int)elapsed.TotalMilliseconds);
    }

    /// <summary>
    /// Retracts what the rules produced, then materializes again from the assertions
    /// as they now stand, and records that the two are back in step.
    ///
    /// <para>Recomputation is retract-then-redo rather than an incremental update.
    /// Working out which entailments a single edit invalidated means maintaining a
    /// dependency graph between derived triples and the triples they came from, which
    /// is a great deal of machinery to get subtly wrong; recomputing a collection is
    /// a few hundred milliseconds and is obviously correct. The cost is that a refresh
    /// is not free, which is why it is a request rather than something that happens on
    /// every write.</para>
    /// </summary>
    public async Task<InferenceReport> RefreshAsync(
        Uri namedGraph, Uri collection, CancellationToken cancellationToken = default)
    {
        var retracted = await _store.DeleteInferredAsync(namedGraph, cancellationToken);
        var report = await MaterializeAsync(namedGraph, cancellationToken);

        await MarkFreshAsync(namedGraph, collection, cancellationToken);

        _logger.LogInformation(
            "Refreshed {Graph}: retracted {Retracted}, derived {Added}",
            namedGraph, retracted, report.TriplesAdded);

        return report with { TriplesRetracted = retracted };
    }

    /// <summary>
    /// Retracts every entailment in a graph without deriving new ones, and records
    /// that the collection now has none.
    ///
    /// Used when an assertion is deleted. A deletion can invalidate any number of
    /// entailments -- a concept removed from the middle of a hierarchy invalidates
    /// every transitive edge through it -- and an entailment left standing after its
    /// premise is gone is a false statement, not merely an out-of-date one. Removing
    /// them all is the only response that is certainly correct without recomputing
    /// inside the delete request.
    /// </summary>
    public async Task<int> RetractAsync(
        Uri namedGraph, Uri collection, CancellationToken cancellationToken = default)
    {
        var retracted = await _store.DeleteInferredAsync(namedGraph, cancellationToken);

        // Marked stale rather than fresh: the collection now holds no entailments at
        // all, which is not the same as holding current ones.
        await MarkStaleAsync(namedGraph, collection, cancellationToken);
        return retracted;
    }

    /// <summary>
    /// Records that an assertion changed and the entailments have not caught up.
    ///
    /// Deliberately one small write, so it can sit on the write path of every request
    /// that adds concepts without making those requests wait for a reasoner.
    /// </summary>
    public async Task MarkStaleAsync(
        Uri namedGraph, Uri collection, CancellationToken cancellationToken = default)
    {
        await _store.DeletePropertyAsync(
            collection, _vocabulary.InferencesStaleSince, namedGraph, cancellationToken);

        var marker = new Graph();
        _vocabulary.ApplyPrefixes(marker);
        marker.Assert(
            marker.CreateUriNode(collection),
            marker.CreateUriNode(_vocabulary.InferencesStaleSince),
            marker.CreateLiteralNode(Timestamp(), new Uri(Ns.Xsd + "dateTime")));

        await _store.InsertAsync(marker, namedGraph, cancellationToken);
    }

    /// <summary>Records that the entailments are current, clearing any stale marker.</summary>
    private async Task MarkFreshAsync(
        Uri namedGraph, Uri collection, CancellationToken cancellationToken)
    {
        await _store.DeletePropertyAsync(
            collection, _vocabulary.InferencesStaleSince, namedGraph, cancellationToken);
        await _store.DeletePropertyAsync(
            collection, _vocabulary.InferencesMaterializedAt, namedGraph, cancellationToken);

        var marker = new Graph();
        _vocabulary.ApplyPrefixes(marker);
        marker.Assert(
            marker.CreateUriNode(collection),
            marker.CreateUriNode(_vocabulary.InferencesMaterializedAt),
            marker.CreateLiteralNode(Timestamp(), new Uri(Ns.Xsd + "dateTime")));

        await _store.InsertAsync(marker, namedGraph, cancellationToken);
    }

    /// <summary>
    /// Whether a collection's entailments are current, and how many it holds.
    /// </summary>
    public async Task<InferenceFreshness> FreshnessAsync(
        Uri namedGraph, Uri collection, CancellationToken cancellationToken = default)
    {
        var results = await _store.SelectAsync(
            "q23-inference-status",
            SparqlParameters.Empty.WithUri("collection", collection),
            GraphScope.Of(namedGraph),
            cancellationToken);

        if (results.Results.Count == 0)
            return new InferenceFreshness(null, null, 0);

        var row = results.Results[0];

        return new InferenceFreshness(
            Text(row, "materializedAt"),
            Text(row, "staleSince"),
            int.TryParse(Text(row, "inferredTriples"), out var count) ? count : 0);

        static string? Text(ISparqlResult row, string name) =>
            row.TryGetBoundValue(name, out var node) && node is ILiteralNode literal
                ? literal.Value
                : null;
    }

    private static string Timestamp() =>
        DateTimeOffset.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

    /// <summary>
    /// Counts what each rule *would* add, without writing anything.
    ///
    /// This is what makes a before/after demonstration possible without mutating the
    /// store first, and it is also how the tests assert that a rule fires on data
    /// designed to trigger it.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, int>> PreviewAsync(
        Uri namedGraph, CancellationToken cancellationToken = default)
    {
        var scope = GraphScope.Of(namedGraph);
        var preview = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var rule in _rules)
        {
            var inferred = await _store.ConstructAsync(
                rule.QueryName, SparqlParameters.Empty, scope, cancellationToken);
            preview[rule.Name] = inferred.Triples.Count;
        }

        return preview;
    }

    /// <summary>
    /// Adds the reified marking to the triples a rule produced.
    ///
    /// The plain triple goes in so that every existing query sees it with no change.
    /// The reification goes in beside it so the triple can later be found as derived.
    /// Only IRI-valued triples are marked: all four rules relate concepts to concepts,
    /// and the shape requires IRI subject, predicate and object, so a literal here
    /// would be a sign that a rule did something unintended rather than a case to
    /// handle.
    /// </summary>
    private IGraph WithProvenance(IGraph inferred, Rule rule)
    {
        var output = new Graph();
        _vocabulary.ApplyPrefixes(output);

        var now = DateTimeOffset.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
        var dateTime = new Uri(Ns.Xsd + "dateTime");

        var inferredBy = output.CreateUriNode(_vocabulary.InferredBy);
        var generatedAt = output.CreateUriNode(new Uri(Ns.Prov + "generatedAtTime"));
        var statementType = output.CreateUriNode(new Uri(Ns.Rdf + "Statement"));
        var rdfType = output.CreateUriNode(new Uri(Ns.Rdf + "type"));
        var rdfSubject = output.CreateUriNode(new Uri(Ns.Rdf + "subject"));
        var rdfPredicate = output.CreateUriNode(new Uri(Ns.Rdf + "predicate"));
        var rdfObject = output.CreateUriNode(new Uri(Ns.Rdf + "object"));
        var ruleNode = output.CreateUriNode(rule.Uri);

        foreach (var triple in inferred.Triples)
        {
            // Nodes are graph-independent in dotNetRDF 3, so the triple is asserted
            // into the output graph as it stands.
            output.Assert(triple);

            if (triple.Subject is not IUriNode s || triple.Predicate is not IUriNode p ||
                triple.Object is not IUriNode o)
            {
                _logger.LogWarning(
                    "Rule {Rule} produced a non-IRI triple, which is left unmarked: {Triple}",
                    rule.Name, triple);
                continue;
            }

            // The statement IRI is derived from the triple it describes, so running
            // the rules twice produces the same IRI rather than a second marking of
            // the same fact.
            var statement = output.CreateUriNode(_vocabulary.Id(
                "inference-" + VoxUri.Deterministic("", $"{s.Uri}|{p.Uri}|{o.Uri}|{rule.Name}")));

            output.Assert(statement, rdfType, statementType);
            output.Assert(statement, rdfSubject, output.CreateUriNode(s.Uri));
            output.Assert(statement, rdfPredicate, output.CreateUriNode(p.Uri));
            output.Assert(statement, rdfObject, output.CreateUriNode(o.Uri));
            output.Assert(statement, inferredBy, ruleNode);
            output.Assert(statement, generatedAt, output.CreateLiteralNode(now, dateTime));
        }

        return output;
    }

    /// <summary>
    /// Reads the rule files so the set of rules is what is on disk, not a list in
    /// code that has to be kept in step with it.
    /// </summary>
    private List<Rule> LoadRules(string rulesDirectory)
    {
        if (!Directory.Exists(rulesDirectory))
            throw new DirectoryNotFoundException($"No rules directory at '{rulesDirectory}'.");

        var rules = Directory.EnumerateFiles(rulesDirectory, "*.rq")
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => Path.GetFileNameWithoutExtension(path))
            .Select(name => new Rule(name, name, RuleUriFor(name)))
            .ToList();

        if (rules.Count == 0)
            throw new InvalidOperationException($"No rule files found in '{rulesDirectory}'.");

        _logger.LogInformation("Loaded {Count} inference rule(s): {Rules}",
            rules.Count, string.Join(", ", rules.Select(r => r.Name)));

        return rules;
    }

    /// <summary>
    /// Maps a file name to the vox:Rule it implements. The mapping is explicit rather
    /// than derived from the file name, so renaming a file cannot silently detach the
    /// rule from the term that documents it.
    /// </summary>
    private Uri RuleUriFor(string fileName) => fileName switch
    {
        "r01-broader-narrower-inverse" => _vocabulary.RuleBroaderNarrowerInverse,
        "r02-broader-transitive" => _vocabulary.RuleBroaderTransitive,
        "r03-related-symmetric" => _vocabulary.RuleRelatedSymmetric,
        "r04-scheme-membership" => _vocabulary.RuleSchemeMembership,
        _ => throw new InvalidOperationException(
            $"Rule file '{fileName}' has no vox:Rule term. Add one to semantic/ontology/vox.ttl " +
            "and map it here, so the inference it produces can be explained."),
    };
}

/// <summary>One rule: its file, its name, and the ontology term describing it.</summary>
public sealed record Rule(string Name, string QueryName, Uri Uri);

/// <summary>
/// Whether a collection's entailments are in step with its assertions.
/// <paramref name="StaleSince"/> null means they are.
/// </summary>
public sealed record InferenceFreshness(
    string? MaterializedAt, string? StaleSince, int InferredTriples)
{
    public bool IsStale => StaleSince is not null;
}

/// <summary>What one materialization run did.</summary>
public sealed record InferenceReport(
    int TriplesAdded, int Rounds, IReadOnlyDictionary<string, int> ByRule, int ElapsedMilliseconds)
{
    /// <summary>
    /// How many entailments were removed before these were derived. Zero for a plain
    /// materialization; a refresh sets it, so a caller can tell "nothing to do" apart
    /// from "replaced what was there".
    /// </summary>
    public int TriplesRetracted { get; init; }
}
