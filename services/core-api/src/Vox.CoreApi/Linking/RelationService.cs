using System.ComponentModel.DataAnnotations;
using VDS.RDF;
using VDS.RDF.Query;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Reasoning;
using Vox.CoreApi.Security;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Linking;

/// <summary>
/// Relations between the concepts of one collection: suggesting them from the public
/// taxonomy, adding, refusing and removing them.
///
/// A hierarchy relation is always stored as skos:broader on the narrower concept, whichever
/// side the user stated it from. The reasoner derives the other direction, and it runs at
/// the end of every change here, so the other concept shows the relation at once.
/// </summary>
public sealed class RelationService(
    IRdfStore store, VoxVocabulary vocabulary, ShaclValidator validator, InferenceService inference)
{
    private static readonly Uri Broader = new(Ns.Skos + "broader");
    private static readonly Uri Related = new(Ns.Skos + "related");

    /// <summary>What the public taxonomy states between concepts already in the collection.</summary>
    public async Task<IReadOnlyList<RelationSuggestion>> SuggestAsync(
        string collectionId, Uri graph, string language, CancellationToken cancellationToken = default)
    {
        var results = await store.SelectAsync(
            "q30-relation-suggestions",
            SparqlParameters.Empty.WithUri("scheme", vocabulary.Id(collectionId)).WithLanguage("lang", language),
            GraphScope.Of(graph, vocabulary.PublicTaxonomyGraph), cancellationToken);

        return results.Results.Select(row => new RelationSuggestion(
            row["subject"].ToString(), Text(row, "subjectLabel"), "broader",
            row["object"].ToString(), Text(row, "objectLabel"),
            MatchedByName: Text(row, "subjectMatch") == "label" || Text(row, "objectMatch") == "label")).ToList();
    }

    /// <summary>
    /// Adds relations the user chose. One that contradicts the hierarchy is skipped and
    /// counted, so accepting many suggestions does not fail because of one.
    /// </summary>
    public async Task<RelationOutcome> AcceptAsync(
        string collectionId, Uri graph, IEnumerable<RelationInput> relations, Uri owner,
        CancellationToken cancellationToken = default)
    {
        var requested = relations.Select(Normalize).Distinct().ToList();
        var context = await ContextAsync(collectionId, graph, requested, cancellationToken);
        var existing = await ExistingAsync(collectionId, graph, cancellationToken);

        // Where a relation came from is looked up here, never taken from the request.
        var fromTaxonomy = (await SuggestAsync(collectionId, graph, "en", cancellationToken))
            .Select(s => new Relation(new Uri(s.SubjectUri), true, new Uri(s.ObjectUri))).ToHashSet();

        var payload = new Graph();
        vocabulary.ApplyPrefixes(payload);
        var added = new List<Relation>();
        var conflicts = 0;

        foreach (var relation in requested.Where(r => !existing.Contains(r)))
        {
            if (!existing.TryAdd(relation))
            {
                conflicts++;
                continue;
            }

            payload.Assert(payload.CreateUriNode(relation.Subject),
                payload.CreateUriNode(relation.Predicate), payload.CreateUriNode(relation.Object));
            vocabulary.MarkAsserted(payload, relation.Subject, relation.Predicate, relation.Object, owner,
                fromTaxonomy.Contains(relation) ? vocabulary.PublicTaxonomyGraph : null);
            added.Add(relation);
        }

        if (added.Count > 0)
        {
            context.Merge(payload);
            await store.AddReferencedConceptsAsync(context, graph, cancellationToken);
            validator.EnsureValid(context);

            // Clears an earlier rejection of the same relation.
            foreach (var relation in added)
                await store.DeleteRelationAsync(
                    relation.Subject, relation.Predicate, relation.Object, graph, cancellationToken);
            await store.InsertAsync(payload, graph, cancellationToken);
            await inference.RefreshAsync(graph, vocabulary.Id(collectionId), cancellationToken);
        }

        return new RelationOutcome(added.Count, conflicts);
    }

    /// <summary>Records that suggestions were refused, so they are not made again.</summary>
    public async Task RejectAsync(
        string collectionId, Uri graph, IEnumerable<RelationInput> relations, Uri owner,
        CancellationToken cancellationToken = default)
    {
        var requested = relations.Select(Normalize).Distinct().ToList();
        await ContextAsync(collectionId, graph, requested, cancellationToken);

        var payload = new Graph();
        vocabulary.ApplyPrefixes(payload);
        foreach (var relation in requested)
            vocabulary.MarkRejected(payload, relation.Subject, relation.Predicate, relation.Object, owner);

        validator.EnsureValid(payload);
        await store.InsertAsync(payload, graph, cancellationToken);
    }

    /// <summary>Removes a relation, given from either side. Returns false if there is none.</summary>
    public async Task<bool> RemoveAsync(
        string collectionId, Uri graph, RelationInput input, CancellationToken cancellationToken = default)
    {
        var relation = Normalize(input);
        var existing = await ExistingAsync(collectionId, graph, cancellationToken);
        if (!existing.Contains(relation)) return false;

        // Both directions, because either of them can be the one that was asserted.
        var inverse = relation.Hierarchy ? new Uri(Ns.Skos + "narrower") : Related;
        await store.DeleteRelationAsync(
            relation.Subject, relation.Predicate, relation.Object, graph, cancellationToken);
        await store.DeleteRelationAsync(relation.Object, inverse, relation.Subject, graph, cancellationToken);
        await inference.RefreshAsync(graph, vocabulary.Id(collectionId), cancellationToken);
        return true;
    }

    /// <summary>
    /// Adds the taxonomy's relations between a concept just copied from it and the terms
    /// that are linked to the same entities. Terms that match only by name stay suggestions.
    /// </summary>
    public async Task RelateCopiedConceptAsync(
        string collectionId, Uri graph, string conceptUri, Uri owner, CancellationToken cancellationToken = default)
    {
        var certain = (await SuggestAsync(collectionId, graph, "en", cancellationToken))
            .Where(s => !s.MatchedByName && (s.SubjectUri == conceptUri || s.ObjectUri == conceptUri))
            .Select(s => new RelationInput(s.SubjectUri, s.Relation, s.ObjectUri)).ToList();

        if (certain.Count > 0)
            await AcceptAsync(collectionId, graph, certain, owner, cancellationToken);
    }

    private static Relation Normalize(RelationInput input)
    {
        var subject = RequireAbsolute(input.SubjectUri);
        var target = RequireAbsolute(input.ObjectUri);
        if (subject == target) throw new ArgumentException("A concept cannot be related to itself.");

        return input.Relation switch
        {
            "broader" => new Relation(subject, true, target),
            "narrower" => new Relation(target, true, subject),
            "related" => new Relation(subject, false, target),
            _ => throw new ArgumentException("relation must be one of: broader, narrower, related."),
        };
    }

    /// <summary>
    /// The stored description of the collection and of every concept named, for validation.
    /// Throws when one of them is not a concept of this collection.
    /// </summary>
    private async Task<Graph> ContextAsync(
        string collectionId, Uri graph, IReadOnlyList<Relation> relations, CancellationToken cancellationToken)
    {
        var collection = vocabulary.Id(collectionId);
        var context = new Graph();
        context.Merge(await store.DescribeAsync(collection, graph, cancellationToken));

        foreach (var concept in relations.SelectMany(r => new[] { r.Subject, r.Object }).Distinct())
        {
            var stored = await store.DescribeAsync(concept, graph, cancellationToken);
            var membership = new Triple(stored.CreateUriNode(concept),
                stored.CreateUriNode(new Uri(Ns.Skos + "inScheme")), stored.CreateUriNode(collection));
            if (!stored.ContainsTriple(membership)) throw new ConceptNotFoundException(concept);
            context.Merge(stored);
        }

        return context;
    }

    private async Task<RelationSet> ExistingAsync(
        string collectionId, Uri graph, CancellationToken cancellationToken)
    {
        var results = await store.SelectAsync(
            "q31-collection-relations",
            SparqlParameters.Empty.WithUri("scheme", vocabulary.Id(collectionId)),
            GraphScope.Of(graph), cancellationToken);

        return new RelationSet(results.Results.Select(row => new Relation(
            ((IUriNode)row["subject"]).Uri,
            Text(row, "relation") == "broader",
            ((IUriNode)row["object"]).Uri)).ToList());
    }

    private static string Text(ISparqlResult row, string name) =>
        row.TryGetBoundValue(name, out var node) && node is ILiteralNode literal ? literal.Value : "";

    private static Uri RequireAbsolute(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
            ? uri
            : throw new ArgumentException($"'{value}' is not an absolute IRI.");

    /// <remarks>
    /// Not compared by predicate IRI: .NET ignores the fragment when it compares two
    /// <see cref="Uri"/>, so skos:broader and skos:related would be equal.
    /// </remarks>
    private sealed record Relation(Uri Subject, bool Hierarchy, Uri Object)
    {
        public Uri Predicate => Hierarchy ? Broader : Related;
    }

    /// <summary>
    /// The relations of a collection, kept consistent with SKOS: the hierarchy has no cycle,
    /// and no two concepts are both related and one above the other (SKOS S27).
    /// </summary>
    private sealed class RelationSet(IReadOnlyCollection<Relation> relations)
    {
        private readonly HashSet<Relation> _relations = relations.ToHashSet();
        private readonly Dictionary<Uri, HashSet<Uri>> _parents = relations.Where(r => r.Hierarchy)
            .GroupBy(r => r.Subject).ToDictionary(g => g.Key, g => g.Select(r => r.Object).ToHashSet());

        public bool Contains(Relation relation) =>
            _relations.Contains(relation)
            || (!relation.Hierarchy
                && _relations.Contains(new Relation(relation.Object, false, relation.Subject)));

        /// <summary>Adds a relation, or returns false and adds nothing if it would conflict.</summary>
        public bool TryAdd(Relation relation)
        {
            if (!relation.Hierarchy)
            {
                if (IsAbove(relation.Object, relation.Subject) || IsAbove(relation.Subject, relation.Object))
                    return false;
                return _relations.Add(relation);
            }

            if (IsAbove(relation.Subject, relation.Object)) return false;

            if (!_parents.TryGetValue(relation.Subject, out var parents))
                _parents[relation.Subject] = parents = [];
            parents.Add(relation.Object);

            if (_relations.Where(r => !r.Hierarchy)
                .Any(r => IsAbove(r.Object, r.Subject) || IsAbove(r.Subject, r.Object)))
            {
                parents.Remove(relation.Object);
                return false;
            }

            return _relations.Add(relation);
        }

        /// <summary>Whether one concept is reached from another by following skos:broader.</summary>
        private bool IsAbove(Uri ancestor, Uri concept)
        {
            var seen = new HashSet<Uri>();
            var queue = new Queue<Uri>([concept]);

            while (queue.TryDequeue(out var current))
            {
                foreach (var parent in _parents.GetValueOrDefault(current) ?? [])
                {
                    if (parent == ancestor) return true;
                    if (seen.Add(parent)) queue.Enqueue(parent);
                }
            }

            return false;
        }
    }
}

public sealed record RelationInput(
    [property: Required, MaxLength(2000)] string SubjectUri,
    [property: Required] string Relation,
    [property: Required, MaxLength(2000)] string ObjectUri);

/// <param name="MatchedByName">
/// At least one of the two terms was matched to the taxonomy by name rather than by a link,
/// so the suggestion deserves a closer look.
/// </param>
public sealed record RelationSuggestion(
    string SubjectUri, string SubjectLabel, string Relation, string ObjectUri, string ObjectLabel,
    bool MatchedByName);

public sealed record RelationOutcome(int Stored, int Conflicts);

/// <summary>Raised when a relation names something that is not a concept of the collection.</summary>
public sealed class ConceptNotFoundException(Uri concept)
    : Exception($"Concept '{concept}' is not in this collection.");
