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
        html.Append($"<title>{Text(resource.Label)} — VoX</title>\n");

        // A description for the benefit of anything that reads meta tags rather than
        // RDFa. It duplicates the definition rather than replacing it.
        if (!string.IsNullOrWhiteSpace(resource.Definition))
            html.Append($"<meta name=\"description\" content=\"{Attribute(Truncate(resource.Definition, 300))}\">\n");

        // The alternate representations, declared so a client can find the RDF without
        // having to know that content negotiation is offered.
        html.Append($"<link rel=\"alternate\" type=\"text/turtle\" href=\"{Attribute(resource.Uri)}?format=turtle\">\n");
        html.Append($"<link rel=\"alternate\" type=\"application/ld+json\" href=\"{Attribute(resource.Uri)}?format=jsonld\">\n");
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

        if (!string.IsNullOrWhiteSpace(resource.Definition))
            html.Append($"  <p property=\"schema:description skos:definition\" " +
                        $"xml:lang=\"{Attribute(resource.Language)}\" lang=\"{Attribute(resource.Language)}\">" +
                        $"{Text(resource.Definition)}</p>\n");

        if (resource.SchemeUri is not null)
        {
            html.Append("  <p>In <span property=\"schema:inDefinedTermSet skos:inScheme\" " +
                        $"resource=\"{Attribute(resource.SchemeUri)}\" typeof=\"schema:DefinedTermSet skos:ConceptScheme\">" +
                        $"<a href=\"{Attribute(resource.SchemeUri)}\" property=\"schema:name\">" +
                        $"{Text(resource.SchemeLabel ?? resource.SchemeUri)}</a></span></p>\n");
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
            AppendLinkList(html, "Broader", "skos:broader", resource.Broader);
            AppendLinkList(html, "Narrower", "skos:narrower", resource.Narrower);
            AppendLinkList(html, "Related", "skos:related", resource.Related);
            html.Append("  </section>\n");
        }

        if (resource.Modified is not null)
        {
            html.Append($"  <p class=\"note\">Last modified " +
                        $"<time property=\"schema:dateModified dcterms:modified\" " +
                        $"datetime=\"{Attribute(resource.Modified)}\">{Text(resource.Modified)}</time></p>\n");
        }

        html.Append("</article>\n");

        html.Append("<footer>\n");
        html.Append("  <p>Published from a VoX collection. " +
                    $"Also available as <a href=\"{Attribute(resource.Uri)}?format=turtle\">Turtle</a>, " +
                    $"<a href=\"{Attribute(resource.Uri)}?format=jsonld\">JSON-LD</a> and " +
                    $"<a href=\"{Attribute(resource.Uri)}?format=rdfxml\">RDF/XML</a>.</p>\n");
        html.Append("</footer>\n");
        html.Append("</main>\n</body>\n</html>\n");

        return html.ToString();
    }

    private static void AppendLinkList(StringBuilder html, string heading, string property,
        IReadOnlyList<PublicLink> links)
    {
        if (links.Count == 0) return;

        html.Append($"    <h3>{Text(heading)}</h3>\n    <ul>\n");
        foreach (var link in links)
        {
            html.Append($"      <li><a property=\"{Attribute(property)}\" href=\"{Attribute(link.Uri)}\">" +
                        $"{Text(link.Label)}</a>");

            // An inferred link is marked in the page, not only in the data. Someone
            // reading a published vocabulary should be able to see which relations a
            // curator stated and which the system derived.
            if (link.IsInferred) html.Append(" <span class=\"tag\">inferred</span>");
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
    string? Definition,
    string? SchemeUri,
    string? SchemeLabel,
    string? Modified,
    IReadOnlyDictionary<string, string> OtherLabels,
    IReadOnlyList<string> ExactMatches,
    IReadOnlyList<PublicLink> Broader,
    IReadOnlyList<PublicLink> Narrower,
    IReadOnlyList<PublicLink> Related);

/// <summary>A link to another concept, and whether it was asserted or derived.</summary>
public sealed record PublicLink(string Uri, string Label, bool IsInferred);
