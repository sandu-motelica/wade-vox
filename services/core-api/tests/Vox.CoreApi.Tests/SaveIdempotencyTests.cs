using Microsoft.Extensions.Logging.Abstractions;
using Vox.CoreApi.Extraction;
using Vox.CoreApi.Models;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Security;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// Saving the same extraction twice must not double the collection.
///
/// This was found by running the system rather than by reasoning: the provenance
/// query returned each context twice after a page was extracted once from a script
/// and once from the extension. Concepts were single, because their IRIs are derived
/// from the term, but occurrence IRIs were minted fresh on every save.
/// </summary>
[Collection(FusekiCollection.Name)]
public class SaveIdempotencyTests
{
    private readonly FusekiFixture _fuseki;

    public SaveIdempotencyTests(FusekiFixture fuseki) => _fuseki = fuseki;

    private static readonly Uri Owner = new($"{FusekiFixture.BaseUri}id/user-idempotency-owner");

    private static SaveTermsRequest Request(string url, double score) => new()
    {
        Url = url,
        Title = "Limbaj de programare",
        Language = "ro",
        Terms =
        [
            new ExtractedTerm(
                Label: "limbaj de programare",
                Lemma: "limbaj de programare",
                Normalized: "limbaj de programare",
                Language: "ro",
                Score: score,
                ScoreParts: null,
                Explanation: "appears 4×; a 3-word phrase",
                Frequency: 4,
                WordCount: 3,
                InTitle: true,
                InHeading: true,
                SurfaceForms: ["Limbaj de programare"],
                Contexts:
                [
                    new TermContext("limbaj de programare",
                        "Un limbaj de programare este un limbaj formal.", "Paragraph"),
                    new TermContext("Limbaj de programare",
                        "Limbaj de programare este titlul articolului.", "Heading"),
                ]),
        ],
    };

    [SkippableFact]
    public async Task Saving_the_same_page_twice_does_not_double_the_occurrences()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        var service = Service();
        var collection = await _fuseki.Writer.CreateCollectionAsync(
            new CreateCollectionRequest($"Idempotency {Guid.NewGuid():N}", "ro", null), Owner);
        var id = collection.Uri.Split('/')[^1];
        var graph = _fuseki.Vocabulary.GraphForCollection(id);
        const string url = "https://ro.wikipedia.org/wiki/Limbaj_de_programare";

        var first = await service.SaveAsync(new Uri(collection.Uri), graph, Request(url, 0.74));
        var afterFirst = await CountOccurrences(id);

        var second = await service.SaveAsync(new Uri(collection.Uri), graph, Request(url, 0.74));
        var afterSecond = await CountOccurrences(id);

        Assert.Equal(2, afterFirst);
        Assert.Equal(afterFirst, afterSecond);
        Assert.Equal(first.PageUri, second.PageUri);
    }

    [SkippableFact]
    public async Task Re_extracting_a_page_replaces_the_previous_score()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        // A re-extraction after the scoring changed must correct the stored value, not
        // leave two. vox:extractionScore is sh:maxCount 1, so an accumulated second
        // value would make every later write of this collection fail validation.
        var service = Service();
        var collection = await _fuseki.Writer.CreateCollectionAsync(
            new CreateCollectionRequest($"Rescore {Guid.NewGuid():N}", "ro", null), Owner);
        var id = collection.Uri.Split('/')[^1];
        var graph = _fuseki.Vocabulary.GraphForCollection(id);
        const string url = "https://ro.wikipedia.org/wiki/Rescore";

        await service.SaveAsync(new Uri(collection.Uri), graph, Request(url, 0.41));
        await service.SaveAsync(new Uri(collection.Uri), graph, Request(url, 0.88));

        var scores = await Query(id, """
            PREFIX vox: <https://example.org/vox/vocab#>
            SELECT ?score WHERE { ?occurrence vox:extractionScore ?score }
            """);

        Assert.NotEmpty(scores);
        Assert.All(scores, r => Assert.Equal("0.88", r["score"].ToString().Split('^')[0]));
    }

    [SkippableFact]
    public async Task One_sentence_with_two_spellings_of_a_term_can_be_saved()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        var collection = await _fuseki.Writer.CreateCollectionAsync(
            new CreateCollectionRequest($"Spellings {Guid.NewGuid():N}", "ro", null), Owner);
        var id = collection.Uri.Split('/')[^1];
        const string sentence = "Fortran, scris și FORTRAN, este un limbaj de programare.";
        var request = Request("https://ro.wikipedia.org/wiki/Fortran", 0.5);
        var term = request.Terms[0] with
        {
            Contexts =
            [
                new TermContext("Fortran", sentence, "Paragraph"),
                new TermContext("FORTRAN", sentence, "Paragraph"),
            ],
        };

        await Service().SaveAsync(new Uri(collection.Uri), _fuseki.Vocabulary.GraphForCollection(id),
            request with { Terms = [term] });

        Assert.Equal(2, await CountOccurrences(id));
    }

    [SkippableFact]
    public async Task A_rejected_save_keeps_what_the_page_contributed_before()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        var collection = await _fuseki.Writer.CreateCollectionAsync(
            new CreateCollectionRequest($"Rejected {Guid.NewGuid():N}", "ro", null), Owner);
        var id = collection.Uri.Split('/')[^1];
        var graph = _fuseki.Vocabulary.GraphForCollection(id);
        var valid = Request("https://ro.wikipedia.org/wiki/Rejected", 0.5);
        await Service().SaveAsync(new Uri(collection.Uri), graph, valid);

        // The shapes accept labels in English and Romanian only.
        var invalid = valid with { Terms = [valid.Terms[0] with { Language = "fr" }] };
        await Assert.ThrowsAsync<ShaclValidationException>(
            () => Service().SaveAsync(new Uri(collection.Uri), graph, invalid));

        Assert.Equal(2, await CountOccurrences(id));
    }

    /// <summary>
    /// The NLP client is null because these tests exercise the save path only: nothing
    /// here parses HTML or calls the NLP service, so a stub would add nothing to verify.
    /// </summary>
    private ExtractionService Service() => new(
        new HtmlDocumentParser(NullLogger<HtmlDocumentParser>.Instance),
        null!,
        _fuseki.Store,
        _fuseki.Validator,
        _fuseki.Vocabulary,
        _fuseki.Inference,
        NullLogger<ExtractionService>.Instance);

    private async Task<int> CountOccurrences(string collectionId)
    {
        var results = await Query(collectionId, """
            PREFIX vox: <https://example.org/vox/vocab#>
            SELECT (COUNT(?occurrence) AS ?n) WHERE { ?occurrence a vox:TermOccurrence }
            """);

        return int.Parse(results.First()["n"].ToString().Split('^')[0]);
    }

    /// <summary>
    /// Ad-hoc SPARQL, scoped the same way the application scopes it. IRdfStore.SelectAsync
    /// deliberately takes the *name* of a versioned query from semantic/queries/, so a
    /// one-off assertion query like this does not belong there.
    /// </summary>
    private async Task<VDS.RDF.Query.SparqlResultSet> Query(string collectionId, string sparql)
    {
        var client = new VDS.RDF.Query.SparqlQueryClient(new HttpClient(), new Uri(_fuseki.QueryUrl));
        client.DefaultGraphs.Add(
            _fuseki.Vocabulary.GraphForCollection(collectionId).AbsoluteUri);
        return await client.QueryWithResultSetAsync(sparql);
    }
}
