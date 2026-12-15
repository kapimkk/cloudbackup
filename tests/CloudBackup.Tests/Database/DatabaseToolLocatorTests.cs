using CloudBackup.Infrastructure.Database;

namespace CloudBackup.Tests.Database;

public class DatabaseToolLocatorTests
{
    [Fact]
    public void Newest_picks_the_highest_version_bin()
    {
        var root = Path.Combine(Path.GetTempPath(), "cb-tools-" + Guid.NewGuid().ToString("N"));
        var older = Path.Combine(root, "15", "bin");
        var newer = Path.Combine(root, "16", "bin");
        Directory.CreateDirectory(older);
        Directory.CreateDirectory(newer);
        var fileName = OperatingSystem.IsWindows() ? "pg_dump.exe" : "pg_dump";
        File.WriteAllText(Path.Combine(older, fileName), "old");
        File.WriteAllText(Path.Combine(newer, fileName), "new");

        try
        {
            var found = DatabaseToolLocator.Newest(fileName, [older, newer]);
            Assert.Equal(Path.Combine(newer, fileName), found);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Resolve_keeps_a_rooted_path()
    {
        var rooted = OperatingSystem.IsWindows()
            ? @"C:\ferramentas\pg_dump.exe"
            : "/opt/pgsql/bin/pg_dump";

        Assert.Equal(rooted, DatabaseToolLocator.ResolveExecutable(rooted));
    }
}
