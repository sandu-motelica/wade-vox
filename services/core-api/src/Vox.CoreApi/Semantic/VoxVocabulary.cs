using VDS.RDF;
using VDS.RDF.Parsing;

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

    /// <summary>The namespace of named graphs. Graphs are addressed, so they are IRIs.</summary>
    public static string Graph(string baseUri) => $"{baseUri}graph/";
}

/// <summary>
/// Resolves VoX vocabulary and instance IRIs against the configured base URI, and
/// registers the standard prefixes on a graph so serialized output is readable.
/// </summary>
public sealed class VoxVocabulary
{
    /// <summary>
    /// The base that every file in semantic/ is written against, so that the files stay
    /// valid RDF on their own. scripts/load-semantic-assets.sh replaces the same one.
    /// </summary>
    public const string FileBaseUri = "https://example.org/vox/";

    private readonly string _baseUri;

    public VoxVocabulary(string baseUri)
    {
        _baseUri = baseUri.EndsWith('/') ? baseUri : baseUri + "/";
        VocabNamespace = Ns.Vox(_baseUri);
        IdNamespace = Ns.Id(_baseUri);
        GraphNamespace = Ns.Graph(_baseUri);
    }

    /// <summary>
    /// Reads a Turtle file from semantic/ with the configured base URI in place of the one
    /// it is written against. The text is replaced, not only the prefixes, because SHACL
    /// also names the namespace in a literal (sh:namespace).
    /// </summary>
    public IGraph LoadTurtle(string path)
    {
        var graph = new Graph();
        graph.LoadFromString(File.ReadAllText(path).Replace(FileBaseUri, _baseUri), new TurtleParser());
        return graph;
    }

    public string VocabNamespace { get; }
    public string IdNamespace { get; }
    public string GraphNamespace { get; }

    /// <summary>The IRI of the vocabulary itself, the document its terms are defined in.</summary>
    public Uri VocabularyDocument => new($"{_baseUri}vocab");

    /// <summary>The graph that holds the definitions of the vox: terms.</summary>
    public Uri OntologyGraph => new($"{GraphNamespace}ontology");

    /// <summary>The shared taxonomy every recommendation comes from.</summary>
    public Uri PublicTaxonomyGraph => new($"{GraphNamespace}public/taxonomy");

    /// <summary>
    /// The named graph that holds one collection and everything in it. One graph per
    /// collection is what makes authorization a dataset-level property rather than a
    /// filter someone has to remember to write.
    /// </summary>
    public Uri GraphForCollection(string collectionLocalName) =>
        new($"{GraphNamespace}collection/{collectionLocalName}");

    public Uri Vocab(string term) => new($"{VocabNamespace}{term}");
    public Uri Id(string localName) => new($"{IdNamespace}{localName}");

    // --- vox: terms used by the write path -----------------------------------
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

    // --- vox: the authorization index ---------------------------------------------------
    /// <summary>Links a catalogued collection to the named graph that holds it.</summary>
    public Uri InGraph         => Vocab("inGraph");

    // Accounts. Named here so that no part of the application has to spell a
    // credential IRI inline, and so that a search for "PasswordHash" finds every use.
    public Uri Account => Vocab("Account");
    public Uri PasswordHash => Vocab("passwordHash");
    public Uri PasswordSalt => Vocab("passwordSalt");
    public Uri HashIterations => Vocab("hashIterations");
    public Uri OwnedBy => Vocab("ownedBy");

    // --- vox: terms for preferences and interactions ----------------------------
    // Used by the profile and the recommender. Using the terms already modelled -- weighted preferences, interaction
    // types -- rather than minting parallel ones keeps one vocabulary for one idea.
    public Uri TopicPreference   => Vocab("TopicPreference");
    public Uri HasPreference     => Vocab("hasPreference");
    public Uri PreferredTopic    => Vocab("preferredTopic");
    public Uri PreferenceWeight  => Vocab("preferenceWeight");
    public Uri PreferredLanguage => Vocab("preferredLanguage");
    public Uri Interaction       => Vocab("Interaction");
    public Uri InteractionActor  => Vocab("interactionActor");
    public Uri InteractionTarget => Vocab("interactionTarget");
    public Uri InteractionType   => Vocab("interactionType");
    public Uri LikedRecommendation    => Vocab("LikedRecommendation");
    public Uri DismissedRecommendation => Vocab("DismissedRecommendation");

    // --- vox: terms for sharing and inference ------------------------------
    public Uri Visibility    => Vocab("visibility");
    public Uri VisibilityPublic  => Vocab("Public");
    public Uri VisibilityPrivate => Vocab("Private");
    public Uri PublishedAt   => Vocab("publishedAt");

    public Uri InferredBy    => Vocab("inferredBy");
    public Uri RuleBroaderNarrowerInverse => Vocab("BroaderNarrowerInverse");
    public Uri RuleBroaderTransitive      => Vocab("BroaderTransitive");
    public Uri RuleRelatedSymmetric       => Vocab("RelatedSymmetric");
    public Uri RuleSchemeMembership       => Vocab("SchemeMembership");

    // --- freshness of a collection's materialized entailments --------------
    /// <summary>Marks a reified statement as one a person asserted.</summary>
    public Uri AssertedAt => Vocab("assertedAt");

    /// <summary>Marks a reified statement as a suggested relation a person refused.</summary>
    public Uri RejectedAt => Vocab("rejectedAt");

    public Uri InferencesMaterializedAt => Vocab("inferencesMaterializedAt");
    public Uri InferencesStaleSince     => Vocab("inferencesStaleSince");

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
         PREFIX rdf:     <{Ns.Rdf}>
         PREFIX rdfs:    <{Ns.Rdfs}>
         PREFIX xsd:     <{Ns.Xsd}>
         PREFIX wdt:     <http://www.wikidata.org/prop/direct/>

         """;
}
