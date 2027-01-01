using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;
using VDS.RDF;
using VDS.RDF.Writing;

namespace Vox.CoreApi.Endpoints;

/// <summary>
/// Serves a graph in the serialization the caller asked for.
///
/// Content negotiation matters more here than in a typical API: the whole point of
/// publishing RDF is that another agent can consume it, and that agent states what it
/// can read through <c>Accept</c>. Advertising four media types while always returning
/// Turtle — which is what this endpoint did until an HTTP-level test checked — is a
/// contract the server does not keep.
///
/// An explicit <c>?format=</c> wins over <c>Accept</c>, because it is the more
/// specific instruction and it is what a browser address bar can express.
/// </summary>
public static class RdfResults
{
    public const string Turtle = "text/turtle";
    public const string JsonLd = "application/ld+json";
    public const string NTriples = "application/n-triples";
    public const string RdfXml = "application/rdf+xml";

    private static readonly Dictionary<string, string> FormatAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["turtle"] = Turtle, ["ttl"] = Turtle, ["text/turtle"] = Turtle,
        ["jsonld"] = JsonLd, ["json-ld"] = JsonLd, ["application/ld+json"] = JsonLd,
        ["ntriples"] = NTriples, ["nt"] = NTriples, ["application/n-triples"] = NTriples,
        ["rdfxml"] = RdfXml, ["xml"] = RdfXml, ["application/rdf+xml"] = RdfXml,
    };

    /// <summary>Media types we can produce, best first, used to break an Accept tie.</summary>
    private static readonly string[] Supported = [Turtle, JsonLd, NTriples, RdfXml];

    /// <summary>
    /// Writes the graph, or returns 406 when the caller asked only for things we
    /// cannot produce. Returning Turtle to a client that said it cannot read Turtle
    /// is worse than refusing: it looks like success.
    /// </summary>
    public static IResult Negotiated(IGraph graph, string? format, HttpRequest request)
    {
        if (!string.IsNullOrWhiteSpace(format))
        {
            if (!FormatAliases.TryGetValue(format.Trim(), out var explicitType))
                return Results.Json(new
                {
                    title = "Unsupported format",
                    detail = $"'{format}' is not an RDF serialization this endpoint produces. " +
                             $"Supported: {string.Join(", ", Supported)}.",
                    errors = Array.Empty<object>(),
                }, statusCode: StatusCodes.Status400BadRequest);

            return Write(graph, explicitType);
        }

        var accepted = Negotiate(request);
        return accepted is null
            ? Results.Json(new
            {
                title = "Not acceptable",
                detail = $"This endpoint produces {string.Join(", ", Supported)}.",
                errors = Array.Empty<object>(),
            }, statusCode: StatusCodes.Status406NotAcceptable)
            : Write(graph, accepted);
    }

    /// <summary>
    /// The best supported media type for this request, or null if there is none.
    /// Absent or wildcard Accept means Turtle: it is the most readable of the four,
    /// which is what a person pasting the URL into a browser wants.
    /// </summary>
    private static string? Negotiate(HttpRequest request)
    {
        var headers = request.GetTypedHeaders().Accept;
        if (headers is null || headers.Count == 0) return Turtle;

        var ranked = headers
            .Where(h => h.Quality is null or > 0)
            .OrderByDescending(h => h.Quality ?? 1.0)
            .ToList();

        if (ranked.Count == 0) return null;

        foreach (var entry in ranked)
        {
            var value = entry.MediaType.Value;
            if (value is null) continue;
            if (value is "*/*") return Turtle;

            // "application/*" is rare but legal, and three of the four are under it.
            if (value.EndsWith("/*", StringComparison.Ordinal))
            {
                var prefix = value[..^1];
                var match = Supported.FirstOrDefault(s => s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
                if (match is not null) return match;
                continue;
            }

            if (FormatAliases.TryGetValue(value, out var mapped)) return mapped;
        }

        return null;
    }

    /// <summary>
    /// Writes the graph as UTF-8 bytes. A plain string writer reports UTF-16, which
    /// <see cref="RdfXmlWriter"/> copies into the XML declaration, so the document would
    /// name an encoding it is not in.
    /// </summary>
    private static IResult Write(IGraph graph, string mediaType)
    {
        using var buffer = new MemoryStream();
        using (var output = new StreamWriter(buffer, new UTF8Encoding(false), leaveOpen: true))
        {
            // JSON-LD is written by an IStoreWriter rather than an IRdfWriter, because the
            // format describes a dataset. The single graph is wrapped for it.
            if (mediaType == JsonLd)
            {
                var dataset = new TripleStore();
                dataset.Add(graph);
                new JsonLdWriter().Save(dataset, output, leaveOpen: true);
            }
            else
            {
                IRdfWriter writer = mediaType switch
                {
                    NTriples => new NTriplesWriter(),
                    RdfXml => new RdfXmlWriter(),
                    _ => new CompressingTurtleWriter(),
                };
                writer.Save(graph, output, leaveOpen: true);
            }
        }

        // The only text/* type here: without a charset, a browser guesses one and shows
        // Romanian letters wrongly.
        return Results.Bytes(buffer.ToArray(),
            mediaType == Turtle ? $"{Turtle}; charset=utf-8" : mediaType);
    }
}
