using System.Net;
using System.Text;
using VDS.RDF;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.LinkedData;

/// <summary>
/// Renders a published resource as HTML carrying RDFa 1.1 and Schema.org.
///
/// <para><b>Why hand-written rather than templated.</b> The requirement is valid HTML
/// whose RDFa extracts to the same triples the RDF representations serve. A templating
/// engine would add a dependency and a second place for the markup to be wrong; the
/// page is a few hundred bytes of structure, and every attribute here is load-bearing.</para>
///
/// <para><b>Every value is escaped.</b> The labels and definitions on these pages come
/// from captured web content by way of the extraction pipeline, which the project
/// treats as untrusted throughout. This is the one place that content is written back
/// out as markup, so it is the one place where failing to escape would turn
/// "parse inert, never execute" into a stored cross-site scripting hole on a public
/// page. <see cref="WebUtility.HtmlEncode"/> is applied to text and to attribute
/// values alike, and no value is ever interpolated into a script or style context,
/// because there are none on the page.</para>
///
/// <para><b>The RDFa and the Turtle are generated from the same record.</b> They are
/// different serializations of one <see cref="PublicResource"/>, so a field that is
/// not published cannot appear in one and be missing from the other.</para>
/// </summary>
public static class ResourcePageRenderer
{
    /// <summary>
    /// A concept page. The subject is the concept's own IRI, declared once with
    /// <c>resource=</c> on the article element so every nested property attaches to it.
    /// </summary>
    public static string Concept(PublicResource resource, VoxVocabulary vocabulary)
    {
        var html = new StringBuilder();
        var lang = Attribute(resource.Language);

        html.Append("<!DOCTYPE html>\n");
        // schema: is declared explicitly even though RDFa 1.1's initial context
        // already defines it. The built-in binding is http://schema.org/, while
        // vocab= below is https://schema.org/, so without this line the same page
        // emits schema:name as http and its bare-term properties as https -- two
        // different predicates for one statement. Declaring it pins both to https,
        // which is what schema.org itself now publishes.
        html.Append($"<html lang=\"{lang}\" prefix=\"schema: {Ns.Schema} skos: {Ns.Skos} " +
                    $"dcterms: {Ns.Dcterms} vox: {vocabulary.VocabNamespace}\">\n");
        html.Append("<head>\n");
        html.Append("<meta charset=\"utf-8\">\n");
        html.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        html.Append($"<title>{Text(resource.Label)} - VoX</title>\n");

        // A description for the benefit of anything that reads meta tags rather than
        // RDFa. It duplicates the definition rather than replacing it.
        if (resource.Definition is not null)
            html.Append($"<meta name=\"description\" content=\"{Attribute(Truncate(resource.Definition.Value, 300))}\">\n");

        AppendAlternates(html);
        html.Append($"<link rel=\"canonical\" href=\"{Attribute(resource.Uri)}\">\n");
        html.Append(Style);
        html.Append("</head>\n<body>\n");

        html.Append("<main>\n");

        // typeof carries both vocabularies at once: skos:Concept is what the data
        // actually is, schema:DefinedTerm is what a consumer of Schema.org will
        // recognise. They describe the same subject rather than two copies of it.
        html.Append($"<article vocab=\"{Ns.Schema}\" resource=\"{Attribute(resource.Uri)}\" " +
                    "typeof=\"schema:DefinedTerm skos:Concept\">\n");

        html.Append($"  <h1 property=\"schema:name skos:prefLabel\" xml:lang=\"{Attribute(resource.LabelLanguage)}\" " +
                    $"lang=\"{Attribute(resource.LabelLanguage)}\">{Text(resource.Label)}</h1>\n");

        if (resource.LabelLanguage != resource.Language)
        {
            // Stated, not silently substituted. A reader asking for Romanian and
            // getting English should be told that is what happened.
            html.Append($"  <p class=\"note\">No label in <code>{Text(resource.Language)}</code>; " +
                        $"showing <code>{Text(resource.LabelLanguage)}</code>.</p>\n");
        }

        if (resource.Definition is not null)
            html.Append($"  <p property=\"schema:description skos:definition\" {Lang(resource.Definition)}>" +
                        $"{Text(resource.Definition.Value)}</p>\n");

        if (resource.SchemeUri is not null)
        {
            html.Append("  <p>In <span property=\"schema:inDefinedTermSet skos:inScheme\" " +
                        $"resource=\"{Attribute(resource.SchemeUri)}\" typeof=\"schema:DefinedTermSet skos:ConceptScheme\">" +
                        $"<a {Target(resource.SchemeUri, vocabulary)}>" +
                        (resource.SchemeLabel is null
                            ? Text(resource.SchemeUri)
                            : $"<span property=\"schema:name dcterms:title\" {Lang(resource.SchemeLabel)}>" +
                              $"{Text(resource.SchemeLabel.Value)}</span>") +
                        "</a></span></p>\n");
        }

        // Alternative labels in the other languages: the multilingual model is the
        // point of the project, and a page showing one language hides it.
        if (resource.OtherLabels.Count > 0)
        {
            html.Append("  <section>\n    <h2>In other languages</h2>\n    <ul>\n");
            foreach (var (language, label) in resource.OtherLabels.OrderBy(l => l.Key, StringComparer.Ordinal))
            {
                html.Append($"      <li><span property=\"skos:prefLabel\" xml:lang=\"{Attribute(language)}\" " +
                            $"lang=\"{Attribute(language)}\">{Text(label)}</span> " +
                            $"<span class=\"tag\">{Text(language)}</span></li>\n");
            }
            html.Append("    </ul>\n  </section>\n");
        }

        // Confirmed mappings only. A candidate mapping is a proposal nobody has
        // accepted, and publishing one as skos:exactMatch would assert, on the open
        // web and under the project's name, an identity claim no person has made.
        if (resource.ExactMatches.Count > 0)
        {
            html.Append("  <section>\n    <h2>Same thing elsewhere</h2>\n    <ul>\n");
            foreach (var target in resource.ExactMatches)
            {
                html.Append($"      <li><a property=\"schema:sameAs skos:exactMatch\" " +
                            $"href=\"{Attribute(target)}\">{Text(target)}</a></li>\n");
            }
            html.Append("    </ul>\n  </section>\n");
        }

        if (resource.Broader.Count > 0 || resource.Narrower.Count > 0 || resource.Related.Count > 0)
        {
            html.Append("  <section>\n    <h2>Related concepts</h2>\n");
            AppendLinkList(html, "Broader", "skos:broader", resource.Broader, vocabulary);
            AppendLinkList(html, "Narrower", "skos:narrower", resource.Narrower, vocabulary);
            AppendLinkList(html, "Related", "skos:related", resource.Related, vocabulary);
            html.Append("  </section>\n");
        }

        if (resource.Modified is not null)
        {
            html.Append($"  <p class=\"note\">Last modified " +
                        $"<time property=\"schema:dateModified dcterms:modified\" " +
                        $"datetime=\"{Attribute(resource.Modified)}\">{Text(resource.Modified)}</time></p>\n");
        }

        html.Append("</article>\n");

        AppendFooter(html);
        html.Append("</main>\n</body>\n</html>\n");

        return html.ToString();
    }

    /// <summary>
    /// A collection page: the thing a published collection's own IRI resolves to.
    ///
    /// Built from the same pieces as <see cref="Concept"/> and typed under both
    /// vocabularies for the same reason — skos:ConceptScheme is what the data is,
    /// schema:DefinedTermSet is what a Schema.org consumer recognises.
    /// </summary>
    public static string Collection(PublicCollection collection, VoxVocabulary vocabulary)
    {
        var html = new StringBuilder();
        var lang = Attribute(collection.Language);

        html.Append("<!DOCTYPE html>\n");
        html.Append($"<html lang=\"{lang}\" prefix=\"schema: {Ns.Schema} skos: {Ns.Skos} " +
                    $"dcterms: {Ns.Dcterms} vox: {vocabulary.VocabNamespace}\">\n");
        html.Append("<head>\n");
        html.Append("<meta charset=\"utf-8\">\n");
        html.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        html.Append($"<title>{Text(collection.Title)} - VoX</title>\n");

        if (collection.Description is not null)
            html.Append("<meta name=\"description\" content=\"" +
                        $"{Attribute(Truncate(collection.Description.Value, 300))}\">\n");

        AppendAlternates(html);
        html.Append($"<link rel=\"canonical\" href=\"{Attribute(collection.Uri)}\">\n");
        html.Append(Style);
        html.Append("</head>\n<body>\n");

        html.Append("<main>\n");
        html.Append($"<article vocab=\"{Ns.Schema}\" resource=\"{Attribute(collection.Uri)}\" " +
                    "typeof=\"schema:DefinedTermSet skos:ConceptScheme\">\n");

        html.Append($"  <h1 property=\"schema:name dcterms:title\" " +
                    $"xml:lang=\"{Attribute(collection.TitleLanguage)}\" " +
                    $"lang=\"{Attribute(collection.TitleLanguage)}\">{Text(collection.Title)}</h1>\n");

        if (collection.TitleLanguage != collection.Language)
            html.Append($"  <p class=\"note\">No title in <code>{Text(collection.Language)}</code>; " +
                        $"showing <code>{Text(collection.TitleLanguage)}</code>.</p>\n");

        if (collection.Description is not null)
            html.Append($"  <p property=\"schema:description dcterms:description\" {Lang(collection.Description)}>" +
                        $"{Text(collection.Description.Value)}</p>\n");

        foreach (var (language, title) in collection.OtherTitles.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            html.Append($"  <p class=\"note\"><span property=\"dcterms:title\" " +
                        $"xml:lang=\"{Attribute(language)}\" lang=\"{Attribute(language)}\">" +
                        $"{Text(title)}</span> <code>{Text(language)}</code></p>\n");
        }

        if (collection.Members.Count > 0)
        {
            html.Append($"    <h2>Concepts ({collection.Members.Count})</h2>\n    <ul>\n");
            foreach (var member in collection.Members)
            {
                // skos:hasTopConcept is what q24 emits; see that query for why a
                // scheme-to-member link is expressed with it.
                html.Append("      <li><a property=\"schema:hasDefinedTerm skos:hasTopConcept\" " +
                            $"{Target(member.Uri, vocabulary)}>{Text(member.Label)}</a></li>\n");
            }
            html.Append("    </ul>\n");
        }
        else
        {
            html.Append("    <p class=\"note\">This collection has no concepts yet.</p>\n");
        }

        if (collection.Created is not null)
            html.Append("  <p class=\"note\">Created " +
                        $"<time property=\"schema:dateCreated dcterms:created\" " +
                        $"datetime=\"{Attribute(collection.Created)}\">{Text(collection.Created)}</time></p>\n");

        if (collection.License is not null)
            html.Append("  <p class=\"note\">Licence: <a property=\"schema:license dcterms:license\" " +
                        $"href=\"{Attribute(collection.License)}\">{Text(collection.License)}</a></p>\n");

        html.Append("</article>\n");

        AppendFooter(html);
        html.Append("</main>\n</body>\n</html>\n");

        return html.ToString();
    }

    /// <summary>The RDF representations of a page, all at the page's own address.</summary>
    private static readonly (string Name, string Format, string MediaType)[] Alternates =
    [
        ("Turtle", "turtle", "text/turtle"),
        ("JSON-LD", "jsonld", "application/ld+json"),
        ("RDF/XML", "rdfxml", "application/rdf+xml"),
        ("N-Triples", "ntriples", "application/n-triples"),
    ];

    /// <summary>
    /// Declares the RDF representations, so a client can find them without having to know
    /// that content negotiation is offered.
    /// </summary>
    private static void AppendAlternates(StringBuilder html)
    {
        foreach (var (_, format, mediaType) in Alternates)
            html.Append($"<link rel=\"alternate\" type=\"{mediaType}\" href=\"?format={format}\">\n");
    }

    private static void AppendFooter(StringBuilder html)
    {
        var links = Alternates.Select(a => $"<a href=\"?format={a.Format}\">{a.Name}</a>");
        html.Append($"<footer>\n  <p>Published from VoX. Also available as: {string.Join(", ", links)}.</p>\n</footer>\n");
    }

    /// <summary>
    /// The attributes of a link to a resource: its identifier for RDFa, where
    /// <c>resource</c> takes precedence over <c>href</c>, and the address to follow.
    ///
    /// VoX's own resources are followed on the server that rendered the page, so the links
    /// also work when <c>VOX_BASE_URI</c> is not its address, as in a local run.
    /// </summary>
    private static string Target(string uri, VoxVocabulary vocabulary)
    {
        var address = uri.StartsWith(vocabulary.IdNamespace, StringComparison.Ordinal)
            ? "/id/" + uri[vocabulary.IdNamespace.Length..]
            : uri;
        return $"resource=\"{Attribute(uri)}\" href=\"{Attribute(address)}\"";
    }

    private static string Lang(PublicText text) =>
        $"xml:lang=\"{Attribute(text.Language)}\" lang=\"{Attribute(text.Language)}\"";

    private static void AppendLinkList(StringBuilder html, string heading, string property,
        IReadOnlyList<PublicLink> links, VoxVocabulary vocabulary)
    {
        if (links.Count == 0) return;

        html.Append($"    <h3>{Text(heading)}</h3>\n    <ul>\n");
        foreach (var link in links)
        {
            html.Append($"      <li><a property=\"{Attribute(property)}\" {Target(link.Uri, vocabulary)}>" +
                        $"{Text(link.Label)}</a>");

            // An inferred link is marked in the page, not only in the data. Someone
            // reading a published vocabulary should be able to see which relations a
            // curator stated and which the system derived, and which rule did it.
            //
            // The mark carries no property attribute on purpose. vox:inferredBy
            // has rdf:Statement as its domain, so attaching it here would say that the
            // *concept* was inferred by the rule, which is false. The machine-readable
            // form of this marking is the reification in the Turtle and JSON-LD
            // representations; the HTML states it for a human reader.
            if (link.IsInferred)
            {
                html.Append(link.InferredBy is null
                    ? " <span class=\"tag\">inferred</span>"
                    : $" <span class=\"tag\" title=\"Derived by rule " +
                      $"{Attribute(RuleName(link.InferredBy))}\">inferred</span>");
            }
            html.Append("</li>\n");
        }
        html.Append("    </ul>\n");
    }

    /// <summary>
    /// A minimal stylesheet, inline because a public resource page should render as
    /// one request with no further fetches, and because an external stylesheet would
    /// be one more URL to keep stable for as long as the identifiers are.
    /// </summary>
    private const string Style = """
        <style>
        :root { color-scheme: light dark; }
        body { font-family: system-ui, -apple-system, "Segoe UI", sans-serif;
               line-height: 1.5; margin: 0 auto; max-width: 42rem; padding: 2rem 1rem; }
        h1 { font-size: 1.75rem; margin-bottom: .25rem; }
        h2 { font-size: 1.1rem; margin-top: 1.5rem; }
        h3 { font-size: .95rem; margin-bottom: .25rem; }
        ul { margin: .25rem 0 .75rem; padding-left: 1.25rem; }
        a { color: #1a4f8b; }
        .note { color: #595f6b; font-size: .9rem; }
        .tag { font-size: .75rem; border: 1px solid currentColor; border-radius: 3px;
               padding: 0 .3rem; color: #595f6b; }
        footer { border-top: 1px solid #d8dce3; margin-top: 2rem; padding-top: .75rem;
                 color: #595f6b; font-size: .9rem; }
        @media (prefers-color-scheme: dark) {
          a { color: #8ab4f8; } .note, .tag, footer { color: #9aa0ab; }
          footer { border-color: #3a3f4b; }
        }
        </style>

        """;

    /// <summary>HTML-escapes text content.</summary>
    /// <summary>The last path or fragment segment of a rule IRI, for a tooltip.</summary>
    private static string RuleName(string ruleUri)
    {
        var cut = ruleUri.LastIndexOfAny(['#', '/']);
        return cut >= 0 && cut < ruleUri.Length - 1 ? ruleUri[(cut + 1)..] : ruleUri;
    }

    private static string Text(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

    /// <summary>
    /// HTML-escapes an attribute value. Same encoder: it escapes the quote characters
    /// too, which is what makes it safe inside an attribute.
    /// </summary>
    private static string Attribute(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

    private static string Truncate(string value, int length) =>
        value.Length <= length ? value : value[..length].TrimEnd() + "…";
}

/// <summary>
/// Everything published about one concept.
///
/// This record is the publication boundary. A field that is not here cannot reach a
/// public page or a public RDF representation, whatever the query returned — which is
/// why the owner, the interactions and the preferences have no field here at all,
/// rather than being filtered out further down.
/// </summary>
public sealed record PublicResource(
    string Uri,
    string Label,
    string LabelLanguage,
    string Language,
    PublicText? Definition,
    string? SchemeUri,
    PublicText? SchemeLabel,
    string? Modified,
    IReadOnlyDictionary<string, string> OtherLabels,
    IReadOnlyList<string> ExactMatches,
    IReadOnlyList<PublicLink> Broader,
    IReadOnlyList<PublicLink> Narrower,
    IReadOnlyList<PublicLink> Related);

/// <summary>A published text and the language it is written in.</summary>
public sealed record PublicText(string Value, string Language);

/// <summary>
/// One neighbour of a published concept.
/// <paramref name="InferredBy"/> names the rule when a rule derived the relation, and
/// is null when a person asserted it.
/// </summary>
public sealed record PublicLink(
    string Uri, string Label, bool IsInferred, string? InferredBy = null);

/// <summary>
/// Everything published about one collection.
///
/// The publication boundary for a collection, in the same sense as
/// <see cref="PublicResource"/>: there is no field for the owner, so no code path can
/// put one on the page. The internal named graph has no field either.
/// </summary>
public sealed record PublicCollection(
    string Uri,
    string Title,
    string TitleLanguage,
    string Language,
    PublicText? Description,
    string? Created,
    string? License,
    IReadOnlyDictionary<string, string> OtherTitles,
    IReadOnlyList<PublicLink> Members);

/// <summary>What kind of published thing an identifier names.</summary>
public enum PublicResourceKind
{
    /// <summary>Not published, or not an identifier this server minted.</summary>
    None,
    Concept,
    Collection,
}
