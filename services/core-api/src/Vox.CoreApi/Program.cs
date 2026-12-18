using System.Net.Mime;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using VDS.RDF;
using VDS.RDF.Writing;
using Vox.CoreApi.Configuration;
using Vox.CoreApi.Endpoints;
using Vox.CoreApi.External;
using Vox.CoreApi.Extraction;
using Vox.CoreApi.Linking;
using Vox.CoreApi.Profiles;
using Vox.CoreApi.Reasoning;
using Vox.CoreApi.LinkedData;
using Vox.CoreApi.Security;
using Vox.CoreApi.Models;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Semantic;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------------------
// Configuration
// ---------------------------------------------------------------------------

builder.Services.AddOptions<VoxOptions>()
    .Bind(builder.Configuration.GetSection(VoxOptions.SectionName))
    .Validate(options => !options.Validate(builder.Environment.IsDevelopment()).Any(),
        "Invalid Vox configuration; see logs for the specific problems.")
    .ValidateOnStart();

var voxOptions = builder.Configuration.GetSection(VoxOptions.SectionName).Get<VoxOptions>() ?? new VoxOptions();
var configurationErrors = voxOptions.Validate(builder.Environment.IsDevelopment()).ToList();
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

// Makes the [Required]/[MinLength]/[MaxLength] annotations on the request contracts
// actually enforced. Without this they are documentation: a request missing a required
// field reached the RDF writer and failed there with a 500 and no usable message,
// instead of being refused as the 400 the contract promises.
builder.Services.AddValidation();

builder.Services.AddSingleton(provider => new SparqlQueryLibrary(
    provider.GetRequiredService<VoxVocabulary>(),
    Path.Combine(semanticRoot, "queries"),
    Path.Combine(semanticRoot, "rules")));

builder.Services.AddSingleton(provider => new ShaclValidator(
    Path.Combine(semanticRoot, "shapes", "vox-shapes.ttl"),
    provider.GetRequiredService<ILogger<ShaclValidator>>()));

builder.Services.AddSingleton<IRdfStore, FusekiRdfStore>();
builder.Services.AddSingleton<VocabularyWriteService>();

// Authentication and authorization.
//
// These are two different things and the distinction is the point of this phase:
//   - Authentication (here) establishes *who* the caller is, by checking a signature
//     over a token this server issued after verifying a password.
//   - Authorization (CollectionCatalog + GraphScope) decides *what* that identity may
//     read, by naming the graphs it owns on the SPARQL protocol request.
//
// P2 had the second without the first. Isolation was real -- a request could not read
// a graph it did not name -- but the identity it isolated on was whatever the caller
// typed into a header, so it was not access control.
builder.Services.AddSingleton(voxOptions.Nlp);
builder.Services.AddSingleton(voxOptions.Auth);
builder.Services.AddSingleton<PasswordHasher>();
builder.Services.AddSingleton<SignInThrottle>();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddSingleton<AccountStore>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<CollectionCatalog>();
builder.Services.AddScoped<RequestUser>();

builder.Services
    .AddAuthentication(Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenService(voxOptions.Auth).ValidationParameters;

        // Tokens are bearer credentials. Over plain HTTP anyone on the path can take
        // one and use it, so require HTTPS outside development, where the API is
        // reached on localhost.
        options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
    });

// Every endpoint requires a token unless it opts out with AllowAnonymous. A default
// that denies means a new endpoint is private until someone decides otherwise, rather
// than public until someone remembers.
builder.Services.AddAuthorization(options =>
    options.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build());

// Extraction. The HTML parser is a singleton because its AngleSharp context is
// expensive to build and safe to share: it holds no per-request state.
builder.Services.AddSingleton<HtmlDocumentParser>();
builder.Services.AddSingleton<ExtractionService>();

// Entity linking. The disambiguation service holds no state of its own; the caching
// and the HTTP clients live in the adapters it composes.
builder.Services.AddSingleton<DisambiguationService>();
builder.Services.AddSingleton<MappingService>();
builder.Services.AddSingleton<ProfileStore>();

// Reasoning. The rules are read from disk at startup, so the set of entailments the
// system makes is the set of files a reviewer can open.
builder.Services.AddSingleton(provider => new InferenceService(
    provider.GetRequiredService<IRdfStore>(),
    provider.GetRequiredService<VoxVocabulary>(),
    Path.Combine(semanticRoot, "rules"),
    provider.GetRequiredService<ILogger<InferenceService>>()));

// Automatic recomputation. A write marks its collection stale and returns; this is
// what later acts on the marking, so a collection does not sit holding assertions
// whose consequences are missing until somebody presses a button.
builder.Services.AddSingleton<InferenceMaintenance>();
builder.Services.AddHostedService<InferenceMaintenanceWorker>();

builder.Services.AddSingleton<SharingService>();
builder.Services.AddSingleton<PublicResourceService>();

builder.Services.AddHttpClient<NlpClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(voxOptions.Nlp.TimeoutSeconds);
});

// The browser clients -- the extension and the dashboard -- are on other origins, so
// they need CORS. Only the methods and headers the API actually uses are allowed, and
// credentials are not: the token travels in the Authorization header, never in a
// cookie, so there is nothing for a cross-site request to replay.
// A per-address ceiling on the whole API. This is the crude-flooding limit, not the
// account-protection one: that is SignInThrottle, which counts failed sign-ins per
// identifier because an address is the wrong thing to count when the target is one
// account. See RateLimitOptions for why both exist.
//
// The window is deliberately generous. One address is many callers behind a NAT, a
// lab or a CI runner, and a limit tight enough to inconvenience an attacker here would
// lock out a classroom first.
builder.Services.AddRateLimiter(limiter =>
{
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        if (!voxOptions.RateLimits.Enabled)
            return RateLimitPartition.GetNoLimiter("disabled");

        // The address as the framework sees it. A deployment behind a proxy must
        // configure forwarded headers for this to mean anything; until it does, every
        // request appears to come from the proxy, which is why this limit is a backstop
        // and the sign-in throttle is the control that actually protects an account.
        var address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        return RateLimitPartition.GetFixedWindowLimiter(address, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = voxOptions.RateLimits.RequestsPerMinutePerAddress,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });
    });

    limiter.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.Headers.RetryAfter = "60";
        await context.HttpContext.Response.WriteAsJsonAsync(new ValidationProblem(
            "Too many requests",
            "This address has made too many requests. Try again in a minute.",
            Array.Empty<object>(), ErrorCodes.TooManyAttempts), token);
    };
});

builder.Services.AddCors(cors => cors.AddPolicy("extension", policy => policy
    .SetIsOriginAllowed(_ => true)
    .WithMethods("GET", "POST", "PATCH", "DELETE", "OPTIONS")
    .WithHeaders("Content-Type", "Authorization")));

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
                shacl.Result.Violations.Cast<object>().ToList(), ErrorCodes.ShaclViolation));
            return;

        case CollectionNotFoundException notFound:
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(new ValidationProblem(
                "Collection not found", notFound.Message, Array.Empty<object>(),
                ErrorCodes.CollectionNotFound));
            return;

        case NlpUnavailableException nlp:
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsJsonAsync(new ValidationProblem(
                "Analysis unavailable", nlp.Message, Array.Empty<object>(),
                ErrorCodes.AnalysisUnavailable));
            return;

        // A body that is not JSON, or that cannot bind, is the caller's mistake.
        // It reached the default branch and was reported as a server error.
        case BadHttpRequestException badRequest:
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new ValidationProblem(
                "Malformed request",
                "The request body could not be read as JSON matching this endpoint's contract.",
                Array.Empty<object>(), ErrorCodes.MalformedRequest));
            return;

        case ArgumentException argument:
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new ValidationProblem(
                "Invalid request", argument.Message, Array.Empty<object>(),
                ErrorCodes.InvalidRequest));
            return;

        default:
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await context.Response.WriteAsJsonAsync(new ValidationProblem(
                "Unexpected error", "The request could not be completed.",
                Array.Empty<object>(), ErrorCodes.UnexpectedError));
            return;
    }
}));

app.UseCors("extension");

// Before authentication: a flood should be shed before it costs a signature check.
app.UseRateLimiter();

// Order matters: authentication fills in the caller's claims, authorization then
// enforces the fallback policy against them.
app.UseAuthentication();
app.UseAuthorization();

// The capture endpoint receives whole pages; the default 30 MB form limit is not
// what bounds this, ExtractionRequest.MaxHtmlLength is, and it reports why.
if (app.Environment.IsDevelopment())
    app.MapOpenApi();

// ---------------------------------------------------------------------------
// Endpoints — grouped by concern. The full contract lives in contracts/openapi.yaml.
// ---------------------------------------------------------------------------

// ---------------------------------------------------------------------------
// Startup task: materialize SKOS entailments in the public taxonomy.
//
// The public taxonomy belongs to no user, so no owner can trigger reasoning on it
// through the API -- and it is the graph the recommender draws every candidate from,
// so its hierarchy is the one that most needs to be complete. Doing it here keeps the
// Core API the only writer, which a step in the load script would not.
//
// Safe to repeat: the rules exclude what is already present, so a restart adds
// nothing. Failure is logged and does not stop the API: a reachable store with
// un-materialized entailments is a degraded system, while refusing to start is an
// unavailable one.
// ---------------------------------------------------------------------------
_ = Task.Run(async () =>
{
    using var scope = app.Services.CreateScope();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    try
    {
        var inference = scope.ServiceProvider.GetRequiredService<InferenceService>();
        var vocabulary = scope.ServiceProvider.GetRequiredService<VoxVocabulary>();
        var publicGraph = new Uri($"{vocabulary.GraphNamespace}public/taxonomy");

        var report = await inference.MaterializeAsync(publicGraph);
        logger.LogInformation(
            "Public taxonomy reasoning: {Count} triple(s) added over {Rounds} round(s)",
            report.TriplesAdded, report.Rounds);
    }
    catch (Exception error)
    {
        logger.LogWarning(error,
            "Could not materialize entailments in the public taxonomy; it will be retried at next start.");
    }
});

app.MapAuthEndpoints();
app.MapOperationsEndpoints();
app.MapCollectionEndpoints();
app.MapExtractionEndpoints();
app.MapLinkingEndpoints();
app.MapTermEndpoints();
app.MapProfileEndpoints();
app.MapLinkedDataEndpoints();

app.Run();

// ---------------------------------------------------------------------------
// Helpers
// ---------------------------------------------------------------------------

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
