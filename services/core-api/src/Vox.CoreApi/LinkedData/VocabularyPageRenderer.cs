using System.Text;
using VDS.RDF;
using Vox.CoreApi.Semantic;
using static Vox.CoreApi.LinkedData.ResourcePageRenderer;

namespace Vox.CoreApi.LinkedData;

/// <summary>
/// Renders the VoX vocabulary as one HTML page with RDFa, built from the same graph as the
/// RDF representations. Each term is a section whose anchor is the fragment of its IRI, so
/// opening <c>{base}vocab#TermOccurrence</c> in a browser lands on that term.
/// </summary>
public static class VocabularyPageRenderer
{
    private const string Owl = "http://www.w3.org/2002/07/owl#";

    public static string Render(IGraph graph, VoxVocabulary vocabulary)
    {
        foreach (var (prefix, uri) in new[] { ("rdf", Ns.Rdf), ("rdfs", Ns.Rdfs), ("owl", Owl) })
            graph.NamespaceMap.AddNamespace(prefix, new Uri(uri));

        var document = graph.CreateUriNode(vocabulary.VocabularyDocument);
        var terms = graph.Triples.SubjectNodes.OfType<IUriNode>()
            .Where(term => term.Uri.AbsoluteUri.StartsWith(vocabulary.VocabNamespace, StringComparison.Ordinal))
            .OrderBy(term => term.Uri.Fragment, StringComparer.Ordinal)
            .ToLookup(term => Types(graph, term) switch
            {
                var types when types.Contains("owl:Class") => "Classes",
                var types when types.Contains("Property") => "Properties",
                _ => "Values",
            });

        var prefixes = graph.NamespaceMap.Prefixes.Select(p => $"{p}: {graph.NamespaceMap.GetNamespaceUri(p)}");
        var html = new StringBuilder();
        html.Append("<!DOCTYPE html>\n");
        html.Append($"<html lang=\"en\" prefix=\"{Attribute(string.Join(' ', prefixes))}\">\n<head>\n");
        html.Append("<meta charset=\"utf-8\">\n");
        html.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        html.Append("<title>VoX vocabulary</title>\n");
        AppendAlternates(html);
        html.Append($"<link rel=\"canonical\" href=\"{Attribute(document.Uri.AbsoluteUri)}\">\n");
        html.Append(Style);
        html.Append("</head>\n<body>\n<main>\n");

        html.Append($"<article resource=\"{Attribute(document.Uri.AbsoluteUri)}\" " +
                    $"typeof=\"schema:DefinedTermSet {Types(graph, document)}\">\n<h1>VoX vocabulary</h1>\n");
        AppendProperties(html, graph, document, vocabulary);

        foreach (var kind in new[] { "Classes", "Properties", "Values" })
        {
            html.Append($"<h2>{kind}</h2>\n");
            foreach (var term in terms[kind])
            {
                html.Append($"<section id=\"{Attribute(term.Uri.Fragment[1..])}\" property=\"schema:hasDefinedTerm\" " +
                            $"resource=\"{Attribute(term.Uri.AbsoluteUri)}\" " +
                            $"typeof=\"schema:DefinedTerm {Types(graph, term)}\">\n");
                html.Append($"<h3>{Text(Short(graph, term))} <span class=\"tag\">{Types(graph, term)}</span></h3>\n");
                AppendProperties(html, graph, term, vocabulary);
                html.Append("</section>\n");
            }
        }

        html.Append("</article>\n");
        AppendFooter(html);
        html.Append("</main>\n</body>\n</html>\n");
        return html.ToString();
    }

    /// <summary>Everything stated about one resource except its types, which are in typeof.</summary>
    private static void AppendProperties(
        StringBuilder html, IGraph graph, IUriNode subject, VoxVocabulary vocabulary)
    {
        html.Append("<dl>\n");
        foreach (var group in graph.GetTriplesWithSubject(subject)
                     .GroupBy(triple => Short(graph, triple.Predicate))
                     .Where(group => group.Key != "rdf:type")
                     .OrderBy(group => group.Key switch { "rdfs:label" => 0, "rdfs:comment" => 1, _ => 2 })
                     .ThenBy(group => group.Key, StringComparer.Ordinal))
        {
            // What a consumer of Schema.org reads is stated in its terms too.
            var property = group.Key switch
            {
                "rdfs:label" or "dcterms:title" => $"{group.Key} schema:name",
                "rdfs:comment" or "dcterms:description" => $"{group.Key} schema:description",
                _ => group.Key,
            };

            html.Append($"<dt>{Text(group.Key)}</dt>\n");
            foreach (var value in group.Select(triple => triple.Object))
            {
                html.Append("<dd>").Append(value switch
                {
                    ILiteralNode { Language.Length: > 0 } text =>
                        $"<span property=\"{property}\" lang=\"{Attribute(text.Language)}\" " +
                        $"xml:lang=\"{Attribute(text.Language)}\">{Text(text.Value)}</span>",
                    ILiteralNode text when text.DataType?.AbsoluteUri is { } type && type != Ns.Xsd + "string" =>
                        $"<span property=\"{property}\" datatype=\"{Attribute(type)}\">{Text(text.Value)}</span>",
                    IUriNode link =>
                        $"<a property=\"{property}\" resource=\"{Attribute(link.Uri.AbsoluteUri)}\" " +
                        $"href=\"{Attribute(Address(link.Uri.AbsoluteUri, vocabulary))}\">{Text(Short(graph, link))}</a>",
                    // Without the empty lang it would inherit the language of the page.
                    _ => $"<span property=\"{property}\" lang=\"\" xml:lang=\"\">" +
                         $"{Text((value as ILiteralNode)?.Value)}</span>",
                }).Append("</dd>\n");
            }
        }
        html.Append("</dl>\n");
    }

    /// <summary>Another term is on this same page, whatever address the page was opened at.</summary>
    private static string Address(string uri, VoxVocabulary vocabulary) =>
        uri.StartsWith(vocabulary.VocabularyDocument.AbsoluteUri, StringComparison.Ordinal)
            ? "#" + uri[vocabulary.VocabularyDocument.AbsoluteUri.Length..].TrimStart('#')
            : uri;

    private static string Types(IGraph graph, INode subject) =>
        string.Join(' ', graph.GetTriplesWithSubjectPredicate(subject, graph.CreateUriNode(new Uri(Ns.Rdf + "type")))
            .Select(triple => Short(graph, triple.Object)));

    /// <summary>The prefixed name of a resource, or its whole IRI when no prefix fits.</summary>
    private static string Short(IGraph graph, INode node) =>
        node is IUriNode { Uri.AbsoluteUri: var uri } && graph.NamespaceMap.ReduceToQName(uri, out var name)
            ? name
            : node.ToString();
}
