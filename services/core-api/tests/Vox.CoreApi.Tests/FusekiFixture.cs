using Microsoft.Extensions.Logging.Abstractions;
using Vox.CoreApi.Configuration;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Semantic;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// Shared connection to the Fuseki instance started by docker compose.
///
/// Integration tests that need the store are skipped, not failed, when it is not
/// running: a developer without Docker still gets a green unit-test run, while CI
/// starts the service and therefore actually executes them. <see cref="SkipReason"/>
/// makes the skip visible instead of silent.
/// </summary>
public sealed class FusekiFixture : IAsyncLifetime
{
    public const string BaseUri = "https://example.org/vox/";

    public bool Available { get; private set; }
    public string? SkipReason { get; private set; }
    public FusekiRdfStore Store { get; private set; } = null!;
    public ShaclValidator Validator { get; private set; } = null!;
    public VoxVocabulary Vocabulary { get; private set; } = null!;
    public VocabularyWriteService Writer { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        var queryUrl = Environment.GetEnvironmentVariable("VOX_TEST_FUSEKI_QUERY")
                       ?? "http://127.0.0.1:3030/vox/query";
        var updateUrl = Environment.GetEnvironmentVariable("VOX_TEST_FUSEKI_UPDATE")
                        ?? "http://127.0.0.1:3030/vox/update";

        var options = new FusekiOptions
        {
            QueryUrl = queryUrl,
            UpdateUrl = updateUrl,
            GraphStoreUrl = updateUrl.Replace("/update", "/data"),
            TimeoutSeconds = 30,
        };

        Vocabulary = new VoxVocabulary(BaseUri);
        var queries = new SparqlQueryLibrary(TestPaths.Semantic("queries"), Vocabulary);
        Validator = new ShaclValidator(TestPaths.Semantic("shapes", "vox-shapes.ttl"),
            NullLogger<ShaclValidator>.Instance);

        Store = new FusekiRdfStore(queries, Vocabulary, options, NullLogger<FusekiRdfStore>.Instance);
        Writer = new VocabularyWriteService(Store, Validator, Vocabulary,
            NullLogger<VocabularyWriteService>.Instance);

        var health = await Store.CheckHealthAsync();
        Available = health.Reachable;
        SkipReason = health.Reachable
            ? null
            : $"Fuseki is not reachable at {queryUrl}: {health.Error}. " +
              "Start it with 'docker compose up -d fuseki'.";
    }

    public Task DisposeAsync() => Task.CompletedTask;
}

[CollectionDefinition(Name)]
public sealed class FusekiCollection : ICollectionFixture<FusekiFixture>
{
    public const string Name = "fuseki";
}
