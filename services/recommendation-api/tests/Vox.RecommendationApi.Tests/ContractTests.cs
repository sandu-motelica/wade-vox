using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Vox.RecommendationApi.Tests;

/// <summary>
/// Checks that <c>contracts/openapi-recommendation.yaml</c> describes the service
/// that actually runs.
///
/// The Core API has the same pair of tests, for a reason worth repeating: a
/// working endpoint was once silently absent from the contract because a duplicate YAML
/// key had overwritten it, and the schema validator did not care — it checks that a
/// document is well formed, not that it is true.
/// </summary>
public sealed class ContractTests : IClassFixture<RecommendationApiFactory>
{
    private readonly RecommendationApiFactory _api;

    public ContractTests(RecommendationApiFactory api) => _api = api;

    [Fact]
    public void Every_route_the_service_maps_is_in_its_openapi_document()
    {
        var missing = MappedRoutes().Where(route => !DocumentedPaths().Contains(route)).Order().ToList();

        Assert.True(missing.Count == 0,
            "These routes are implemented but not in contracts/openapi-recommendation.yaml:"
            + Environment.NewLine + string.Join(Environment.NewLine, missing));
    }

    [Fact]
    public void Every_path_in_the_document_is_actually_routed()
    {
        var mapped = MappedRoutes();
        var phantom = DocumentedPaths().Where(path => !mapped.Contains(path)).Order().ToList();

        // A contract promising an endpoint nobody implemented is worse than one that
        // omits a real endpoint: a client written against it fails at run time.
        Assert.True(phantom.Count == 0,
            "These paths are documented but not routed:"
            + Environment.NewLine + string.Join(Environment.NewLine, phantom));
    }

    private static HashSet<string> DocumentedPaths()
    {
        var yaml = File.ReadAllLines(
            Path.Combine(TestPaths.RepositoryRoot, "contracts", "openapi-recommendation.yaml"));
        var paths = new HashSet<string>(StringComparer.Ordinal);

        var inPaths = false;
        foreach (var line in yaml)
        {
            if (line.StartsWith("paths:", StringComparison.Ordinal)) { inPaths = true; continue; }
            if (inPaths && line.Length > 0 && !char.IsWhiteSpace(line[0])) break;

            // Line-wise, not parsed: a YAML parser keeps the last of two duplicate
            // keys without complaining, which is the defect being guarded against.
            if (inPaths && Regex.IsMatch(line, @"^  /\S*:\s*$"))
                paths.Add(line.Trim().TrimEnd(':'));
        }

        return paths;
    }

    private HashSet<string> MappedRoutes() =>
        _api.Services.GetRequiredService<IEnumerable<EndpointDataSource>>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(endpoint => "/" + endpoint.RoutePattern.RawText!.TrimStart('/'))
            .Where(route => !route.StartsWith("/openapi", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);
}
