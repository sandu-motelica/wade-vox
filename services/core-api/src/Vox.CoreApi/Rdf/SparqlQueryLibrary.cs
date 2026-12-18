using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Rdf;

/// <summary>
/// Loads the versioned SPARQL queries from semantic/queries and serves them by name.
///
/// The queries live as files, not as C# string constants, so that they can be run
/// unchanged in Yasgui or the Fuseki UI while reviewing them, and so that the
/// technical report can cite the same artefact the application executes.
///
/// Each file's own PREFIX block is stripped and replaced with the prefix block derived
/// from the configured base URI. That is what lets the query files be written against
/// the documentation namespace while a deployment under a real domain still works.
/// </summary>
public sealed class SparqlQueryLibrary
{
    private readonly Dictionary<string, string> _queries;
    private readonly VoxVocabulary _vocabulary;

    /// <summary>
    /// Loads every .rq file in the given directories, keyed by file name.
    ///
    /// More than one directory because P5 added semantic/rules/ beside
    /// semantic/queries/. They are kept apart on disk -- a rule is a CONSTRUCT the
    /// write path runs to derive data, a query is what a read endpoint executes, and
    /// mixing them would mean the query gate counts rules as endpoints -- but both
    /// are SPARQL text that this one class already knows how to normalize and
    /// prefix, and giving rules a second loader would duplicate it.
    /// </summary>
    public SparqlQueryLibrary(VoxVocabulary vocabulary, params string[] directories)
    {
        _vocabulary = vocabulary;
        _queries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var directory in directories)
        {
            if (!Directory.Exists(directory))
                throw new DirectoryNotFoundException(
                    $"SPARQL directory '{directory}' not found. " +
                    "Set Vox:SemanticPath, or mount semantic/ into the container.");

            foreach (var path in Directory.EnumerateFiles(directory, "*.rq", SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileNameWithoutExtension(path);

                // Two files with the same name in different directories would make
                // which one runs depend on directory order. That is the kind of thing
                // that works until somebody adds a file.
                if (_queries.ContainsKey(name))
                    throw new InvalidOperationException(
                        $"Two SPARQL files are both named '{name}'. Names must be unique across " +
                        "semantic/queries and semantic/rules, because callers refer to them by name.");

                _queries[name] = Normalize(File.ReadAllText(path));
            }
        }

        if (_queries.Count == 0)
            throw new InvalidOperationException(
                $"No .rq files found in: {string.Join(", ", directories)}.");
    }

    public IReadOnlyCollection<string> Names => _queries.Keys;

    /// <summary>
    /// Returns the query body for a name such as "q01-collection-terms", with the
    /// deployment's prefix block prepended.
    /// </summary>
    public string Get(string name)
    {
        if (!_queries.TryGetValue(name, out var body))
            throw new KeyNotFoundException(
                $"Unknown SPARQL query '{name}'. Known queries: {string.Join(", ", _queries.Keys.Order())}.");

        return _vocabulary.SparqlPrefixes + body;
    }

    /// <summary>
    /// Strips comment lines and the file's own PREFIX declarations. The prefixes are
    /// re-added from configuration by <see cref="Get"/>; leaving both in place would
    /// bind the same prefix twice, which Fuseki rejects.
    ///
    /// <para>Because the file's own declarations are discarded, a prefix a query uses
    /// but <see cref="VoxVocabulary.SparqlPrefixes"/> does not declare fails at the
    /// store with "Unresolved prefixed name" even though the file declares it. q20 did
    /// exactly that with <c>rdf:</c>, which is why that prefix is now in the block.</para>
    /// </summary>
    private static string Normalize(string text)
    {
        var lines = text.Split('\n');
        var kept = new List<string>(lines.Length);

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            var trimmed = line.TrimStart();

            if (trimmed.StartsWith('#')) continue;
            if (trimmed.StartsWith("PREFIX ", StringComparison.OrdinalIgnoreCase)) continue;

            kept.Add(line);
        }

        return string.Join('\n', kept).Trim();
    }
}
