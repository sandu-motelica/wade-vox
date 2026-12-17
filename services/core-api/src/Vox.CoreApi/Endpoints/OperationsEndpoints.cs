using Vox.CoreApi.Extraction;
using Vox.CoreApi.Rdf;

namespace Vox.CoreApi.Endpoints;

/// <summary>Health and introspection.</summary>
public static class OperationsEndpoints
{
    public static void MapOperationsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health", async (
            IRdfStore store, SparqlQueryLibrary queries, NlpClient nlp, CancellationToken ct) =>
        {
            // Dependencies are checked in parallel, and neither check throws: a health
            // endpoint that fails when a dependency is down cannot tell you which one.
            var storeTask = store.CheckHealthAsync(ct);
            var nlpTask = nlp.CheckHealthAsync(ct);
            await Task.WhenAll(storeTask, nlpTask);

            var storeHealth = await storeTask;
            var nlpHealth = await nlpTask;

            var body = new
            {
                status = storeHealth.Reachable && nlpHealth.Reachable ? "healthy" : "degraded",
                tripleStore = new
                {
                    reachable = storeHealth.Reachable,
                    tripleCount = storeHealth.TripleCount,
                    error = storeHealth.Error,
                },
                nlp = new
                {
                    reachable = nlpHealth.Reachable,
                    languages = nlpHealth.LoadedLanguages,
                    error = nlpHealth.Error,
                },
                sparqlQueries = queries.Names.Order().ToArray(),
            };

            // The triple store is required; the NLP service is not. Extraction fails
            // without NLP, but every stored vocabulary stays readable, so the API is
            // degraded rather than unavailable.
            return storeHealth.Reachable ? Results.Ok(body) : Results.Json(body, statusCode: 503);
        })
        // Anonymous on purpose: a health check that needs a credential cannot be used
        // by the thing that restarts the service when it is unhealthy. It reports
        // whether dependencies answer, and nothing about any user or their data.
        .AllowAnonymous()
        .WithName("GetHealth")
        .WithSummary("Liveness of the API and reachability of the triple store and NLP service.");
    }
}
