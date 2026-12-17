using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Writing;
using Vox.CoreApi.Models;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Security;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// Integration tests against the real triple store. These are the evidence for
/// requirement G03 (RDF is the source of truth) and G04 (SPARQL drives features):
/// they write through the application's own write path and read back through the
/// application's own query library.
/// </summary>
[Collection(FusekiCollection.Name)]
public class RdfStoreIntegrationTests
{
    private readonly FusekiFixture _fuseki;

    public RdfStoreIntegrationTests(FusekiFixture fuseki) => _fuseki = fuseki;

    /// <summary>
    /// The identity these tests write as. Collections are owned by it, so the scope
    /// used to read them back is the one the application itself would resolve.
    /// </summary>
    // An owner IRI, not a VoxUser: since P4 ownership is an opaque minted IRI rather
    // than something derived from the name a user logs in with.
    private static readonly Uri TestOwner = new($"{FusekiFixture.BaseUri}id/user-test-owner");

    /// <summary>The scope holding one collection, as the endpoints build it.</summary>
    private GraphScope ScopeOf(string collectionId) =>
        GraphScope.Of(_fuseki.Vocabulary.GraphForCollection(collectionId));

    /// <summary>The graph holding the seed collection loaded by the load script.</summary>
    private GraphScope SeedScope => ScopeOf("web-knowledge");

    [SkippableFact]
    public async Task A_collection_written_through_the_API_is_readable_through_SPARQL()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        var collection = await _fuseki.Writer.CreateCollectionAsync(new CreateCollectionRequest(
            TitleEn: "Integration test collection",
            TitleRo: "Colecție de test",
            Description: "Created by RdfStoreIntegrationTests."), TestOwner);

        Assert.StartsWith("collection-", collection.Id);

        await _fuseki.Writer.CreateConceptAsync(collection.Id, new CreateConceptRequest(
            PrefLabels: [new LabelInput("Linked Data", "en"), new LabelInput("Date interconectate", "ro")],
            AltLabels: [new LabelInput("Web of Data", "en")],
            Definitions: null, BroaderConceptUris: null, RelatedConceptUris: null));

        // Read back through the query library, not through a hand-written query: this
        // exercises the same code path the product uses.
        var rows = await _fuseki.Store.SelectAsync("q01-collection-terms",
            SparqlParameters.Empty
                .WithUri("scheme", _fuseki.Vocabulary.Id(collection.Id))
                .WithLanguage("lang", "ro"),
            ScopeOf(collection.Id));

        var labels = rows.Results
            .Select(r => r["label"] as ILiteralNode)
            .Where(l => l is not null)
            .Select(l => l!.Value)
            .ToList();

        Assert.Contains("Date interconectate", labels);
    }

    [SkippableFact]
    public async Task Romanian_diacritics_survive_a_write_and_read_round_trip()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        // The comma-below characters (U+0219, U+021B), not the cedilla look-alikes.
        const string romanianLabel = "Graf de cunoștințe";

        var collection = await _fuseki.Writer.CreateCollectionAsync(new CreateCollectionRequest(
            "Diacritics test", null, null), TestOwner);

        await _fuseki.Writer.CreateConceptAsync(collection.Id, new CreateConceptRequest(
            PrefLabels: [new LabelInput("Knowledge Graph", "en"), new LabelInput(romanianLabel, "ro")],
            null, null, null, null));

        var rows = await _fuseki.Store.SelectAsync("q01-collection-terms",
            SparqlParameters.Empty
                .WithUri("scheme", _fuseki.Vocabulary.Id(collection.Id))
                .WithLanguage("lang", "ro"),
            ScopeOf(collection.Id));

        var label = rows.Results
            .Select(r => r["label"] as ILiteralNode)
            .FirstOrDefault(l => l?.Language == "ro")?.Value;

        Assert.Equal(romanianLabel, label);
        Assert.Contains('ș', label!);  // ș
        Assert.Contains('ț', label!);  // ț
    }

    [SkippableFact]
    public async Task A_concept_that_violates_the_shapes_is_never_written()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        var collection = await _fuseki.Writer.CreateCollectionAsync(new CreateCollectionRequest(
            "Rejection test", null, null), TestOwner);

        // Two English prefLabels: rejected by the uniqueLang constraint.
        await Assert.ThrowsAsync<ShaclValidationException>(() =>
            _fuseki.Writer.CreateConceptAsync(collection.Id, new CreateConceptRequest(
                PrefLabels: [new LabelInput("Ontology", "en"), new LabelInput("Ontologies", "en")],
                null, null, null, null)));

        // And nothing was stored: the collection still has no terms.
        var rows = await _fuseki.Store.SelectAsync("q01-collection-terms",
            SparqlParameters.Empty
                .WithUri("scheme", _fuseki.Vocabulary.Id(collection.Id))
                .WithLanguage("lang", "en"),
            ScopeOf(collection.Id));

        Assert.Empty(rows.Results);
    }

    [SkippableFact]
    public async Task A_concept_in_a_collection_that_does_not_exist_is_rejected()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        await Assert.ThrowsAsync<CollectionNotFoundException>(() =>
            _fuseki.Writer.CreateConceptAsync("collection-does-not-exist", new CreateConceptRequest(
                PrefLabels: [new LabelInput("Orphan", "en")], null, null, null, null)));
    }

    [SkippableFact]
    public async Task Every_query_in_the_library_executes_against_the_store()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        // The seed collection loaded by scripts/load-semantic-assets.sh.
        var scheme = _fuseki.Vocabulary.Id("web-knowledge");
        var concept = _fuseki.Vocabulary.Id("semantic-web");
        var user = _fuseki.Vocabulary.Id("user-alice");

        var selectQueries = new (string Name, SparqlParameters Parameters)[]
        {
            ("q01-collection-terms", SparqlParameters.Empty.WithUri("scheme", scheme).WithLanguage("lang", "en")),
            ("q02-concept-sources", SparqlParameters.Empty.WithUri("concept", concept)),
            ("q03-unmapped-concepts", SparqlParameters.Empty.WithUri("scheme", scheme).WithLanguage("lang", "en")),
            ("q04-frequent-concepts", SparqlParameters.Empty.WithUri("scheme", scheme).WithLanguage("lang", "en")),
            ("q05-semantic-neighbours", SparqlParameters.Empty.WithUri("concept", concept).WithLanguage("lang", "en")),
            ("q06-co-occurring-concepts", SparqlParameters.Empty.WithUri("concept", concept).WithLanguage("lang", "en")),
            ("q07-recommendation-candidates", SparqlParameters.Empty.WithUri("user", user).WithLanguage("lang", "en")),
            ("q08-translation-gaps", SparqlParameters.Empty.WithUri("scheme", scheme)),
            ("q09-external-provenance", SparqlParameters.Empty.WithUri("scheme", scheme)),
        };

        foreach (var (name, parameters) in selectQueries)
        {
            var results = await _fuseki.Store.SelectAsync(name, parameters, SeedScope);
            Assert.NotNull(results);
        }

        var exported = await _fuseki.Store.ConstructAsync("q10-export-collection",
            SparqlParameters.Empty.WithUri("scheme", scheme), SeedScope);
        Assert.NotNull(exported);
    }

    [SkippableFact]
    public async Task The_seed_collection_proves_the_multilingual_requirement()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        // V03: one concept, denoted by an English surface form on an English page and
        // by a Romanian surface form on a Romanian page.
        var results = await _fuseki.Store.SelectAsync("q02-concept-sources",
            SparqlParameters.Empty.WithUri("concept", _fuseki.Vocabulary.Id("semantic-web")),
            SeedScope);

        Skip.If(results.Count == 0, "Seed data is not loaded; run scripts/load-semantic-assets.sh.");

        var languages = results.Results
            .Select(r => (r["surfaceForm"] as ILiteralNode)?.Language)
            .Where(l => !string.IsNullOrEmpty(l))
            .Distinct()
            .ToList();

        Assert.Contains("en", languages);
        Assert.Contains("ro", languages);
    }

    [SkippableFact]
    public async Task The_export_omits_user_behaviour_and_unconfirmed_mappings()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        var exported = await _fuseki.Store.ConstructAsync("q10-export-collection",
            SparqlParameters.Empty.WithUri("scheme", _fuseki.Vocabulary.Id("web-knowledge")),
            SeedScope);

        Skip.If(exported.IsEmpty, "Seed data is not loaded; run scripts/load-semantic-assets.sh.");

        var serialized = VDS.RDF.Writing.StringWriter.Write(exported, new CompressingTurtleWriter());

        // An export is a vocabulary, not a behavioural record.
        Assert.DoesNotContain("Interaction", serialized);
        Assert.DoesNotContain("TopicPreference", serialized);
        Assert.DoesNotContain("preferenceWeight", serialized);
        // Q648625 is the rejected Google Knowledge Graph candidate: it must not leak.
        Assert.DoesNotContain("Q648625", serialized);
        // The confirmed mappings must be present.
        Assert.Contains("Q54837", serialized);
    }

    [SkippableFact]
    public async Task An_exported_collection_round_trips_through_every_serialization()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        var exported = await _fuseki.Store.ConstructAsync("q10-export-collection",
            SparqlParameters.Empty.WithUri("scheme", _fuseki.Vocabulary.Id("web-knowledge")),
            SeedScope);

        Skip.If(exported.IsEmpty, "Seed data is not loaded; run scripts/load-semantic-assets.sh.");

        (IRdfWriter Writer, IRdfReader Reader)[] serializations =
        [
            (new CompressingTurtleWriter(), new TurtleParser()),
            (new NTriplesWriter(), new NTriplesParser()),
            (new RdfXmlWriter(), new RdfXmlParser()),
        ];

        foreach (var (writer, reader) in serializations)
        {
            var text = VDS.RDF.Writing.StringWriter.Write(exported, writer);

            var reparsed = new Graph();
            reparsed.LoadFromString(text, reader);

            Assert.True(reparsed.Triples.Count == exported.Triples.Count,
                $"{writer.GetType().Name} round trip changed the triple count: " +
                $"{exported.Triples.Count} -> {reparsed.Triples.Count}");
        }
    }
}
