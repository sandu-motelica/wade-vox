using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Vox.CoreApi.External;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Linking;

/// <summary>
/// An entity of another knowledge model: the identifier that model uses, and its source.
///
/// People copy the address of a page, while links are compared by identifier, so the page
/// of a Wikidata, DBpedia or Schema.org entity is turned into the entity's own identifier.
/// </summary>
public sealed partial record ExternalEntity(Uri Uri, string Source)
{
    private const string SchemaOrg = "SchemaOrg";

    /// <summary>Any vocabulary that is not one of the named sources.</summary>
    private const string Other = "LocalTaxonomy";

    /// <summary>The local names of the vox:KnowledgeSource terms, in the order they are shown.</summary>
    public static readonly ImmutableArray<string> Sources =
        [WikidataAdapter.Name, DBpediaAdapter.Name, SchemaOrg, Other];

    /// <summary>
    /// A named source has one entity for each meaning, and skos:exactMatch is transitive, so
    /// two of its entities on one term would be declared the same as each other.
    /// </summary>
    public bool IsOnlyOneInSource => Source != Other;

    public static ExternalEntity Parse(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException($"'{value}' is not an absolute http(s) IRI.");

        if (IsAt(uri, "wikidata.org"))
        {
            var item = WikidataItem().Match(uri.AbsolutePath);
            return new(item.Success
                ? new Uri($"http://www.wikidata.org/entity/{item.Groups[1].Value.ToUpperInvariant()}")
                : uri, WikidataAdapter.Name);
        }

        if (IsAt(uri, "dbpedia.org"))
        {
            var resource = DBpediaResource().Match(uri.AbsolutePath);
            return new(resource.Success
                ? new Uri($"http://{uri.Host.Replace("www.", "")}/resource/{resource.Groups[1].Value}")
                : uri, DBpediaAdapter.Name);
        }

        return IsAt(uri, "schema.org")
            ? new(new Uri(Ns.Schema + uri.AbsolutePath[1..]), SchemaOrg)
            : new(uri, Other);
    }

    private static bool IsAt(Uri uri, string domain) =>
        uri.Host == domain || uri.Host.EndsWith($".{domain}", StringComparison.Ordinal);

    [GeneratedRegex("^/(?:entity|wiki)/(Q[0-9]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex WikidataItem();

    [GeneratedRegex("^/(?:page|resource)/(.+)$")]
    private static partial Regex DBpediaResource();
}
