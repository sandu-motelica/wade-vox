using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vox.CoreApi.Tests;

/// <summary>
/// Stands in for Wikidata and DBpedia behind the real adapters, whatever the term is.
///
/// It honours the requested limit, as the live services do: a caller that asks for too
/// few results gets too few. The entities are made up.
/// </summary>
internal sealed class StubKnowledgeSources : HttpMessageHandler
{
    public const string WikidataGraph = "http://www.wikidata.org/entity/Q0000001";
    public const string WikidataGraphTheory = "http://www.wikidata.org/entity/Q0000002";
    public const string DBpediaGraph = "http://dbpedia.org/resource/Graph";

    private static readonly (string Id, string Label)[] WikidataItems =
    [
        ("Q0000001", "Graph"), ("Q0000002", "Graph theory"),
        ("Q0000003", "Graph drawing"), ("Q0000004", "Graph database"),
    ];

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.AbsoluteUri;
        var wikidataLimit = Regex.Match(url, @"wbsearchentities.*&limit=(\d+)");

        var (body, mediaType) = wikidataLimit.Success
            ? (Wikidata(int.Parse(wikidataLimit.Groups[1].Value)), "application/json")
            : ($$$"""
               {"head":{"vars":["resource","label"]},"results":{"bindings":[{
                 "resource":{"type":"uri","value":"{{{DBpediaGraph}}}"},
                 "label":{"type":"literal","xml:lang":"en","value":"Graph"}}]}}
               """, "application/sparql-results+json");

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, mediaType),
        });
    }

    private static string Wikidata(int limit) => JsonSerializer.Serialize(new
    {
        search = WikidataItems.Take(limit)
            .Select(i => new { id = i.Id, label = i.Label, match = new { type = "label" } }),
    });
}
