namespace Vox.CoreApi.Tests;

/// <summary>
/// Locates repository assets from the test binary's directory. The tests read the
/// real shapes, queries and fixtures rather than copies, so a change to a shape that
/// breaks a guarantee fails the build instead of passing against a stale duplicate.
/// </summary>
public static class TestPaths
{
    public static string RepositoryRoot { get; } = FindRepositoryRoot();

    public static string Semantic(params string[] parts) =>
        Path.Combine([RepositoryRoot, "semantic", .. parts]);

    public static string Fixture(params string[] parts) =>
        Path.Combine([RepositoryRoot, "tests", "fixtures", .. parts]);

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "semantic", "queries"))
                && File.Exists(Path.Combine(directory.FullName, "VoX_Implementation_Plan.md")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException(
            $"Could not locate the repository root above '{AppContext.BaseDirectory}'.");
    }
}
