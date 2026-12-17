using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// Checks that <c>contracts/openapi.yaml</c> describes the API that actually runs.
///
/// This exists because of a real P2 defect: <c>POST /collections/{id}/terms</c> was
/// implemented, tested and working, and silently absent from the contract — a
/// duplicate YAML path key had overwritten it. Nothing noticed, because the schema
/// validator only checks that the document is well formed, not that it is true.
///
/// The routes are read from the running application rather than from the source, so
/// a route that exists only in a comment does not count, and one added without a
/// contract entry fails here.
/// </summary>
[Collection(VoxApiCollection.Name)]
public sealed class ContractTests
{
    private readonly VoxApiFactory _api;

    public ContractTests(VoxApiFactory api) => _api = api;

    [SkippableFact]
    public void Every_route_the_application_maps_is_in_the_openapi_document()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        var documented = DocumentedPaths();
        var mapped = MappedRoutes();

        var missing = mapped.Where(route => !documented.Contains(route)).Order().ToList();

        Assert.True(missing.Count == 0,
            "These routes are implemented but not in contracts/openapi.yaml:" +
            Environment.NewLine + string.Join(Environment.NewLine, missing));
    }

    [SkippableFact]
    public void Every_path_in_the_openapi_document_is_actually_routed()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        var documented = DocumentedPaths();
        var mapped = MappedRoutes();

        // The other direction matters just as much: a contract that promises an
        // endpoint nobody implemented is worse than one that omits a real endpoint,
        // because a client written against it fails at run time.
        var phantom = documented.Where(path => !mapped.Contains(path)).Order().ToList();

        Assert.True(phantom.Count == 0,
            "These paths are documented but not routed:" +
            Environment.NewLine + string.Join(Environment.NewLine, phantom));
    }

    /// <summary>Top-level keys of the document's <c>paths:</c> block.</summary>
    private static HashSet<string> DocumentedPaths()
    {
        var yaml = File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot, "contracts", "openapi.yaml"));
        var paths = new HashSet<string>(StringComparer.Ordinal);

        var inPaths = false;
        foreach (var line in yaml)
        {
            if (line.StartsWith("paths:", StringComparison.Ordinal)) { inPaths = true; continue; }

            // A new top-level key ends the block. Read line-wise rather than with a
            // YAML parser on purpose: a parser silently keeps the last of two
            // duplicate keys, which is precisely the defect this test exists to catch.
            if (inPaths && line.Length > 0 && !char.IsWhiteSpace(line[0])) break;

            if (inPaths && Regex.IsMatch(line, @"^  /\S*:\s*$"))
                paths.Add(line.Trim().TrimEnd(':'));
        }

        return paths;
    }

    private HashSet<string> MappedRoutes()
    {
        var sources = _api.Services.GetRequiredService<IEnumerable<EndpointDataSource>>();

        return sources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(endpoint => "/" + endpoint.RoutePattern.RawText!.TrimStart('/'))
            // The OpenAPI document itself is served only in development and is not
            // part of the contract it describes.
            .Where(route => !route.StartsWith("/openapi", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);
    }
}
