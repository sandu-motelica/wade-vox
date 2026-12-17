using System.Net.Mime;
using Microsoft.AspNetCore.Mvc;
using VDS.RDF;
using VDS.RDF.Writing;
using Vox.CoreApi.Configuration;
using Vox.CoreApi.External;
using Vox.CoreApi.Models;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Semantic;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------------------
// Configuration
// ---------------------------------------------------------------------------

builder.Services.AddOptions<VoxOptions>()
    .Bind(builder.Configuration.GetSection(VoxOptions.SectionName))
    .Validate(options => !options.Validate().Any(),
        "Invalid Vox configuration; see logs for the specific problems.")
    .ValidateOnStart();

var voxOptions = builder.Configuration.GetSection(VoxOptions.SectionName).Get<VoxOptions>() ?? new VoxOptions();
var configurationErrors = voxOptions.Validate().ToList();
if (configurationErrors.Count > 0)
{
    // Fail at startup with a readable message rather than at the first request with a
    // null reference somewhere in the write path.
    throw new InvalidOperationException(
        "Invalid Vox configuration:" + Environment.NewLine + string.Join(Environment.NewLine,
            configurationErrors.Select(e => "  - " + e)));
}

// Paths to the semantic assets. They are files on disk rather than embedded resources
// so that the same artefacts are reviewed, executed and cited in the report.
var semanticRoot = builder.Configuration["Vox:SemanticPath"]
                   ?? FindSemanticDirectory(builder.Environment.ContentRootPath);

// ---------------------------------------------------------------------------
// Services
// ---------------------------------------------------------------------------

builder.Services.AddSingleton(voxOptions);
builder.Services.AddSingleton(voxOptions.Fuseki);
builder.Services.AddSingleton(voxOptions.External);
builder.Services.AddSingleton(new VoxVocabulary(voxOptions.BaseUri));
builder.Services.AddMemoryCache();

builder.Services.AddSingleton(provider => new SparqlQueryLibrary(
    Path.Combine(semanticRoot, "queries"),
    provider.GetRequiredService<VoxVocabulary>()));

builder.Services.AddSingleton(provider => new ShaclValidator(
    Path.Combine(semanticRoot, "shapes", "vox-shapes.ttl"),
    provider.GetRequiredService<ILogger<ShaclValidator>>()));

builder.Services.AddSingleton<IRdfStore, FusekiRdfStore>();
builder.Services.AddSingleton<VocabularyWriteService>();

// External adapters get their own HttpClient with the configured timeout and a
// descriptive, personal-data-free User-Agent. Public endpoints ask automated clients
// to identify themselves; they are not told who the user is.
builder.Services.AddHttpClient<WikidataAdapter>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(voxOptions.External.TimeoutSeconds);
    client.DefaultRequestHeaders.UserAgent.ParseAdd(voxOptions.External.UserAgent);
});
builder.Services.AddHttpClient<DBpediaAdapter>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(voxOptions.External.TimeoutSeconds);
    client.DefaultRequestHeaders.UserAgent.ParseAdd(voxOptions.External.UserAgent);
});

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();

var app = builder.Build();

// ---------------------------------------------------------------------------
// Pipeline
// ---------------------------------------------------------------------------

// Translate the two domain exceptions into proper status codes once, here, instead of
// try/catch in every endpoint.
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var feature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
    var error = feature?.Error;

    switch (error)
    {
        case ShaclValidationException shacl:
            context.Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
            await context.Response.WriteAsJsonAsync(new ValidationProblem(
                "RDF payload failed SHACL validation",
                "The payload is syntactically valid but violates the VoX semantic model. Nothing was stored.",
                shacl.Result.Violations.Cast<object>().ToList()));
            return;

        case CollectionNotFoundException notFound:
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(new ValidationProblem(
                "Collection not found", notFound.Message, Array.Empty<object>()));
            return;

        case ArgumentException argument:
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new ValidationProblem(
                "Invalid request", argument.Message, Array.Empty<object>()));
            return;

        default:
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await context.Response.WriteAsJsonAsync(new ValidationProblem(
                "Unexpected error", "The request could not be completed.", Array.Empty<object>()));
            return;
    }
}));

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

// ---------------------------------------------------------------------------
// Endpoints — P1 surface only. The full contract lives in contracts/openapi.yaml.
// ---------------------------------------------------------------------------

app.MapGet("/health", async (IRdfStore store, SparqlQueryLibrary queries, CancellationToken ct) =>
{
    var storeHealth = await store.CheckHealthAsync(ct);
    var body = new
    {
        status = storeHealth.Reachable ? "healthy" : "degraded",
        tripleStore = new
        {
            reachable = storeHealth.Reachable,
            tripleCount = storeHealth.TripleCount,
            error = storeHealth.Error,
        },
        sparqlQueries = queries.Names.Order().ToArray(),
    };

    return storeHealth.Reachable ? Results.Ok(body) : Results.Json(body, statusCode: 503);
})
.WithName("GetHealth")
.WithSummary("Liveness of the API and reachability of the triple store.");

app.MapPost("/api/v1/collections", async (
    [FromBody] CreateCollectionRequest request,
    VocabularyWriteService writer,
    CancellationToken ct) =>
{
    var created = await writer.CreateCollectionAsync(request, ct);
    return Results.Created($"/api/v1/collections/{created.Id}", created);
})
.WithName("CreateCollection")
.WithSummary("Creates a collection as a SKOS concept scheme in its own named graph.");

app.MapPost("/api/v1/collections/{collectionId}/concepts", async (
    string collectionId,
    [FromBody] CreateConceptRequest request,
    VocabularyWriteService writer,
    CancellationToken ct) =>
{
    if (request.PrefLabels.Count == 0)
        return Results.BadRequest(new ValidationProblem(
            "Invalid request", "At least one prefLabel is required.", Array.Empty<object>()));

    var created = await writer.CreateConceptAsync(collectionId, request, ct);
    return Results.Created($"/api/v1/terms/{created.Id}", created);
})
.WithName("CreateConcept")
.WithSummary("Adds a SKOS concept to a collection, after SHACL validation.");

app.MapGet("/api/v1/collections/{collectionId}/terms", async (
    string collectionId,
    string? lang,
    IRdfStore store,
    VoxVocabulary vocabulary,
    CancellationToken ct) =>
{
    var language = lang ?? "en";
    if (!LanguageTags.IsSupported(language))
        return Results.BadRequest(new ValidationProblem(
            "Unsupported language",
            $"Supported languages are: {string.Join(", ", LanguageTags.Supported.Order())}.",
            Array.Empty<object>()));

    var parameters = SparqlParameters.Empty
        .WithUri("scheme", vocabulary.Id(collectionId))
        .WithLanguage("lang", language);

    var results = await store.SelectAsync("q01-collection-terms", parameters, ct);

    var rows = results.Results.Select(row => new TermRow(
        ConceptUri: row["concept"].ToString(),
        Label: Literal(row, "label"),
        LabelLanguage: row["label"] is ILiteralNode literal ? literal.Language : "",
        UsedFallback: Literal(row, "fallback") is "true",
        Mentions: int.TryParse(Literal(row, "mentions"), out var mentions) ? mentions : 0)).ToList();

    return Results.Ok(rows);
})
.WithName("GetCollectionTerms")
.WithSummary("Terms of a collection, labelled in the requested language with explicit fallback.");

app.MapGet("/api/v1/collections/{collectionId}/unmapped", async (
    string collectionId, string? lang, IRdfStore store, VoxVocabulary vocabulary, CancellationToken ct) =>
{
    var parameters = SparqlParameters.Empty
        .WithUri("scheme", vocabulary.Id(collectionId))
        .WithLanguage("lang", lang ?? "en");

    var results = await store.SelectAsync("q03-unmapped-concepts", parameters, ct);

    return Results.Ok(results.Results.Select(row => new UnmappedConceptRow(
        row["concept"].ToString(),
        Literal(row, "label"),
        int.TryParse(Literal(row, "pendingCandidates"), out var n) ? n : 0)).ToList());
})
.WithName("GetUnmappedConcepts")
.WithSummary("Concepts with no confirmed or manual mapping: the review queue.");

app.MapGet("/api/v1/collections/{collectionId}/translation-gaps", async (
    string collectionId, IRdfStore store, VoxVocabulary vocabulary, CancellationToken ct) =>
{
    var parameters = SparqlParameters.Empty.WithUri("scheme", vocabulary.Id(collectionId));
    var results = await store.SelectAsync("q08-translation-gaps", parameters, ct);

    return Results.Ok(results.Results.Select(row => new TranslationGapRow(
        row["concept"].ToString(),
        row.TryGetBoundValue("enLabel", out var en) ? Value(en) : null,
        row.TryGetBoundValue("roLabel", out var ro) ? Value(ro) : null,
        Literal(row, "hasEn") is "true",
        Literal(row, "hasRo") is "true",
        Literal(row, "missingLanguage"))).ToList());
})
.WithName("GetTranslationGaps")
.WithSummary("Multilingual coverage of a collection, including concepts missing a label.");

app.MapGet("/api/v1/collections/{collectionId}/provenance", async (
    string collectionId, IRdfStore store, VoxVocabulary vocabulary, CancellationToken ct) =>
{
    var parameters = SparqlParameters.Empty.WithUri("scheme", vocabulary.Id(collectionId));
    var results = await store.SelectAsync("q09-external-provenance", parameters, ct);

    return Results.Ok(results.Results.Select(row => new ProvenanceRow(
        row["concept"].ToString(),
        Literal(row, "conceptLabel"),
        row["target"].ToString(),
        row.TryGetBoundValue("sourceLabel", out var sl) ? Value(sl) : null,
        row.TryGetBoundValue("sourceLicense", out var lic) ? lic.ToString() : null,
        row["status"].ToString(),
        row.TryGetBoundValue("score", out var sc) && decimal.TryParse(Value(sc),
            System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var score) ? score : null,
        Literal(row, "method"),
        row.TryGetBoundValue("explanation", out var ex) ? Value(ex) : null,
        DateTimeOffset.TryParse(Literal(row, "generatedAt"), out var at) ? at : default,
        row.TryGetBoundValue("skosRelation", out var rel) ? rel.ToString() : null)).ToList());
})
.WithName("GetProvenance")
.WithSummary("External mappings of a collection with their full provenance trail.");

app.MapGet("/api/v1/collections/{collectionId}/export", async (
    string collectionId,
    string? format,
    IRdfStore store,
    VoxVocabulary vocabulary,
    CancellationToken ct) =>
{
    var parameters = SparqlParameters.Empty.WithUri("scheme", vocabulary.Id(collectionId));
    var graph = await store.ConstructAsync("q10-export-collection", parameters, ct);

    var requested = (format ?? "turtle").ToLowerInvariant();

    // JSON-LD is written by an IStoreWriter rather than an IRdfWriter, because the
    // format describes a dataset. The single graph is wrapped in a store for it.
    if (requested is "jsonld" or "json-ld")
    {
        var dataset = new TripleStore();
        dataset.Add(graph);
        return Results.Text(VDS.RDF.Writing.StringWriter.Write(dataset, new JsonLdWriter()),
            "application/ld+json");
    }

    (IRdfWriter Writer, string ContentType) serializer = requested switch
    {
        "turtle" or "ttl" => (new CompressingTurtleWriter(), "text/turtle"),
        "ntriples" or "nt" => (new NTriplesWriter(), "application/n-triples"),
        "rdfxml" or "xml" => (new RdfXmlWriter(), "application/rdf+xml"),
        _ => (new CompressingTurtleWriter(), "text/turtle"),
    };

    var payload = VDS.RDF.Writing.StringWriter.Write(graph, serializer.Writer);
    return Results.Text(payload, serializer.ContentType);
})
.WithName("ExportCollection")
.WithSummary("CONSTRUCT export of a collection as Turtle, JSON-LD, N-Triples or RDF/XML.");

app.MapGet("/api/v1/candidates", async (
    string term,
    string? lang,
    WikidataAdapter wikidata,
    DBpediaAdapter dbpedia,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(term))
        return Results.BadRequest(new ValidationProblem(
            "Invalid request", "A term is required.", Array.Empty<object>()));

    var language = lang ?? "en";
    if (!LanguageTags.IsSupported(language))
        return Results.BadRequest(new ValidationProblem(
            "Unsupported language",
            $"Supported languages are: {string.Join(", ", LanguageTags.Supported.Order())}.",
            Array.Empty<object>()));

    // Both sources are queried concurrently; one being down must not hide the other.
    var wikidataTask = wikidata.FindCandidatesAsync(term, language, 5, ct);
    var dbpediaTask = dbpedia.FindCandidatesAsync(term, language, 5, ct);
    await Task.WhenAll(wikidataTask, dbpediaTask);

    var sources = new[] { await wikidataTask, await dbpediaTask };

    return Results.Ok(new
    {
        term,
        language,
        // Availability is reported per source so the UI can say "DBpedia is
        // unavailable" instead of silently showing fewer candidates.
        sources = sources.Select(s => new
        {
            name = s.SourceName,
            available = s.SourceAvailable,
            error = s.Error,
            fromCache = s.FromCache,
            elapsedMs = s.ElapsedMilliseconds,
            candidateCount = s.Candidates.Count,
        }),
        candidates = sources
            .SelectMany(s => s.Candidates)
            .OrderByDescending(c => c.Score)
            .Take(10),
    });
})
.WithName("GetCandidates")
.WithSummary("Candidate entities for a term from Wikidata and DBpedia, with per-source availability.");

app.Run();

// ---------------------------------------------------------------------------
// Helpers
// ---------------------------------------------------------------------------

static string Literal(VDS.RDF.Query.ISparqlResult row, string variable) =>
    row.TryGetBoundValue(variable, out var node) ? Value(node) : string.Empty;

static string Value(INode node) =>
    node is ILiteralNode literal ? literal.Value : node.ToString();

/// <summary>
/// Locates the semantic/ directory by walking up from the content root. Lets the API
/// run from the repository during development and from a mounted path in a container.
/// </summary>
static string FindSemanticDirectory(string contentRoot)
{
    var directory = new DirectoryInfo(contentRoot);
    while (directory is not null)
    {
        var candidate = Path.Combine(directory.FullName, "semantic");
        if (Directory.Exists(Path.Combine(candidate, "queries")))
            return candidate;
        directory = directory.Parent;
    }

    throw new DirectoryNotFoundException(
        $"Could not locate the 'semantic' directory above '{contentRoot}'. " +
        "Set Vox:SemanticPath explicitly.");
}

/// <summary>Marker type so the integration tests can reference the API's entry point.</summary>
public partial class Program;
