using VDS.RDF;
using Vox.CoreApi.Models;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Linking;

/// <summary>
/// Adds a concept of the public taxonomy to a user's collection.
///
/// The collection gets its own concept, with the labels and definitions in both
/// languages, linked to the same external entity, and related to the terms already there
/// that are linked to the taxonomy's neighbouring entities. The client sends only the IRI, so
/// what is stored always comes from the taxonomy.
/// </summary>
public sealed class PublicConceptService(
    IRdfStore store, VoxVocabulary vocabulary, VocabularyWriteService writer, MappingService mappings,
    RelationService relations)
{
    /// <summary>Returns null when the taxonomy has no such concept.</summary>
    public async Task<ConceptResponse?> AddToCollectionAsync(
        string collectionId, Uri publicConcept, Uri owner, CancellationToken cancellationToken = default)
    {
        var source = await store.DescribeAsync(
            publicConcept, vocabulary.PublicTaxonomyGraph, cancellationToken);

        var labels = Literals(source, publicConcept, "prefLabel");
        if (labels.Count == 0) return null;

        // The taxonomy repeats each name in lower case for matching; a copy does not need it.
        var alternatives = Literals(source, publicConcept, "altLabel")
            .Where(alt => !labels.Any(l => l.Value.Equals(alt.Value, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var created = await writer.CreateConceptAsync(
            collectionId,
            new CreateConceptRequest(
                labels, alternatives, Literals(source, publicConcept, "definition"), null, null),
            owner, cancellationToken,
            describe: (graph, concept) =>
            {
                // The user chose this entity, so the mapping is manual and has no score.
                foreach (var entity in Objects(source, publicConcept, "exactMatch").OfType<IUriNode>())
                {
                    mappings.Describe(graph, concept,
                        new MappingDecision(
                            ExternalEntity.Parse(entity.Uri.AbsoluteUri), MappingStatus.Manual, Score: null),
                        owner);
                }
            });

        await relations.RelateCopiedConceptAsync(
            collectionId, vocabulary.GraphForCollection(collectionId), created.Uri, owner, cancellationToken);
        return created;
    }

    private static List<LabelInput> Literals(IGraph graph, Uri subject, string property) =>
        Objects(graph, subject, property).OfType<ILiteralNode>()
            .Select(l => new LabelInput(l.Value, l.Language)).ToList();

    private static IEnumerable<INode> Objects(IGraph graph, Uri subject, string property) =>
        graph.GetTriplesWithSubjectPredicate(
            graph.CreateUriNode(subject), graph.CreateUriNode(new Uri(Ns.Skos + property)))
        .Select(t => t.Object);
}
