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

    public SparqlQueryLibrary(string queriesDirectory, VoxVocabulary vocabulary)
    {
        _vocabulary = vocabulary;

        if (!Directory.Exists(queriesDirectory))
            throw new DirectoryNotFoundException(
                $"SPARQL query directory '{queriesDirectory}' not found. " +
                "Set Vox:QueriesPath or mount semantic/queries into the container.");

        _queries = Directory
            .EnumerateFiles(queriesDirectory, "*.rq", SearchOption.TopDirectoryOnly)
            .ToDictionary(
                path => Path.GetFileNameWithoutExtension(path),
                path => Normalize(File.ReadAllText(path)),
                StringComparer.OrdinalIgnoreCase);

        if (_queries.Count == 0)
            throw new InvalidOperationException($"No .rq files found in '{queriesDirectory}'.");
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
