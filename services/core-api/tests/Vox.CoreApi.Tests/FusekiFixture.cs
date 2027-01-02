using Microsoft.Extensions.Logging.Abstractions;
using Vox.CoreApi.Configuration;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Reasoning;
using Vox.CoreApi.Security;
using Vox.CoreApi.Semantic;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// Shared connection to the test store started by scripts/run-tests.sh.
///
/// Integration tests that need the store are skipped, not failed, when it is not
/// running: a developer without Docker still gets a green unit-test run, while CI
/// starts the service and therefore actually executes them. <see cref="SkipReason"/>
/// makes the skip visible instead of silent.
/// </summary>
public sealed class FusekiFixture : IAsyncLifetime
{
    public const string BaseUri = "https://example.org/vox/";

    /// <summary>The endpoint under test, so a test can demonstrate the unscoped hazard.</summary>
    public string QueryUrl { get; private set; } = "http://127.0.0.1:3031/vox/query";

    public bool Available { get; private set; }
    public string? SkipReason { get; private set; }
    public FusekiRdfStore Store { get; private set; } = null!;
    public ShaclValidator Validator { get; private set; } = null!;
    public VoxVocabulary Vocabulary { get; private set; } = null!;
    public VocabularyWriteService Writer { get; private set; } = null!;
    public CollectionCatalog Catalog { get; private set; } = null!;
    public InferenceService Inference { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        var queryUrl = Environment.GetEnvironmentVariable("VOX_TEST_FUSEKI_QUERY")
                       ?? "http://127.0.0.1:3031/vox/query";
        var updateUrl = Environment.GetEnvironmentVariable("VOX_TEST_FUSEKI_UPDATE")
                        ?? "http://127.0.0.1:3031/vox/update";

        QueryUrl = queryUrl;

        var options = new FusekiOptions
        {
            QueryUrl = queryUrl,
            UpdateUrl = updateUrl,
            GraphStoreUrl = updateUrl.Replace("/update", "/data"),
            TimeoutSeconds = 30,
        };

        Vocabulary = new VoxVocabulary(BaseUri);
        var queries = new SparqlQueryLibrary(Vocabulary, TestPaths.Semantic("queries"), TestPaths.Semantic("rules"));
        Validator = new ShaclValidator(TestPaths.Semantic("shapes", "vox-shapes.ttl"), Vocabulary,
            NullLogger<ShaclValidator>.Instance);

        Store = new FusekiRdfStore(queries, Vocabulary, options, NullLogger<FusekiRdfStore>.Instance);
        Catalog = new CollectionCatalog(Store, Vocabulary, NullLogger<CollectionCatalog>.Instance);
        Inference = new InferenceService(Store, Vocabulary, TestPaths.Semantic("rules"),
            NullLogger<InferenceService>.Instance);
        Writer = new VocabularyWriteService(Store, Validator, Vocabulary, Catalog, Inference,
            NullLogger<VocabularyWriteService>.Instance);

        var health = await Store.CheckHealthAsync();
        Available = health.Reachable;
        SkipReason = health.Reachable
            ? null
            : $"Fuseki is not reachable at {queryUrl}: {health.Error}. " +
              "Run scripts/run-tests.sh, which starts one.";
    }

    public Task DisposeAsync() => Task.CompletedTask;
}

[CollectionDefinition(Name)]
public sealed class FusekiCollection : ICollectionFixture<FusekiFixture>
{
    public const string Name = "fuseki";
}
