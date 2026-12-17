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
            FindMySql("mysql"))
        {
            PgRestorePath = FindPostgres("pg_restore")
        };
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
            "pg_restore" => tools.PgRestorePath,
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
            foreach (var installation in PostgresInstallationsFromRegistry())
                bins.Add(Path.Combine(installation, "bin"));
            foreach (var programFiles in ProgramFolders())
                AddVersionBins(bins, Path.Combine(programFiles, "PostgreSQL"));
        }
        else
        {
            AddVersionBins(bins, "/usr/lib/postgresql");
            AddVersionBins(bins, "/usr/lib64/postgresql");
            AddPrefixedBins(bins, "/usr", "pgsql-");
            bins.Add("/usr/local/pgsql/bin");
            bins.Add("/opt/homebrew/opt/libpq/bin");
            AddVersionBins(bins, "/Applications/Postgres.app/Contents/Versions");
            bins.Add("/usr/bin");
            bins.Add("/usr/local/bin");
            bins.Add("/opt/homebrew/bin");
        }

        return Newest(file, bins) ?? FromPath(file);
    }

    private static string? FindMySql(string name)
    {
        var file = ExecutableName(name);
        var bins = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            foreach (var programFiles in ProgramFolders())
                AddMySqlBins(bins, programFiles);
            bins.Add(@"C:\xampp\mysql\bin");
            AddVersionBins(bins, @"C:\laragon\bin\mysql");
        }
        else
        {
            bins.Add("/usr/bin");
            bins.Add("/usr/local/bin");
            bins.Add("/usr/local/mysql/bin");
            bins.Add("/opt/homebrew/bin");
            bins.Add("/opt/lampp/bin");
        }

        return Newest(file, bins) ?? FromPath(file);
    }

    /// <summary>Procura o programa nas pastas do PATH.</summary>
    public static string? FromPath(string fileName)
    {
        var variable = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(variable))
            return null;

        foreach (var directory in variable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory.Trim().Trim('"'), fileName);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch (ArgumentException)
            {
            }
        }

        return null;
    }

    private static IEnumerable<string> ProgramFolders()
    {
        var folders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetEnvironmentVariable("ProgramW6432") ?? string.Empty
        };
        return folders.Where(folder => !string.IsNullOrWhiteSpace(folder)).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Pastas de instalação que o instalador do PostgreSQL grava no registro (vale para outros discos).</summary>
    public static IReadOnlyList<string> PostgresInstallationsFromRegistry()
    {
        var found = new List<string>();
        if (!OperatingSystem.IsWindows())
            return found;

        try
        {
            using var root = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\PostgreSQL\Installations");
            if (root is null)
                return found;

            foreach (var name in root.GetSubKeyNames())
            {
                using var key = root.OpenSubKey(name);
                if (key?.GetValue("Base Directory") is string baseDirectory && Directory.Exists(baseDirectory))
                    found.Add(baseDirectory.TrimEnd('\\'));
            }
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
        }

        return found;
    }

    /// <summary>Pastas de dados do PostgreSQL registradas pelo instalador do Windows.</summary>
    public static IReadOnlyList<string> PostgresDataDirectoriesFromRegistry()
    {
        var found = new List<string>();
        if (!OperatingSystem.IsWindows())
            return found;

        try
        {
            using var root = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\PostgreSQL\Installations");
            if (root is null)
                return found;

            foreach (var name in root.GetSubKeyNames())
            {
                using var key = root.OpenSubKey(name);
                if (key?.GetValue("Data Directory") is string data && !string.IsNullOrWhiteSpace(data))
                    found.Add(data.TrimEnd('\\'));
            }
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
        }

        return found;
    }

    private static List<string> SafeDirectories(string parent)
    {
        try
        {
            return Directory.Exists(parent) ? Directory.EnumerateDirectories(parent).ToList() : [];
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return [];
        }
    }

    private static void AddMySqlBins(List<string> bins, string programFiles)
    {
        foreach (var directory in SafeDirectories(programFiles))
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
        foreach (var directory in SafeDirectories(parent))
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
        foreach (var versionDir in SafeDirectories(productRoot))
        {
            var bin = Path.Combine(versionDir, "bin");
            if (Directory.Exists(bin))
                bins.Add(bin);

            foreach (var nested in SafeDirectories(versionDir))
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
public sealed record DatabaseTools(string? PgDumpPath, string? PsqlPath, string? MySqlDumpPath, string? MySqlPath)
{
    /// <summary>pg_restore, usado na restauração de dumps customizados.</summary>
    public string? PgRestorePath { get; init; }
}
