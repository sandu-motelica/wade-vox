using VDS.RDF;
using VDS.RDF.Query;

namespace Vox.CoreApi.Rdf;

/// <summary>
/// Parameter bag for a stored SPARQL query.
///
/// The only supported way to get a user-supplied value into a query. Values are bound
/// through dotNetRDF's <see cref="SparqlParameterizedString"/>, which escapes and
/// type-checks them, so user input is never concatenated into query text. That is the
/// SPARQL-injection control required by the security section of the plan, and it is
/// exercised by the malicious-input tests.
/// </summary>
public sealed class SparqlParameters
{
    private readonly Dictionary<string, INode> _variables = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Uri> _uris = new(StringComparer.Ordinal);

    public static SparqlParameters Empty => new();

    public SparqlParameters WithUri(string name, Uri value)
    {
        _variables[name] = new NodeFactory().CreateUriNode(value);
        return this;
    }

    public SparqlParameters WithUri(string name, string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            throw new ArgumentException($"Parameter '{name}' must be an absolute IRI.", nameof(value));
        return WithUri(name, uri);
    }

    public SparqlParameters WithLiteral(string name, string value)
    {
        _variables[name] = new NodeFactory().CreateLiteralNode(value);
        return this;
    }

    public SparqlParameters WithLanguage(string name, string languageTag)
    {
        // A language tag is matched against a closed list before it reaches the query:
        // LANGMATCHES with an arbitrary string is not an injection risk, but an
        // unsupported tag silently returns nothing, which is worse than an error.
        if (!LanguageTags.IsSupported(languageTag))
            throw new ArgumentException($"Unsupported language tag '{languageTag}'.", nameof(languageTag));
        return WithLiteral(name, languageTag);
    }

    public SparqlParameters WithDecimal(string name, decimal value)
    {
        _variables[name] = new NodeFactory().CreateLiteralNode(
            value.ToString(System.Globalization.CultureInfo.InvariantCulture),
            new Uri(Semantic.Ns.Xsd + "decimal"));
        return this;
    }

    /// <summary>Binds a @placeholder token in the query text to an IRI.</summary>
    public SparqlParameters WithNamespaceUri(string token, Uri value)
    {
        _uris[token] = value;
        return this;
    }

    internal SparqlParameterizedString Apply(string commandText)
    {
        var parameterized = new SparqlParameterizedString(commandText);
        foreach (var (name, node) in _variables)
            parameterized.SetVariable(name, node);
        foreach (var (token, uri) in _uris)
            parameterized.SetUri(token, uri);
        return parameterized;
    }
}

/// <summary>The languages VoX supports. A closed list, checked before query time.</summary>
public static class LanguageTags
{
    public static readonly IReadOnlySet<string> Supported =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "en", "ro" };

    public const string Undetermined = "und";

    public static bool IsSupported(string? tag) =>
        tag is not null && Supported.Contains(tag);
}
