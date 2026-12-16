using CloudBackup.Domain.Configuration;
using CloudBackup.Infrastructure.Database;

namespace CloudBackup.Infrastructure.Cleanup;

/// <summary>Pasta de log encontrada neste computador, com os formatos que costuma ter.</summary>
public sealed record LogFolderSuggestion(string Name, string FolderPath, IReadOnlyList<string> Patterns, string Note)
{
    /// <summary>Texto da lista de sugestões.</summary>
    public string Label => Name + " — " + FolderPath;
}

/// <summary>
/// Procura pastas de log conhecidas (deste app, PostgreSQL, IIS, Tomcat, nginx, Apache...) que existem
/// neste computador. Só sugere: nada é apagado sem o usuário criar e salvar a regra.
/// </summary>
public static class LogFolderLocator
{
    /// <summary>Sugestões que existem neste computador, sem repetir pasta.</summary>
    public static IReadOnlyList<LogFolderSuggestion> Suggest(string appLogsDirectory)
    {
        var candidates = new List<LogFolderSuggestion>
        {
            new("Logs do CloudBackup", appLogsDirectory, [".log"], "Registros deste aplicativo.")
        };

        if (OperatingSystem.IsWindows())
            AddWindows(candidates);
        else
            AddUnix(candidates);

        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        return candidates
            .Where(candidate => SafeExists(candidate.FolderPath) && !LogCleanupRule.IsProtectedFolder(candidate.FolderPath))
            .GroupBy(candidate => Path.GetFullPath(candidate.FolderPath).TrimEnd('\\', '/'), comparer)
            .Select(group => group.First())
            .ToList();
    }

    private static void AddWindows(List<LogFolderSuggestion> list)
    {
        var postgresData = new List<string>(DatabaseToolLocator.PostgresDataDirectoriesFromRegistry());
        foreach (var programFiles in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
                 }.Where(path => !string.IsNullOrWhiteSpace(path)))
        {
            foreach (var version in Children(Path.Combine(programFiles, "PostgreSQL")))
                postgresData.Add(Path.Combine(version, "data"));

            foreach (var tomcat in Children(Path.Combine(programFiles, "Apache Software Foundation")))
                list.Add(new("Logs do Tomcat (" + Path.GetFileName(tomcat) + ")", Path.Combine(tomcat, "logs"), [".log", ".txt"], "Logs do servidor Tomcat."));
        }

        foreach (var data in postgresData)
        {
            var version = Path.GetFileName(Path.GetDirectoryName(data.TrimEnd('\\')) ?? string.Empty);
            list.Add(new("Logs do PostgreSQL " + version, Path.Combine(data, "log"), [".log", ".csv", ".json"],
                "Costuma exigir abrir o CloudBackup como administrador."));
        }

        list.Add(new("Logs do IIS", @"C:\inetpub\logs\LogFiles", [".log"], "Logs dos sites do IIS. Exige administrador."));
        list.Add(new("Logs do XAMPP (Apache)", @"C:\xampp\apache\logs", [".log"], "Logs do Apache do XAMPP."));
        list.Add(new("Logs do XAMPP (MySQL)", @"C:\xampp\mysql\data", [".err"], "Só arquivos .err (erros) do MySQL do XAMPP."));
        list.Add(new("Arquivos temporários do usuário", Path.GetTempPath(), [".tmp", ".log"], "Temporários antigos da sua conta."));
    }

    private static void AddUnix(List<LogFolderSuggestion> list)
    {
        string[] rotated = [".log", "*.log.*", ".gz"];
        list.Add(new("Logs do PostgreSQL", "/var/log/postgresql", rotated, "Exige sudo ou o usuário no grupo adm."));
        foreach (var version in Children("/var/lib/postgresql"))
            list.Add(new("Logs do PostgreSQL " + Path.GetFileName(version), Path.Combine(version, "main", "log"), [".log", ".csv"], "Exige sudo."));
        list.Add(new("Logs do PostgreSQL (RHEL)", "/var/lib/pgsql/data/log", [".log"], "Exige sudo."));
        list.Add(new("Logs do nginx", "/var/log/nginx", rotated, "Exige sudo."));
        list.Add(new("Logs do Apache", "/var/log/apache2", rotated, "Exige sudo."));
        list.Add(new("Logs do Apache (httpd)", "/var/log/httpd", rotated, "Exige sudo."));
        list.Add(new("Logs do MySQL", "/var/log/mysql", rotated, "Exige sudo."));
        list.Add(new("Logs do Tomcat", "/opt/tomcat/logs", [".log", ".txt"], "Pode exigir sudo."));
        list.Add(new("Logs do Docker (contêineres)", "/var/lib/docker/containers", ["*-json.log.*"], "Só arquivos já rotacionados. Exige sudo."));
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home))
            list.Add(new("Logs da sua pasta .cache", Path.Combine(home, ".cache"), [".log"], "Logs antigos de programas da sua conta."));
        list.Add(new("Temporários do sistema", "/tmp", [".log", ".tmp"], "Arquivos temporários antigos."));
    }

    private static IEnumerable<string> Children(string parent)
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

    private static bool SafeExists(string path)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(path) && Directory.Exists(path);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or ArgumentException)
        {
            return false;
        }
    }
}
