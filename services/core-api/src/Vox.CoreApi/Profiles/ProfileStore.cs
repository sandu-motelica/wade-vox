using VDS.RDF;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Security;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Profiles;

/// <summary>
/// Reads and writes one owner's declared preferences and recorded interactions.
///
/// Both live in that owner's profile graph, which no other user's scope contains.
/// The recommendation service reads this graph; it never writes it. Keeping the
/// Core API the only writer means the service that *uses* this evidence cannot also
/// manufacture it, and it keeps SHACL validation on a single path.
///
/// The model is the one the ontology has carried since P1: preferences are reified
/// <c>vox:TopicPreference</c> nodes with a weight, hung off the person by
/// <c>vox:hasPreference</c>, and behaviour is <c>vox:Interaction</c> typed from the
/// closed <c>vox:InteractionType</c> set. A weight matters because "interested in
/// databases" and "mildly curious about databases" should not rank alike.
/// </summary>
public sealed class ProfileStore
{
    private readonly IRdfStore _store;
    private readonly VoxVocabulary _vocabulary;
    private readonly ShaclValidator _validator;
    private readonly CollectionCatalog _catalog;
    private readonly ILogger<ProfileStore> _logger;

    public ProfileStore(
        IRdfStore store, VoxVocabulary vocabulary, ShaclValidator validator,
        CollectionCatalog catalog, ILogger<ProfileStore> logger)
    {
        _store = store;
        _vocabulary = vocabulary;
        _validator = validator;
        _catalog = catalog;
        _logger = logger;
    }

    /// <summary>
    /// The owner's declared preferences, or an empty profile when they have set none.
    ///
    /// An absent profile is a normal state, not an error: it is exactly the cold-start
    /// case the recommender has to handle, and inventing defaults here would hide it.
    /// </summary>
    public async Task<ProfileRecord> ReadAsync(Uri ownerUri, CancellationToken cancellationToken = default)
    {
        var profileGraph = _catalog.ProfileGraphFor(ownerUri);
        var person = await _store.DescribeAsync(ownerUri, profileGraph, cancellationToken);

        var languages = new List<string>();
        var preferenceNodes = new List<Uri>();

        foreach (var triple in person.Triples)
        {
            var predicate = triple.Predicate.ToString();

            if (predicate == _vocabulary.PreferredLanguage.AbsoluteUri && triple.Object is ILiteralNode language)
                languages.Add(language.Value);
            else if (predicate == _vocabulary.HasPreference.AbsoluteUri && triple.Object is IUriNode preference)
                preferenceNodes.Add(preference.Uri);
        }

        var topics = new List<TopicPreference>();
        foreach (var node in preferenceNodes)
        {
            var described = await _store.DescribeAsync(node, profileGraph, cancellationToken);
            string? topic = null;
            decimal weight = 0m;

            foreach (var triple in described.Triples)
            {
                var predicate = triple.Predicate.ToString();
                if (predicate == _vocabulary.PreferredTopic.AbsoluteUri && triple.Object is IUriNode topicNode)
                    topic = topicNode.Uri.AbsoluteUri;
                else if (predicate == _vocabulary.PreferenceWeight.AbsoluteUri && triple.Object is ILiteralNode value
                         && decimal.TryParse(value.Value, System.Globalization.NumberStyles.Any,
                             System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                    weight = parsed;
            }

            if (topic is not null) topics.Add(new TopicPreference(topic, weight));
        }

        languages.Sort(StringComparer.Ordinal);
        return new ProfileRecord(
            topics.OrderByDescending(t => t.Weight).ThenBy(t => t.Topic, StringComparer.Ordinal).ToList(),
            languages);
    }

    /// <summary>
    /// Replaces the owner's preferences with the ones supplied.
    ///
    /// A replace, not a merge: a user who removes a topic expects it gone, and a merge
    /// would make removal impossible through this endpoint. The old preference nodes
    /// are deleted rather than orphaned, so the graph does not accumulate unreachable
    /// weights that a later query would happily find.
    /// </summary>
    public async Task<ProfileRecord> SavePreferencesAsync(
        Uri ownerUri, ProfileRecord preferences, CancellationToken cancellationToken = default)
    {
        var profileGraph = _catalog.ProfileGraphFor(ownerUri);
        var existing = await ReadAsync(ownerUri, cancellationToken);

        foreach (var stale in await PreferenceNodesAsync(ownerUri, cancellationToken))
            await _store.DeleteSubjectAsync(stale, profileGraph, cancellationToken);

        await _store.DeleteSubjectAsync(ownerUri, profileGraph, cancellationToken);

        var graph = new Graph();
        _vocabulary.ApplyPrefixes(graph);
        var person = graph.CreateUriNode(ownerUri);

        // The person resource is re-asserted here because deleting the subject removed
        // it. The shape requires an identifier, and it is the opaque local name -- not
        // the name the user signs in with.
        graph.Assert(person, graph.CreateUriNode(new Uri(Ns.Rdf + "type")),
            graph.CreateUriNode(new Uri(Ns.Schema + "Person")));
        graph.Assert(person, graph.CreateUriNode(new Uri(Ns.Schema + "identifier")),
            graph.CreateLiteralNode(CollectionCatalog.LocalNameOf(ownerUri)));

        // One language, as a plain literal. Both constraints come from the shape the
        // ontology has carried since P1 -- sh:maxCount 1 and sh:in ("en" "ro") -- and
        // an xsd:language-typed literal does not satisfy sh:in over plain ones. This
        // is the label-selection locale, not a list of languages the user reads.
        if (preferences.Languages.Count > 0)
        {
            graph.Assert(person, graph.CreateUriNode(_vocabulary.PreferredLanguage),
                graph.CreateLiteralNode(preferences.Languages[0]));
        }

        foreach (var topic in preferences.Topics.DistinctBy(t => t.Topic))
        {
            var topicUri = RequireAbsolute(topic.Topic);
            // Deterministic from owner and topic, so saving the same preference twice
            // updates one node instead of leaving two with different weights.
            var preferenceUri = _vocabulary.Id(VoxUri.Deterministic(
                VoxUri.PreferencePrefix, $"{ownerUri.AbsoluteUri}|{topicUri.AbsoluteUri}"));
            var preference = graph.CreateUriNode(preferenceUri);

            graph.Assert(person, graph.CreateUriNode(_vocabulary.HasPreference), preference);
            graph.Assert(preference, graph.CreateUriNode(new Uri(Ns.Rdf + "type")),
                graph.CreateUriNode(_vocabulary.TopicPreference));
            graph.Assert(preference, graph.CreateUriNode(_vocabulary.PreferredTopic),
                graph.CreateUriNode(topicUri));
            graph.Assert(preference, graph.CreateUriNode(_vocabulary.PreferenceWeight),
                graph.CreateLiteralNode(
                    Math.Clamp(topic.Weight, 0m, 1m).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    new Uri(Ns.Xsd + "decimal")));
        }

        _validator.EnsureValid(graph);
        await _store.InsertAsync(graph, profileGraph, cancellationToken);

        _logger.LogInformation(
            "Replaced preferences: {Before} topic(s) -> {After}", existing.Topics.Count, preferences.Topics.Count);

        return await ReadAsync(ownerUri, cancellationToken);
    }

    /// <summary>
    /// Appends one interaction. Never replaces: the history is the evidence, and a
    /// recommender that forgets a dismissal starts proposing it again next week.
    /// </summary>
    public async Task<InteractionRecord> RecordAsync(
        Uri ownerUri, Uri conceptUri, InteractionKind kind,
        CancellationToken cancellationToken = default)
    {
        var profileGraph = _catalog.ProfileGraphFor(ownerUri);
        var interactionUri = _vocabulary.Id(VoxUri.Mint(VoxUri.InteractionPrefix));
        var at = DateTimeOffset.UtcNow;

        var graph = new Graph();
        _vocabulary.ApplyPrefixes(graph);
        var interaction = graph.CreateUriNode(interactionUri);

        graph.Assert(interaction, graph.CreateUriNode(new Uri(Ns.Rdf + "type")),
            graph.CreateUriNode(_vocabulary.Interaction));
        graph.Assert(interaction, graph.CreateUriNode(_vocabulary.InteractionActor),
            graph.CreateUriNode(ownerUri));
        graph.Assert(interaction, graph.CreateUriNode(_vocabulary.InteractionTarget),
            graph.CreateUriNode(conceptUri));
        graph.Assert(interaction, graph.CreateUriNode(_vocabulary.InteractionType),
            graph.CreateUriNode(TypeUriFor(kind)));
        graph.Assert(interaction, graph.CreateUriNode(new Uri(Ns.Prov + "generatedAtTime")),
            graph.CreateLiteralNode(at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                new Uri(Ns.Xsd + "dateTime")));

        _validator.EnsureValid(graph);
        await _store.InsertAsync(graph, profileGraph, cancellationToken);

        _logger.LogInformation("Recorded a {Kind} interaction", kind);

        return new InteractionRecord(
            interactionUri.AbsoluteUri, conceptUri.AbsoluteUri, kind.ToString(),
            at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"));
    }

    private async Task<IReadOnlyList<Uri>> PreferenceNodesAsync(Uri ownerUri, CancellationToken cancellationToken)
    {
        var described = await _store.DescribeAsync(
            ownerUri, _catalog.ProfileGraphFor(ownerUri), cancellationToken);

        return described.Triples
            .Where(t => t.Predicate.ToString() == _vocabulary.HasPreference.AbsoluteUri)
            .Select(t => t.Object)
            .OfType<IUriNode>()
            .Select(node => node.Uri)
            .ToList();
    }

    public Uri TypeUriFor(InteractionKind kind) => kind switch
    {
        InteractionKind.Viewed => _vocabulary.Viewed,
        InteractionKind.Saved => _vocabulary.Saved,
        InteractionKind.AcceptedMapping => _vocabulary.AcceptedMapping,
        InteractionKind.RejectedMapping => _vocabulary.RejectedMapping,
        InteractionKind.LikedRecommendation => _vocabulary.LikedRecommendation,
        InteractionKind.DismissedRecommendation => _vocabulary.DismissedRecommendation,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown interaction type."),
    };

    private static Uri RequireAbsolute(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException($"'{value}' is not an absolute http(s) IRI.", nameof(value));
        }

        return uri;
    }
}

/// <summary>The six acts the ontology models. Names match the vox:InteractionType set.</summary>
public enum InteractionKind
{
    Viewed,
    Saved,
    AcceptedMapping,
    RejectedMapping,
    LikedRecommendation,
    DismissedRecommendation,
}

public sealed record TopicPreference(string Topic, decimal Weight);

public sealed record ProfileRecord(
    IReadOnlyList<TopicPreference> Topics,
    IReadOnlyList<string> Languages)
{
    public static ProfileRecord Empty => new([], []);
}

public sealed record InteractionRecord(string Id, string ConceptUri, string Kind, string RecordedAt);
