using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vox.CoreApi.Configuration;
using Vox.CoreApi.External;
using Xunit;
using Xunit.Abstractions;

namespace Vox.CoreApi.Tests;

/// <summary>
/// Pins the shape of the generated DBpedia query without needing the endpoint.
///
/// This exists because the public endpoint is unreliable enough that a broken query
/// and an unavailable service look identical from the outside. These assertions fail
/// loudly if the query ever regresses to a form that cannot use DBpedia's index.
/// </summary>
public class QueryShapeTests
{
    private readonly ITestOutputHelper _output;
    public QueryShapeTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void CaseVariants_covers_the_capitalisations_DBpedia_actually_uses()
    {
        var variants = DBpediaAdapter.CaseVariants("Linked Data");

        // DBpedia labels this resource "Linked data": sentence case must be included.
        Assert.Contains("Linked data", variants);
        Assert.Contains("Linked Data", variants);
        Assert.Contains("linked data", variants);

        // Bounded and duplicate-free, so the query stays small and cacheable.
        Assert.True(variants.Count <= 4);
        Assert.Equal(variants.Count, variants.Distinct().Count());
    }

    [Fact]
    public void CaseVariants_of_an_already_lowercase_term_does_not_duplicate()
    {
        var variants = DBpediaAdapter.CaseVariants("linked data");
        Assert.Equal(variants.Count, variants.Distinct().Count());
    }

    [Fact]
    public void CaseVariants_of_blank_input_is_empty()
    {
        Assert.Empty(DBpediaAdapter.CaseVariants("   "));
    }

    [Fact]
    public void The_generated_query_binds_the_label_rather_than_scanning_every_label()
    {
        // No network needed: the builder is directly testable.
        // The query text itself is asserted through the public helper that builds it.
        var queryText = DBpediaAdapter.BuildCandidateQuery("Linked Data", "en", 5)!;
        _output.WriteLine(queryText);

        // The index-friendly form: ?label is bound by VALUES before the triple pattern.
        Assert.Contains("VALUES ?label", queryText);
        Assert.Contains("\"Linked data\"@en", queryText);

        // The form that made the endpoint time out must never come back.
        Assert.DoesNotContain("LCASE(STR(?label))", queryText);
    }
}
