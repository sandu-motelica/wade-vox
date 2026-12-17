using Vox.CoreApi.External;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Security;

namespace Vox.CoreApi.Endpoints;

/// <summary>Entity-linking lookups against the public knowledge bases.</summary>
public static class LinkingEndpoints
{
    public static void MapLinkingEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/candidates", async (
            string term, string? lang,
            WikidataAdapter wikidata, DBpediaAdapter dbpedia,
            RequestUser requestUser, CancellationToken ct) =>
        {
            // Identified callers only: these lookups cost an external request each, so
            // the endpoint is not an open proxy to Wikidata and DBpedia.
            if (requestUser.Current is null) return EndpointResults.Unauthenticated();

            if (string.IsNullOrWhiteSpace(term))
                return EndpointResults.BadRequest("Invalid request", "A term is required.");

            if (term.Length > 200)
                return EndpointResults.BadRequest("Invalid request", "Term is too long (limit 200).");

            var language = lang ?? "en";
            if (!LanguageTags.IsSupported(language)) return EndpointResults.UnsupportedLanguage();

            // Both sources are queried concurrently; one being down must not hide the other.
            var wikidataTask = wikidata.FindCandidatesAsync(term, language, 5, ct);
            var dbpediaTask = dbpedia.FindCandidatesAsync(term, language, 5, ct);
            await Task.WhenAll(wikidataTask, dbpediaTask);

            var sources = new[] { await wikidataTask, await dbpediaTask };

            return Results.Ok(new
            {
                term,
                language,
                // Availability per source, so the UI can say "DBpedia is unavailable"
                // instead of silently showing fewer candidates.
                sources = sources.Select(s => new
                {
                    name = s.SourceName,
                    available = s.SourceAvailable,
                    error = s.Error,
                    fromCache = s.FromCache,
                    elapsedMs = s.ElapsedMilliseconds,
                    candidateCount = s.Candidates.Count,
                }),
                candidates = sources.SelectMany(s => s.Candidates)
                    .OrderByDescending(c => c.Score).Take(10),
            });
        })
        .WithName("GetCandidates")
        .WithSummary("Candidate entities for a term from Wikidata and DBpedia, with per-source availability.");
    }
}
