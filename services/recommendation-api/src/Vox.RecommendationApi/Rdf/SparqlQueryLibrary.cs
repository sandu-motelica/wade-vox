using System.Text;

namespace Vox.RecommendationApi.Rdf;

/// <summary>
/// Loads the versioned SPARQL queries from semantic/queries and serves them by name.
///
/// The same files the Core API runs, mounted into this container too. They are files
/// rather than C# string constants so that a reviewer can paste one into the Fuseki
/// UI unchanged, and so the report can cite the artefact the service actually runs.
///
/// Each file's own PREFIX block is replaced with one derived from the configured base
/// URI, so the queries can be written against the documentation namespace while a
/// deployment under a real domain still resolves.
/// </summary>
public sealed class SparqlQueryLibrary
{
    private readonly Dictionary<string, string> _queries;
    private readonly string _prefixes;

    public SparqlQueryLibrary(string queriesDirectory, string baseUri)
    {
        var root = baseUri.EndsWith('/') ? baseUri : baseUri + "/";
        _prefixes = new StringBuilder()
            .AppendLine("PREFIX skos:    <http://www.w3.org/2004/02/skos/core#>")
            .AppendLine("PREFIX schema:  <https://schema.org/>")
            .AppendLine("PREFIX dcterms: <http://purl.org/dc/terms/>")
            .AppendLine("PREFIX prov:    <http://www.w3.org/ns/prov#>")
            .AppendLine("PREFIX rdfs:    <http://www.w3.org/2000/01/rdf-schema#>")
            .AppendLine("PREFIX xsd:     <http://www.w3.org/2001/XMLSchema#>")
            .AppendLine($"PREFIX vox:     <{root}vocab#>")
            .AppendLine($"PREFIX id:      <{root}id/>")
            .ToString();

        if (!Directory.Exists(queriesDirectory))
            throw new DirectoryNotFoundException(
                $"SPARQL query directory '{queriesDirectory}' not found. " +
                "Set Recommendation:QueriesPath or mount semantic/queries into the container.");

        _queries = Directory
            .EnumerateFiles(queriesDirectory, "*.rq", SearchOption.TopDirectoryOnly)
            .ToDictionary(
                path => Path.GetFileNameWithoutExtension(path),
                path => StripPrefixes(File.ReadAllText(path)),
                StringComparer.OrdinalIgnoreCase);

        if (_queries.Count == 0)
            throw new InvalidOperationException($"No .rq files found in '{queriesDirectory}'.");
    }

    public IReadOnlyCollection<string> Names => _queries.Keys;

    public string Get(string name) =>
        _queries.TryGetValue(name, out var body)
            ? _prefixes + body
            : throw new KeyNotFoundException(
                $"No SPARQL query named '{name}'. Available: {string.Join(", ", _queries.Keys.Order())}.");

    /// <summary>
    /// Drops comment lines and the file's PREFIX declarations, leaving the body.
    ///
    /// Matching PREFIX only at the start of a line is deliberate: the word appears in
    /// the explanatory comments of several queries, and a looser match would cut a
    /// query in half somewhere in the middle.
    /// </summary>
    private static string StripPrefixes(string text)
    {
        var body = text
            .Split('\n')
            .Where(line => !line.TrimStart().StartsWith('#'))
            .Where(line => !line.TrimStart().StartsWith("PREFIX ", StringComparison.Ordinal));

        return string.Join('\n', body).Trim();
    }
}

/// <summary>
/// Parameter bag for a stored query.
///
/// Values are bound through dotNetRDF's <see cref="VDS.RDF.Query.SparqlParameterizedString"/>,
/// which escapes and type-checks them, so a caller-supplied IRI is never concatenated
/// into query text. This service takes far less user input than the Core API -- a
/// language tag and a limit -- but the one IRI it does bind is the owner, and getting
/// that wrong would read somebody else's history.
/// </summary>
public sealed class SparqlParameters
{
    private readonly Dictionary<string, VDS.RDF.INode> _variables = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyCollection<Uri>> _lists = new(StringComparer.Ordinal);

    public static SparqlParameters Empty => new();

    public SparqlParameters WithUri(string name, Uri value)
    {
        _variables[name] = new VDS.RDF.NodeFactory().CreateUriNode(value);
        return this;
    }

    public SparqlParameters WithText(string name, string value)
    {
        _variables[name] = new VDS.RDF.NodeFactory().CreateLiteralNode(value);
        return this;
    }

    /// <summary>
    /// Fills the query's <c>VALUES ?name { UNDEF }</c> block. An empty list leaves an
    /// empty block, which matches nothing.
    /// </summary>
    public SparqlParameters WithUris(string name, IReadOnlyCollection<Uri> values)
    {
        _lists[name] = values;
        return this;
    }

    /// <summary>
    /// Binds the query's <c>?variables</c>.
    ///
    /// SetVariable, not SetUri. They look interchangeable and are not: SetUri replaces
    /// an <c>@token</c> placeholder, so calling it for a name that appears as
    /// <c>?owner</c> substitutes nothing and leaves the variable free. A free variable
    /// in q11 does not fail -- it matches every row in the catalogue, which turns an
    /// ownership lookup into a list of everyone's collections. That is exactly what it
    /// did here before this was fixed, and RecommendationScopeTests now pins it.
    /// </summary>
    internal string Apply(string query)
    {
        var formatter = new VDS.RDF.Writing.Formatting.SparqlFormatter();
        foreach (var (name, values) in _lists)
        {
            var block = $"VALUES ?{name} {{ UNDEF }}";
            if (!query.Contains(block, StringComparison.Ordinal))
                throw new ArgumentException($"The query has no list parameter '{name}'.");

            var terms = values.Select(value => $"<{formatter.FormatUri(value)}>");
            query = query.Replace(block, $"VALUES ?{name} {{ {string.Join(' ', terms)} }}");
        }

        if (_variables.Count == 0) return query;

        var parameterized = new VDS.RDF.Query.SparqlParameterizedString(query);
        foreach (var (name, node) in _variables) parameterized.SetVariable(name, node);
        return parameterized.ToString();
    }
}
