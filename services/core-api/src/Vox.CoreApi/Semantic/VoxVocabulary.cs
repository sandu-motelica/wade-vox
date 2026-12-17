using VDS.RDF;

namespace Vox.CoreApi.Semantic;

/// <summary>
/// Namespace and term constants. Centralised so that a vocabulary term is never
/// spelled as a string literal at a call site, where a typo would silently create a
/// different predicate instead of failing.
/// </summary>
public static class Ns
{
    public const string Skos    = "http://www.w3.org/2004/02/skos/core#";
    public const string Schema  = "https://schema.org/";
    public const string Dcterms = "http://purl.org/dc/terms/";
    public const string Prov    = "http://www.w3.org/ns/prov#";
    public const string Rdf     = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    public const string Rdfs    = "http://www.w3.org/2000/01/rdf-schema#";
    public const string Xsd     = "http://www.w3.org/2001/XMLSchema#";
    public const string Sh      = "http://www.w3.org/ns/shacl#";

    /// <summary>
    /// The VoX vocabulary namespace. It is derived from the configured base URI, so
    /// that a deployment under a real domain mints terms under that domain.
    /// </summary>
    public static string Vox(string baseUri) => $"{baseUri}vocab#";

    /// <summary>The namespace under which VoX mints instance identifiers.</summary>
    public static string Id(string baseUri) => $"{baseUri}id/";
}

/// <summary>
/// Resolves VoX vocabulary and instance IRIs against the configured base URI, and
/// registers the standard prefixes on a graph so serialized output is readable.
/// </summary>
public sealed class VoxVocabulary
{
    private readonly string _baseUri;

    public VoxVocabulary(string baseUri)
    {
        _baseUri = baseUri.EndsWith('/') ? baseUri : baseUri + "/";
        VocabNamespace = Ns.Vox(_baseUri);
        IdNamespace = Ns.Id(_baseUri);
    }

    public string VocabNamespace { get; }
    public string IdNamespace { get; }

    public Uri Vocab(string term) => new($"{VocabNamespace}{term}");
    public Uri Id(string localName) => new($"{IdNamespace}{localName}");

    // --- vox: terms used by the P1 write path -----------------------------------
    public Uri TermOccurrence  => Vocab("TermOccurrence");
    public Uri ConceptMapping  => Vocab("ConceptMapping");
    public Uri Denotes         => Vocab("denotes");
    public Uri SurfaceForm     => Vocab("surfaceForm");
    public Uri NormalizedForm  => Vocab("normalizedForm");
    public Uri Context         => Vocab("context");
    public Uri OccursIn        => Vocab("occursIn");
    public Uri ExtractionScore => Vocab("extractionScore");
    public Uri MappingSubject  => Vocab("mappingSubject");
    public Uri MappingTarget   => Vocab("mappingTarget");
    public Uri MappingSource   => Vocab("mappingSource");
    public Uri MappingScore    => Vocab("mappingScore");
    public Uri MappingMethod   => Vocab("mappingMethod");
    public Uri MappingStatus   => Vocab("mappingStatus");
    public Uri MappingExplanation => Vocab("mappingExplanation");

    public Uri StatusCandidate => Vocab("Candidate");
    public Uri StatusConfirmed => Vocab("Confirmed");
    public Uri StatusRejected  => Vocab("Rejected");
    public Uri StatusManual    => Vocab("Manual");

    public Uri SourceWikidata  => Vocab("Wikidata");
    public Uri SourceDBpedia   => Vocab("DBpedia");
    public Uri SourceSchemaOrg => Vocab("SchemaOrg");
    public Uri SourceLocal     => Vocab("LocalTaxonomy");

    /// <summary>Registers readable prefixes on a graph before serialization.</summary>
    public void ApplyPrefixes(IGraph graph)
    {
        graph.NamespaceMap.AddNamespace("vox", new Uri(VocabNamespace));
        graph.NamespaceMap.AddNamespace("id", new Uri(IdNamespace));
        graph.NamespaceMap.AddNamespace("skos", new Uri(Ns.Skos));
        graph.NamespaceMap.AddNamespace("schema", new Uri(Ns.Schema));
        graph.NamespaceMap.AddNamespace("dcterms", new Uri(Ns.Dcterms));
        graph.NamespaceMap.AddNamespace("prov", new Uri(Ns.Prov));
        graph.NamespaceMap.AddNamespace("xsd", new Uri(Ns.Xsd));
    }

    /// <summary>
    /// The SPARQL PREFIX block prepended to every stored query, so that the query
    /// files themselves stay portable across deployments with different base URIs.
    /// </summary>
    public string SparqlPrefixes =>
        $"""
         PREFIX vox:     <{VocabNamespace}>
         PREFIX id:      <{IdNamespace}>
         PREFIX skos:    <{Ns.Skos}>
         PREFIX schema:  <{Ns.Schema}>
         PREFIX dcterms: <{Ns.Dcterms}>
         PREFIX prov:    <{Ns.Prov}>
         PREFIX rdfs:    <{Ns.Rdfs}>
         PREFIX xsd:     <{Ns.Xsd}>

         """;
}
