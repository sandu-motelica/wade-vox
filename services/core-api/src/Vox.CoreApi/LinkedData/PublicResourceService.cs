using VDS.RDF;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Semantic;
using Vox.CoreApi.Security;

namespace Vox.CoreApi.LinkedData;

/// <summary>
/// Loads a published concept, in the one shape that both the HTML page and the RDF
/// representations are rendered from.
///
/// <para>The privacy guarantee is layered, deliberately. The <b>scope</b> contains
/// only published graphs, so an unpublished collection is not in the dataset the query
/// runs against. The <b>query</b> (q22) is an allow-list of publishable predicates, so
/// even inside a published graph only those are returned. The <b>record</b>
/// (<see cref="PublicResource"/>) has no field for anything else, so nothing further
/// could be rendered even if it were returned. Any one of the three would do on a good
/// day; the point of three is that a mistake in one is caught by the next.</para>
/// </summary>
public sealed class PublicResourceService
{
    private readonly IRdfStore _store;
    private readonly SharingService _sharing;
    private readonly VoxVocabulary _vocabulary;

    public PublicResourceService(IRdfStore store, SharingService sharing, VoxVocabulary vocabulary)
    {
        _store = store;
        _sharing = sharing;
        _vocabulary = vocabulary;
    }

    /// <summary>
    /// The published description of one concept as a graph, or null when the concept
    /// is not in any published collection.
    ///
    /// "Not published" and "does not exist" give the same answer on purpose: a 404 that
    /// distinguished them would let anyone enumerate which identifiers are real.
    /// </summary>
    public async Task<IGraph?> DescribeAsync(Uri concept, CancellationToken cancellationToken = default)
    {
        var scope = await ScopeHoldingConceptAsync(concept, cancellationToken);
        if (scope.IsEmpty) return null;

        var graph = await _store.ConstructAsync(
            "q22-public-concept-description",
            SparqlParameters.Empty.WithUri("concept", concept),
            scope,
            cancellationToken);

        return graph.Triples.Count == 0 ? null : graph;
    }

    /// <summary>
    /// The single published graph that holds a concept, as a scope, or
    /// <see cref="GraphScope.Empty"/> when no published graph does.
    ///
    /// <para>This exists for cost, not for correctness: q22 returns the same triples
    /// either way. Describing a concept used to run q22 against every published graph
    /// at once, so the price of dereferencing one identifier rose with the number of
    /// collections the whole system had published. Measured on this store at 203
    /// published collections, with a concept that has 24 narrower concepts: 2533 ms
    /// over the full public scope, 22 ms over the one graph that holds it, byte for
    /// byte the same output.</para>
    ///
    /// <para>The narrowing goes through <see cref="GraphScope.Restrict"/>, so it can
    /// only ever remove graphs from what the caller was already allowed to read. A
    /// concept whose scheme is not published narrows to the empty scope, which is the
    /// same answer as before and reached without touching the data.</para>
    /// </summary>
    private async Task<GraphScope> ScopeHoldingConceptAsync(
        Uri concept, CancellationToken cancellationToken)
    {
        var published = await _sharing.PublicGraphsAsync(cancellationToken);
        if (published.Count == 0) return GraphScope.Empty;

        var scope = GraphScope.Of(published.Keys.Select(uri => new Uri(uri)).ToList());

        var rows = await _store.SelectAsync(
            "q25-published-concept-scheme",
            SparqlParameters.Empty.WithUri("concept", concept),
            scope,
            cancellationToken);

        var scheme = rows.Results
            .Select(row => row.TryGetBoundValue("scheme", out var value) ? value : null)
            .OfType<IUriNode>()
            .Select(node => node.Uri.AbsoluteUri)
            .FirstOrDefault();

        if (scheme is null) return GraphScope.Empty;

        return GraphForCollection(published, scheme) is { } graph
            ? scope.Restrict(graph)
            : GraphScope.Empty;
    }

    /// <summary>
    /// The graph a published collection lives in. The catalog is read the other way
    /// round -- graph to collection -- because that is the direction the read scope
    /// needs; this walks it back for the one case that starts from the collection.
    /// </summary>
    private static Uri? GraphForCollection(
        IReadOnlyDictionary<string, string> published, string collection)
    {
        foreach (var (graph, member) in published)
        {
            if (string.Equals(member, collection, StringComparison.Ordinal))
                return new Uri(graph);
        }

        return null;
    }

    /// <summary>
    /// The published description of one collection as a graph, or null when the
    /// collection is not published.
    ///
    /// A topic of the public taxonomy is a collection too. It belongs to no account, so the
    /// catalog does not list it; anything else is not in the taxonomy's graph either, and
    /// the description comes back empty.
    /// </summary>
    public async Task<IGraph?> DescribeCollectionAsync(
        Uri collection, CancellationToken cancellationToken = default)
    {
        var published = await _sharing.PublicGraphsAsync(cancellationToken);

        // A collection needs no lookup at all: the catalog already maps a published
        // collection to its graph, so this narrows without querying the data.
        var scope = GraphScope.Of(
            GraphForCollection(published, collection.AbsoluteUri) ?? _vocabulary.PublicTaxonomyGraph);

        var graph = await _store.ConstructAsync(
            "q24-public-collection-description",
            SparqlParameters.Empty.WithUri("collection", collection),
            scope,
            cancellationToken);

        return graph.Triples.Count == 0 ? null : graph;
    }

    /// <summary>
    /// What kind of published thing an identifier names, so that the identifier's own
    /// IRI can be dereferenced without the caller having to know which route to use.
    ///
    /// Returns <see cref="PublicResourceKind.None"/> both for an identifier that is
    /// not published and for one that does not exist, for the same reason the concept
    /// lookup does: distinguishing them would turn the route into a way of discovering
    /// which identifiers are real.
    /// </summary>
    public async Task<PublicResourceKind> KindOfAsync(
        Uri resource, CancellationToken cancellationToken = default)
    {
        if (await DescribeAsync(resource, cancellationToken) is not null)
            return PublicResourceKind.Concept;

        if (await DescribeCollectionAsync(resource, cancellationToken) is not null)
            return PublicResourceKind.Collection;

        return PublicResourceKind.None;
    }

    /// <summary>
    /// Projects a published collection graph into the record the page renderer
    /// consumes, mirroring <see cref="ToResource"/>.
    /// </summary>
    public PublicCollection? ToCollection(IGraph graph, Uri collection, string language)
    {
        var subject = graph.CreateUriNode(collection);
        var dcterms = (string term) => graph.CreateUriNode(new Uri(Ns.Dcterms + term));

        var titles = graph.GetTriplesWithSubjectPredicate(subject, dcterms("title"))
            .Select(t => t.Object).OfType<ILiteralNode>().ToList();

        if (titles.Count == 0) return null;

        var chosen = titles.FirstOrDefault(l => l.Language == language) ?? titles[0];

        var members = graph.GetTriplesWithSubjectPredicate(
                subject, graph.CreateUriNode(new Uri(Ns.Skos + "hasTopConcept")))
            .Select(t => t.Object).OfType<IUriNode>()
            .Select(node => new PublicLink(
                node.Uri.AbsoluteUri,
                graph.GetTriplesWithSubjectPredicate(
                        node, graph.CreateUriNode(new Uri(Ns.Skos + "prefLabel")))
                    .Select(t => t.Object).OfType<ILiteralNode>()
                    .OrderByDescending(l => l.Language == language)
                    .FirstOrDefault()?.Value ?? node.Uri.AbsoluteUri,
                IsInferred: false))
            .DistinctBy(link => link.Uri, StringComparer.Ordinal)
            .OrderBy(link => link.Label, StringComparer.CurrentCulture)
            .ToList();

        return new PublicCollection(
            Uri: collection.AbsoluteUri,
            Title: chosen.Value,
            TitleLanguage: string.IsNullOrEmpty(chosen.Language) ? language : chosen.Language,
            Language: language,
            Description: TextOf(graph, subject, dcterms("description"), language),
            Created: graph.GetTriplesWithSubjectPredicate(subject, dcterms("created"))
                .Select(t => t.Object).OfType<ILiteralNode>().FirstOrDefault()?.Value,
            License: graph.GetTriplesWithSubjectPredicate(subject, dcterms("license"))
                .Select(t => t.Object).OfType<IUriNode>().FirstOrDefault()?.Uri.AbsoluteUri,
            OtherTitles: titles
                .Where(l => !ReferenceEquals(l, chosen) && !string.IsNullOrEmpty(l.Language))
                .GroupBy(l => l.Language, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.OrdinalIgnoreCase),
            Members: members);
    }

    /// <summary>
    /// Projects the published graph into the record the page renderer consumes.
    ///
    /// Reading the graph rather than re-querying means the HTML is built from exactly
    /// the triples the Turtle serves, which is the property that makes the two
    /// representations consistent by construction instead of by discipline.
    /// </summary>
    public PublicResource? ToResource(IGraph graph, Uri concept, string language)
    {
        var subject = graph.CreateUriNode(concept);
        var skos = (string term) => graph.CreateUriNode(new Uri(Ns.Skos + term));

        var labels = graph.GetTriplesWithSubjectPredicate(subject, skos("prefLabel"))
            .Select(t => t.Object)
            .OfType<ILiteralNode>()
            .ToList();

        if (labels.Count == 0) return null;

        // Prefer the requested language; fall back to whatever exists, and report which
        // was used so the page can say so rather than implying a translation.
        var chosen = labels.FirstOrDefault(l => l.Language == language) ?? labels[0];

        var others = labels
            .Where(l => !ReferenceEquals(l, chosen) && !string.IsNullOrEmpty(l.Language))
            .GroupBy(l => l.Language, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Value, StringComparer.OrdinalIgnoreCase);

        var schemeNode = graph.GetTriplesWithSubjectPredicate(subject, skos("inScheme"))
            .Select(t => t.Object).OfType<IUriNode>().FirstOrDefault();

        var modified = graph.GetTriplesWithSubjectPredicate(
                subject, graph.CreateUriNode(new Uri(Ns.Dcterms + "modified")))
            .Select(t => t.Object).OfType<ILiteralNode>().FirstOrDefault()?.Value;

        return new PublicResource(
            Uri: concept.AbsoluteUri,
            Label: chosen.Value,
            LabelLanguage: string.IsNullOrEmpty(chosen.Language) ? language : chosen.Language,
            Language: language,
            Definition: TextOf(graph, subject, skos("definition"), language),
            SchemeUri: schemeNode?.Uri.AbsoluteUri,
            SchemeLabel: schemeNode is null
                ? null
                : TextOf(graph, schemeNode, graph.CreateUriNode(new Uri(Ns.Dcterms + "title")), language),
            Modified: modified,
            OtherLabels: others,
            ExactMatches: graph.GetTriplesWithSubjectPredicate(subject, skos("exactMatch"))
                .Select(t => t.Object).OfType<IUriNode>()
                .Select(n => n.Uri.AbsoluteUri).Order(StringComparer.Ordinal).ToList(),
            Broader: LinksFrom(graph, subject, skos("broader"), language, _vocabulary.InferredBy),
            Narrower: LinksFrom(graph, subject, skos("narrower"), language, _vocabulary.InferredBy),
            Related: LinksFrom(graph, subject, skos("related"), language, _vocabulary.InferredBy));
    }

    /// <summary>
    /// A property's text in the requested language, or in another one when that is all
    /// there is, together with the language it is actually written in.
    /// </summary>
    private static PublicText? TextOf(IGraph graph, INode subject, INode predicate, string language) =>
        graph.GetTriplesWithSubjectPredicate(subject, predicate)
            .Select(t => t.Object).OfType<ILiteralNode>()
            .Where(l => !string.IsNullOrWhiteSpace(l.Value))
            .OrderByDescending(l => l.Language == language)
            .Select(l => new PublicText(l.Value, l.Language))
            .FirstOrDefault();

    private static IReadOnlyList<PublicLink> LinksFrom(
        IGraph graph, INode subject, INode predicate, string language, Uri inferredByTerm)
    {
        var rdf = (string term) => graph.CreateUriNode(new Uri(Ns.Rdf + term));

        // Every reified marking in the published graph, indexed by the triple it
        // describes. Built once per predicate rather than searched per neighbour: a
        // concept with forty narrower terms would otherwise walk the markings forty
        // times.
        var inferredBy = graph.GetTriplesWithPredicate(graph.CreateUriNode(inferredByTerm))
            .Select(marking => new
            {
                Statement = marking.Subject,
                Rule = marking.Object as IUriNode,
            })
            .Select(m => new
            {
                m.Rule,
                Subject = Single(graph, m.Statement, rdf("subject")),
                Predicate = Single(graph, m.Statement, rdf("predicate")),
                Object = Single(graph, m.Statement, rdf("object")),
            })
            .Where(m => m.Subject is not null && m.Predicate is not null && m.Object is not null)
            .ToLookup(m => (m.Subject!, m.Predicate!, m.Object!));

        return graph.GetTriplesWithSubjectPredicate(subject, predicate)
            .Select(t => t.Object)
            .OfType<IUriNode>()
            .Select(node =>
            {
                var label = graph.GetTriplesWithSubjectPredicate(
                        node, graph.CreateUriNode(new Uri(Ns.Skos + "prefLabel")))
                    .Select(t => t.Object).OfType<ILiteralNode>()
                    .OrderByDescending(l => l.Language == language)
                    .FirstOrDefault()?.Value;

                // A marking for exactly this triple means a rule derived it. Its
                // absence means a person asserted it. The page says which, because a
                // reader deciding whether to trust a hierarchy needs to know that a
                // relation was computed rather than curated.
                var marking = inferredBy[(subject, predicate, (INode)node)].FirstOrDefault();

                return new PublicLink(
                    node.Uri.AbsoluteUri,
                    label ?? node.Uri.AbsoluteUri,
                    IsInferred: marking is not null,
                    InferredBy: marking?.Rule?.Uri.AbsoluteUri);
            })
            .OrderBy(link => link.Label, StringComparer.CurrentCulture)
            .ToList();
    }

    /// <summary>The one object of a property, or null when there is not exactly one.</summary>
    private static INode? Single(IGraph graph, INode subject, INode predicate)
    {
        var objects = graph.GetTriplesWithSubjectPredicate(subject, predicate)
            .Select(t => t.Object).Take(2).ToList();
        return objects.Count == 1 ? objects[0] : null;
    }
}
