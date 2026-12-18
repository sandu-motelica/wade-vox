using VDS.RDF;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Semantic;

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
        var scope = await _sharing.PublicScopeAsync(cancellationToken);
        if (scope.IsEmpty) return null;

        var graph = await _store.ConstructAsync(
            "q22-public-concept-description",
            SparqlParameters.Empty.WithUri("concept", concept),
            scope,
            cancellationToken);

        return graph.Triples.Count == 0 ? null : graph;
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

        var definition = graph.GetTriplesWithSubjectPredicate(subject, skos("definition"))
            .Select(t => t.Object).OfType<ILiteralNode>()
            .OrderByDescending(l => l.Language == language)
            .FirstOrDefault()?.Value;

        var schemeNode = graph.GetTriplesWithSubjectPredicate(subject, skos("inScheme"))
            .Select(t => t.Object).OfType<IUriNode>().FirstOrDefault();

        string? schemeLabel = null;
        if (schemeNode is not null)
        {
            schemeLabel = graph.GetTriplesWithSubjectPredicate(
                    schemeNode, graph.CreateUriNode(new Uri(Ns.Dcterms + "title")))
                .Select(t => t.Object).OfType<ILiteralNode>()
                .OrderByDescending(l => l.Language == language)
                .FirstOrDefault()?.Value;
        }

        var modified = graph.GetTriplesWithSubjectPredicate(
                subject, graph.CreateUriNode(new Uri(Ns.Dcterms + "modified")))
            .Select(t => t.Object).OfType<ILiteralNode>().FirstOrDefault()?.Value;

        return new PublicResource(
            Uri: concept.AbsoluteUri,
            Label: chosen.Value,
            LabelLanguage: string.IsNullOrEmpty(chosen.Language) ? language : chosen.Language,
            Language: language,
            Definition: definition,
            SchemeUri: schemeNode?.Uri.AbsoluteUri,
            SchemeLabel: schemeLabel,
            Modified: modified,
            OtherLabels: others,
            ExactMatches: graph.GetTriplesWithSubjectPredicate(subject, skos("exactMatch"))
                .Select(t => t.Object).OfType<IUriNode>()
                .Select(n => n.Uri.AbsoluteUri).Order(StringComparer.Ordinal).ToList(),
            Broader: LinksFrom(graph, subject, skos("broader"), language),
            Narrower: LinksFrom(graph, subject, skos("narrower"), language),
            Related: LinksFrom(graph, subject, skos("related"), language));
    }

    private static IReadOnlyList<PublicLink> LinksFrom(
        IGraph graph, INode subject, INode predicate, string language)
    {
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

                // Inference marking is not published: the reified statements live in
                // the collection graph but q22 does not emit them, because a public
                // page is not the place to expose the project's bookkeeping. The
                // dashboard's graph view shows it to the owner instead.
                return new PublicLink(node.Uri.AbsoluteUri, label ?? node.Uri.AbsoluteUri, IsInferred: false);
            })
            .OrderBy(link => link.Label, StringComparer.CurrentCulture)
            .ToList();
    }
}
