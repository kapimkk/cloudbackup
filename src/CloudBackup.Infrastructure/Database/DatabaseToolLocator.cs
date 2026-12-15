namespace CloudBackup.Infrastructure.Database;

/// <summary>
/// Acha pg_dump, psql, mysqldump e mysql nos lugares em que o Windows e o Linux instalam.
/// </summary>
public static class DatabaseToolLocator
{
    /// <summary>Programas encontrados nesta máquina. O campo fica nulo quando não há arquivo.</summary>
    public static DatabaseTools Locate()
    {
        return new DatabaseTools(
            FindPostgres("pg_dump"),
            FindPostgres("psql"),
            FindMySql("mysqldump"),
            FindMySql("mysql"));
    }

    /// <summary>
    /// Se o comando ainda é só o nome do programa, troca pelo caminho instalado.
    /// </summary>
    public static string ResolveExecutable(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return fileName;

        var trimmed = fileName.Trim().Trim('"');
        if (Path.IsPathRooted(trimmed) || trimmed.Contains(Path.DirectorySeparatorChar) || trimmed.Contains('/'))
            return trimmed;

        var bare = Path.GetFileNameWithoutExtension(trimmed);
        var tools = Locate();
        var found = bare.ToLowerInvariant() switch
        {
            "pg_dump" => tools.PgDumpPath,
            "psql" => tools.PsqlPath,
            "mysqldump" => tools.MySqlDumpPath,
            "mysql" => tools.MySqlPath,
            _ => null
        };
        return string.IsNullOrWhiteSpace(found) ? trimmed : found;
    }

    /// <summary>Escolhe o binário da versão mais nova entre pastas <c>bin</c>.</summary>
    public static string? Newest(string fileName, IEnumerable<string> binDirectories)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        string? bestPath = null;
        var bestVersion = new Version(0, 0);
        var sawAny = false;
        foreach (var directory in binDirectories)
        {
            if (string.IsNullOrWhiteSpace(directory))
                continue;

            var candidate = Path.Combine(directory, fileName);
            if (!File.Exists(candidate))
                continue;

            sawAny = true;
            var version = VersionOf(directory);
            if (bestPath is null || version > bestVersion)
            {
                bestPath = candidate;
                bestVersion = version;
            }
        }

        return sawAny ? bestPath : null;
    }

    private static string? FindPostgres(string name)
    {
        var file = ExecutableName(name);
        var bins = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            AddVersionBins(bins, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PostgreSQL"));
            var x86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrWhiteSpace(x86))
                AddVersionBins(bins, Path.Combine(x86, "PostgreSQL"));
        }
        else
        {
            AddVersionBins(bins, "/usr/lib/postgresql");
            AddVersionBins(bins, "/usr/lib64/postgresql");
            AddPrefixedBins(bins, "/usr", "pgsql-");
            bins.Add("/usr/local/pgsql/bin");
            bins.Add("/usr/bin");
            bins.Add("/usr/local/bin");
        }

        return Newest(file, bins);
    }

    private static string? FindMySql(string name)
    {
        var file = ExecutableName(name);
        var bins = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            AddMySqlBins(bins, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            var x86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrWhiteSpace(x86))
                AddMySqlBins(bins, x86);
        }
        else
        {
            bins.Add("/usr/bin");
            bins.Add("/usr/local/bin");
            bins.Add("/usr/local/mysql/bin");
        }

        return Newest(file, bins);
    }

    private static void AddMySqlBins(List<string> bins, string programFiles)
    {
        if (!Directory.Exists(programFiles))
            return;

        foreach (var directory in Directory.EnumerateDirectories(programFiles))
        {
            var name = Path.GetFileName(directory);
            if (!name.Contains("MySQL", StringComparison.OrdinalIgnoreCase)
                && !name.Contains("MariaDB", StringComparison.OrdinalIgnoreCase))
                continue;

            var bin = Path.Combine(directory, "bin");
            if (Directory.Exists(bin))
                bins.Add(bin);

            AddVersionBins(bins, directory);
        }
    }

    private static void AddPrefixedBins(List<string> bins, string parent, string prefix)
    {
        if (!Directory.Exists(parent))
            return;

        foreach (var directory in Directory.EnumerateDirectories(parent))
        {
            var name = Path.GetFileName(directory);
            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;

            var bin = Path.Combine(directory, "bin");
            if (Directory.Exists(bin))
                bins.Add(bin);
        }
    }

    private static void AddVersionBins(List<string> bins, string productRoot)
    {
        if (!Directory.Exists(productRoot))
            return;

        foreach (var versionDir in Directory.EnumerateDirectories(productRoot))
        {
            var bin = Path.Combine(versionDir, "bin");
            if (Directory.Exists(bin))
                bins.Add(bin);

            foreach (var nested in Directory.EnumerateDirectories(versionDir))
            {
                var nestedBin = Path.Combine(nested, "bin");
                if (Directory.Exists(nestedBin))
                    bins.Add(nestedBin);
            }
        }
    }

    private static string ExecutableName(string name)
    {
        return OperatingSystem.IsWindows() ? name + ".exe" : name;
    }

    private static Version VersionOf(string binDirectory)
    {
        var parent = Directory.GetParent(binDirectory)?.Name ?? string.Empty;
        var digits = new string(parent.TakeWhile(character => char.IsDigit(character) || character == '.').ToArray()).Trim('.');
        if (Version.TryParse(digits, out var version))
            return version;

        // TryParse recusa um número só. A pasta "16" é a versão 16.0.
        return int.TryParse(digits, out var major) ? new Version(major, 0) : new Version(0, 0);
    }
}

/// <summary>Caminhos absolutos encontrados, ou nulos.</summary>
public sealed record DatabaseTools(string? PgDumpPath, string? PsqlPath, string? MySqlDumpPath, string? MySqlPath);
