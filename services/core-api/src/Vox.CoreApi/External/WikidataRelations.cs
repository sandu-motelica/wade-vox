using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using VDS.RDF;
using VDS.RDF.Query;
using Vox.CoreApi.Configuration;
using Vox.CoreApi.Rdf;

namespace Vox.CoreApi.External;

/// <summary>
/// Reads what Wikidata states directly between a set of entities, from its SPARQL endpoint.
///
/// Only entity identifiers are sent, never a label or anything else the user wrote. Like
/// the other sources, it tells an outage apart from an answer with nothing in it.
/// </summary>
public sealed partial class WikidataRelations(
    IHttpClientFactory httpClients, IMemoryCache cache, ExternalSourceOptions options,
    SparqlQueryLibrary queries, ILogger<WikidataRelations> logger)
{
    public const string ClientName = "wikidata-sparql";

    /// <returns>The relations, or null when Wikidata did not answer.</returns>
    public async Task<IReadOnlyList<EntityRelation>?> BetweenAsync(
        IEnumerable<string> entities, CancellationToken cancellationToken = default)
    {
        // A link can be typed by hand, so anything that is not an item identifier is
        // dropped before the query text is built.
        var ids = entities.Select(e => EntityPattern().Match(e)).Where(m => m.Success)
            .Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal).ToList();
        if (ids.Count < 2) return [];

        var cacheKey = $"wikidata-relations:{string.Join(',', ids)}";
        if (cache.TryGetValue(cacheKey, out IReadOnlyList<EntityRelation>? cached) && cached is not null)
            return cached;

        var list = string.Join(' ', ids.Select(id => $"<http://www.wikidata.org/entity/{id}>"));
        var query = queries.Get("q33-wikidata-relations")
            .Replace("VALUES ?from { UNDEF }", $"VALUES ?from {{ {list} }}")
            .Replace("VALUES ?to { UNDEF }", $"VALUES ?to {{ {list} }}");

        try
        {
            var client = new SparqlQueryClient(
                httpClients.CreateClient(ClientName), new Uri(options.WikidataSparqlUrl))
            {
                // Not JSON: Wikidata adds a "meta" member to it, which the parser refuses.
                ResultsAcceptHeader = "application/sparql-results+xml",
            };
            var results = await client.QueryWithResultSetAsync(query, cancellationToken);

            var relations = results.Results.Select(row => new EntityRelation(
                row["subject"].ToString(), ((ILiteralNode)row["relation"]).Value, row["object"].ToString())).ToList();
            cache.Set(cacheKey, (IReadOnlyList<EntityRelation>)relations,
                TimeSpan.FromMinutes(options.CacheTtlMinutes));
            return relations;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or RdfException
                                       or System.Xml.XmlException
                                   && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Wikidata relations between {Count} entities failed: {Error}", ids.Count, ex.Message);
            return null;
        }
    }

    [GeneratedRegex(@"^http://www\.wikidata\.org/entity/(Q[0-9]+)\z")]
    private static partial Regex EntityPattern();
}

/// <param name="Relation">"broader" or "related", read as "the object is the subject's ...".</param>
public sealed record EntityRelation(string Subject, string Relation, string Object);

/// <summary>Raised when a decision depends on a knowledge source that does not answer.</summary>
public sealed class KnowledgeSourceUnavailableException(string source)
    : Exception($"{source} did not answer, so the suggestion could not be checked. Nothing was stored.");
