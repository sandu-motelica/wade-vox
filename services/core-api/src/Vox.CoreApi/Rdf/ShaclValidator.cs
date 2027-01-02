using VDS.RDF;
using VDS.RDF.Shacl;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Rdf;

/// <summary>
/// Validates a graph against the VoX SHACL shapes before it is written.
///
/// This runs in-process with dotNetRDF's SHACL implementation. The Fuseki instance
/// also exposes a /vox/shacl endpoint; that one is used as an independent cross-check
/// in the integration tests, not in the write path, so that a write never depends on
/// two round trips.
///
/// A graph that does not conform is never persisted. The report is translated into
/// API error details so the user sees which constraint failed and on which node, not
/// a generic 500.
/// </summary>
public sealed class ShaclValidator
{
    private readonly ShapesGraph _shapes;
    private readonly ILogger<ShaclValidator> _logger;

    public ShaclValidator(string shapesFilePath, VoxVocabulary vocabulary, ILogger<ShaclValidator> logger)
    {
        _logger = logger;

        if (!File.Exists(shapesFilePath))
            throw new FileNotFoundException(
                $"SHACL shapes file '{shapesFilePath}' not found. " +
                "Set Vox:ShapesPath or mount semantic/shapes into the container.", shapesFilePath);

        // Shapes that target another namespace than the data would accept everything.
        var shapesGraph = vocabulary.LoadTurtle(shapesFilePath);
        _shapes = new ShapesGraph(shapesGraph);

        _logger.LogInformation(
            "Loaded SHACL shapes from {Path} ({TripleCount} triples)",
            shapesFilePath, shapesGraph.Triples.Count);
    }

    public ShaclValidationResult Validate(IGraph dataGraph)
    {
        var report = _shapes.Validate(dataGraph);

        if (report.Conforms)
            return ShaclValidationResult.Valid;

        var violations = report.Results
            .Select(result => new ShaclViolation(
                FocusNode: result.FocusNode?.ToString(),
                Path: result.ResultPath?.ToString(),
                Value: result.ResultValue?.ToString(),
                // The message is a language-tagged literal; ToString() would append
                // the tag ("...@en") into text shown to the user.
                Message: (result.Message as ILiteralNode)?.Value
                         ?? result.Message?.ToString()
                         ?? result.SourceConstraintComponent?.ToString()
                         ?? "Constraint violated.",
                ConstraintComponent: result.SourceConstraintComponent?.ToString(),
                Severity: result.Severity?.ToString()))
            .ToList();

        _logger.LogWarning(
            "SHACL validation rejected a graph with {ViolationCount} violation(s): {Messages}",
            violations.Count, string.Join(" | ", violations.Select(v => v.Message)));

        return new ShaclValidationResult(false, violations);
    }

    /// <summary>
    /// Validates and throws if the graph does not conform. Used on the write path so
    /// that an invalid graph cannot reach the store by a caller forgetting to check.
    /// </summary>
    public void EnsureValid(IGraph dataGraph)
    {
        var result = Validate(dataGraph);
        if (!result.Conforms)
            throw new ShaclValidationException(result);
    }
}

public sealed record ShaclValidationResult(bool Conforms, IReadOnlyList<ShaclViolation> Violations)
{
    public static ShaclValidationResult Valid { get; } = new(true, Array.Empty<ShaclViolation>());
}

public sealed record ShaclViolation(
    string? FocusNode,
    string? Path,
    string? Value,
    string Message,
    string? ConstraintComponent,
    string? Severity);

public sealed class ShaclValidationException : Exception
{
    public ShaclValidationException(ShaclValidationResult result)
        : base($"RDF payload failed SHACL validation with {result.Violations.Count} violation(s).")
    {
        Result = result;
    }

    public ShaclValidationResult Result { get; }
}
