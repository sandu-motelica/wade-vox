using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Vox.RecommendationApi.Configuration;
using Vox.RecommendationApi.Endpoints;
using Vox.RecommendationApi.Rdf;
using Vox.RecommendationApi.Recommendation;
using Vox.RecommendationApi.Security;

var builder = WebApplication.CreateBuilder(args);

var options = new RecommendationOptions();
builder.Configuration.GetSection("Recommendation").Bind(options);
options.Validate();

builder.Services.AddSingleton(options);
builder.Services.AddSingleton(options.Ranking);
builder.Services.AddSingleton(provider => new SparqlQueryLibrary(options.QueriesPath, options.BaseUri));
builder.Services.AddSingleton<ReadOnlyRdfStore>();
builder.Services.AddSingleton<ScopeResolver>();
builder.Services.AddSingleton<RecommendationService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<RequestOwner>();
builder.Services.AddOpenApi();

// Validates the tokens the Core API issues. The two services share only the signing
// key: this one cannot create an account, cannot issue a token, and cannot write.
var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.Auth.SigningKey));

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(jwt =>
    {
        jwt.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
        jwt.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = options.Auth.Issuer,
            ValidateAudience = true,
            ValidAudience = options.Auth.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,
            ValidateLifetime = true,
            // No skew, for the same reason as the Core API: five free minutes on an
            // expired token is a meaningful share of a token's life.
            ClockSkew = TimeSpan.Zero,
            NameClaimType = "sub",
        };
    });

// Authenticated by default. An endpoint that should be reachable without a token says
// so with AllowAnonymous, so forgetting to protect a new one fails closed.
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build());

const string CorsPolicy = "vox-clients";
builder.Services.AddCors(cors => cors.AddPolicy(CorsPolicy, policy => policy
    .WithOrigins(builder.Configuration["Recommendation:AllowedOrigins"]?.Split(',')
                 ?? ["http://127.0.0.1:5173", "http://localhost:5173"])
    .WithMethods("GET", "OPTIONS")
    .WithHeaders("Content-Type", "Authorization")));

var app = builder.Build();

if (app.Environment.IsDevelopment()) app.MapOpenApi();

app.UseCors(CorsPolicy);
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", async (ReadOnlyRdfStore store, ScopeResolver scopes, CancellationToken ct) =>
{
    // Health means "can this service do its job", which for a read-only service means
    // reaching the store. Reported from an actual query against the public taxonomy
    // rather than from a ping, because a reachable Fuseki with an unloaded dataset
    // would pass a ping and fail every request.
    try
    {
        var topics = await store.SelectAsync(
            "q21-topic-catalogue", scopes.PublicTaxonomyScope,
            SparqlParameters.Empty.WithText("lang", "en"), ct);
        var concepts = topics.Sum(row => int.Parse(((VDS.RDF.ILiteralNode)row["conceptCount"]).Value));

        return Results.Ok(new
        {
            status = concepts > 0 ? "healthy" : "degraded",
            tripleStore = new { reachable = true, publicConcepts = concepts },
            detail = concepts > 0
                ? null
                : "The public taxonomy graph is empty. See the log of the semantic-loader container.",
        });
    }
    catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
    {
        return Results.Json(new
        {
            status = "unhealthy",
            tripleStore = new { reachable = false, error = error.Message },
        }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
})
.WithName("Health")
.AllowAnonymous();

app.MapRecommendationEndpoints();

app.Run();

/// <summary>Exposed so the test host can drive this application in-process.</summary>
public partial class Program;
