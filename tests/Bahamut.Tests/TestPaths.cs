namespace Bahamut.Tests;

internal static class TestPaths
{
    /// <summary>The repository root: the first parent of the test binaries that holds Bahamut.slnx.</summary>
    public static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Bahamut.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root (Bahamut.slnx) not found.");
    }
}
