using Microsoft.Extensions.Logging.Abstractions;
using VDS.RDF;
using VDS.RDF.Parsing;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Semantic;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// Tests the SHACL gate with dotNetRDF's implementation. The same shapes are checked
/// independently by pySHACL (tests/integration/check_queries.py's sibling script) and
/// by Apache Jena through Fuseki's /vox/shacl endpoint; the three implementations
/// agreeing is what makes the shapes trustworthy rather than merely present.
/// </summary>
public class ShaclValidationTests
{
    private static readonly string ShapesPath = TestPaths.Semantic("shapes", "vox-shapes.ttl");

    private static ShaclValidator CreateValidator() =>
        new(ShapesPath, new VoxVocabulary(VoxVocabulary.FileBaseUri), NullLogger<ShaclValidator>.Instance);

    private static IGraph ParseTurtle(string turtle)
    {
        var graph = new Graph();
        graph.LoadFromString(turtle, new TurtleParser());
        return graph;
    }

    private const string Prefixes = """
        @prefix vox:     <https://example.org/vox/vocab#> .
        @prefix id:      <https://example.org/vox/id/> .
        @prefix skos:    <http://www.w3.org/2004/02/skos/core#> .
        @prefix schema:  <https://schema.org/> .
        @prefix dcterms: <http://purl.org/dc/terms/> .
        @prefix prov:    <http://www.w3.org/ns/prov#> .
        @prefix xsd:     <http://www.w3.org/2001/XMLSchema#> .
        @prefix wd:      <http://www.wikidata.org/entity/> .

        """;

    private const string ValidScheme = """
        id:s1 a skos:ConceptScheme ;
            dcterms:title "Scheme"@en ;
            dcterms:created "2026-12-17T09:00:00Z"^^xsd:dateTime ;
            dcterms:creator id:u1 .
        id:u1 a schema:Person ; schema:identifier "demo" .

        """;

    [Fact]
    public void The_seed_data_conforms()
    {
        var graph = new Graph();
        graph.LoadFromFile(TestPaths.Semantic("seed", "demo-collection.ttl"), new TurtleParser());

        var result = CreateValidator().Validate(graph);

        Assert.True(result.Conforms,
            "seed data must conform: " + string.Join(" | ", result.Violations.Select(v => v.Message)));
    }

    /// <summary>
    /// A deployment has its own domain. Shapes that still named the development one would
    /// target nothing there, and every graph would pass.
    /// </summary>
    [Fact]
    public void The_shapes_follow_the_configured_base_uri()
    {
        var vocabulary = new VoxVocabulary("https://vox.test/");
        var validator = new ShaclValidator(ShapesPath, vocabulary, NullLogger<ShaclValidator>.Instance);
        var invalid = vocabulary.LoadTurtle(TestPaths.Fixture("rdf", "invalid-concept.ttl"));

        // The same violations as under the development base: those of the vox: classes and
        // of the SPARQL constraints, which find their prefix in a literal, included.
        Assert.Equal(CreateValidator().Validate(ParseTurtle(
                File.ReadAllText(TestPaths.Fixture("rdf", "invalid-concept.ttl")))).Violations.Count,
            validator.Validate(invalid).Violations.Count);

        Assert.True(validator.Validate(
            vocabulary.LoadTurtle(TestPaths.Semantic("seed", "demo-collection.ttl"))).Conforms);
    }

    [Fact]
    public void The_invalid_fixture_is_rejected()
    {
        var graph = new Graph();
        graph.LoadFromFile(TestPaths.Fixture("rdf", "invalid-concept.ttl"), new TurtleParser());

        var result = CreateValidator().Validate(graph);

        Assert.False(result.Conforms);
        // The fixture plants eight distinct violations; every one must be detected.
        Assert.True(result.Violations.Count >= 8,
            $"expected at least 8 violations, got {result.Violations.Count}");
    }

    [Fact]
    public void A_concept_with_two_prefLabels_in_one_language_is_rejected()
    {
        var graph = ParseTurtle(Prefixes + ValidScheme + """
            id:c1 a skos:Concept ;
                skos:prefLabel "Ontology"@en , "Ontologies"@en ;
                skos:inScheme id:s1 .
            """);

        var result = CreateValidator().Validate(graph);

        Assert.False(result.Conforms);
        Assert.Contains(result.Violations, v => v.Message.Contains("one per language"));
    }

    [Fact]
    public void An_untagged_label_is_rejected()
    {
        var graph = ParseTurtle(Prefixes + ValidScheme + """
            id:c1 a skos:Concept ;
                skos:prefLabel "no language tag" ;
                skos:inScheme id:s1 .
            """);

        Assert.False(CreateValidator().Validate(graph).Conforms);
    }

    [Theory]
    [InlineData("1.5")]
    [InlineData("-0.1")]
    public void A_mapping_score_outside_the_unit_interval_is_rejected(string score)
    {
        var graph = ParseTurtle(Prefixes + ValidScheme + $$"""
            id:c1 a skos:Concept ; skos:prefLabel "X"@en ; skos:inScheme id:s1 .
            id:m1 a vox:ConceptMapping ;
                vox:mappingSubject id:c1 ;
                vox:mappingTarget wd:Q54837 ;
                vox:mappingSource vox:Wikidata ;
                vox:mappingScore {{score}} ;
                vox:mappingMethod "wikidata-search" ;
                vox:mappingStatus vox:Candidate ;
                prov:generatedAtTime "2026-12-17T09:00:00Z"^^xsd:dateTime .
            """);

        Assert.False(CreateValidator().Validate(graph).Conforms);
    }

    [Fact]
    public void A_mapping_target_that_is_a_string_rather_than_an_IRI_is_rejected()
    {
        // This is the constraint that keeps VoX from "linking" a term to a bare QID
        // string that resolves to nothing.
        var graph = ParseTurtle(Prefixes + ValidScheme + """
            id:c1 a skos:Concept ; skos:prefLabel "X"@en ; skos:inScheme id:s1 .
            id:m1 a vox:ConceptMapping ;
                vox:mappingSubject id:c1 ;
                vox:mappingTarget "Q54837" ;
                vox:mappingSource vox:Wikidata ;
                vox:mappingScore 0.9 ;
                vox:mappingMethod "wikidata-search" ;
                vox:mappingStatus vox:Candidate ;
                prov:generatedAtTime "2026-12-17T09:00:00Z"^^xsd:dateTime .
            """);

        var result = CreateValidator().Validate(graph);

        Assert.False(result.Conforms);
        Assert.Contains(result.Violations, v => v.Message.Contains("never a plain string"));
    }

    [Fact]
    public void An_automatic_mapping_without_a_score_is_rejected_but_a_manual_one_is_not()
    {
        const string body = """
            id:c1 a skos:Concept ; skos:prefLabel "X"@en ; skos:inScheme id:s1 .
            id:m1 a vox:ConceptMapping ;
                vox:mappingSubject id:c1 ;
                vox:mappingTarget wd:Q54837 ;
                vox:mappingSource vox:Wikidata ;
                vox:mappingMethod "{{METHOD}}" ;
                vox:mappingStatus vox:{{STATUS}} ;
                prov:generatedAtTime "2026-12-17T09:00:00Z"^^xsd:dateTime .
            """;

        var automatic = ParseTurtle(Prefixes + ValidScheme +
            body.Replace("{{METHOD}}", "wikidata-search").Replace("{{STATUS}}", "Candidate"));
        Assert.False(CreateValidator().Validate(automatic).Conforms);

        var manual = ParseTurtle(Prefixes + ValidScheme +
            body.Replace("{{METHOD}}", "manual").Replace("{{STATUS}}", "Manual"));
        var manualResult = CreateValidator().Validate(manual);
        Assert.True(manualResult.Conforms,
            "a manual mapping has no model confidence to report: " +
            string.Join(" | ", manualResult.Violations.Select(v => v.Message)));
    }

    [Fact]
    public void Personal_data_cannot_enter_the_domain_graph()
    {
        var graph = ParseTurtle(Prefixes + """
            id:u1 a schema:Person ;
                schema:identifier "demo" ;
                schema:email "someone@example.com" .
            """);

        var result = CreateValidator().Validate(graph);

        Assert.False(result.Conforms);
        Assert.Contains(result.Violations, v => v.Message.Contains("Email addresses"));
    }

    [Fact]
    public void An_occurrence_without_provenance_is_rejected()
    {
        var graph = ParseTurtle(Prefixes + ValidScheme + """
            id:c1 a skos:Concept ; skos:prefLabel "X"@en ; skos:inScheme id:s1 .
            id:p1 a schema:WebPage ;
                schema:url <https://example.org/page> ;
                dcterms:language "en" ;
                prov:generatedAtTime "2026-12-17T09:00:00Z"^^xsd:dateTime .
            id:o1 a vox:TermOccurrence ;
                vox:surfaceForm "X"@en ;
                vox:denotes id:c1 ;
                vox:occursIn id:p1 .
            """);

        var result = CreateValidator().Validate(graph);

        Assert.False(result.Conforms);
        Assert.Contains(result.Violations, v => v.Message.Contains("prov:wasDerivedFrom"));
    }

    [Fact]
    public void An_over_long_context_quotation_is_rejected()
    {
        // VoX stores short quotations, not documents. The 500-character ceiling is a
        // licensing and privacy control, so it is enforced by the model, not by the UI.
        var longContext = new string('x', 600);
        var graph = ParseTurtle(Prefixes + ValidScheme + $$"""
            id:c1 a skos:Concept ; skos:prefLabel "X"@en ; skos:inScheme id:s1 .
            id:p1 a schema:WebPage ;
                schema:url <https://example.org/page> ;
                dcterms:language "en" ;
                prov:generatedAtTime "2026-12-17T09:00:00Z"^^xsd:dateTime .
            id:o1 a vox:TermOccurrence ;
                vox:surfaceForm "X"@en ;
                vox:denotes id:c1 ;
                vox:occursIn id:p1 ;
                vox:context "{{longContext}}" ;
                prov:wasDerivedFrom id:p1 .
            """);

        var result = CreateValidator().Validate(graph);

        Assert.False(result.Conforms);
        Assert.Contains(result.Violations, v => v.Message.Contains("500 characters"));
    }
}
