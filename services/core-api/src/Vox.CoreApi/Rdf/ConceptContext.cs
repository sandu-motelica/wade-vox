using VDS.RDF;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Rdf;

/// <summary>Completes a graph with what SHACL needs to judge the concepts in it.</summary>
public static class ConceptContext
{
    /// <summary>
    /// Adds the concepts that skos:broader and skos:related point at.
    ///
    /// ConceptShape requires both to resolve to a skos:Concept, and the stored
    /// neighbour's type is in the store, not in the payload. A reference to something
    /// that is not a concept of this graph adds nothing, so it is still refused.
    ///
    /// What is copied is exactly what the shape asks of a concept: type, preferred labels
    /// and scheme. The neighbour's own relations are left out, because each would need its
    /// target's type in turn, and so on up the hierarchy.
    /// </summary>
    public static async Task AddReferencedConceptsAsync(
        this IRdfStore store, IGraph graph, Uri namedGraph, CancellationToken cancellationToken = default)
    {
        var type = graph.CreateUriNode(new Uri(Ns.Rdf + "type"));
        var concept = graph.CreateUriNode(new Uri(Ns.Skos + "Concept"));

        var references = new[] { "broader", "related" }
            .SelectMany(p => graph.GetTriplesWithPredicate(graph.CreateUriNode(new Uri(Ns.Skos + p))))
            .Select(t => t.Object).OfType<IUriNode>()
            .Where(node => !graph.ContainsTriple(new Triple(node, type, concept)))
            .Select(node => node.Uri).ToHashSet();

        foreach (var reference in references)
        {
            var stored = await store.DescribeAsync(reference, namedGraph, cancellationToken);
            if (!stored.ContainsTriple(new Triple(stored.CreateUriNode(reference), type, concept))) continue;

            foreach (var triple in stored.Triples)
            {
                var predicate = (triple.Predicate as IUriNode)?.Uri.AbsoluteUri;
                if (predicate is Ns.Rdf + "type" or Ns.Skos + "prefLabel" or Ns.Skos + "inScheme")
                    graph.Assert(triple);
            }
        }
    }
}
