using System.Globalization;
using CloudBackup.Domain.Enums;

namespace CloudBackup.Domain.Configuration;

/// <summary>
/// Regras da configuração de envio: validação do nome e o caminho de pastas de cada arquivo.
/// Ordem das subpastas: computador / tipo / backup / mês.
/// </summary>
public static class UploadFolderLayout
{
    /// <summary>Tamanho máximo do nome de uma pasta.</summary>
    public const int MaxNameLength = 100;

    /// <summary>Nome dado à pasta de envio de um config.json antigo, que já tinha pasta do Drive mas não tinha este nome.</summary>
    public const string LegacyFolderName = "CloudBackup";

    /// <summary>Subpasta dos backups de arquivos.</summary>
    public const string FilesFolder = "Arquivos";

    /// <summary>Subpasta dos backups de banco.</summary>
    public const string DatabaseFolder = "Bancos de dados";

    /// <summary>Mensagem usada quando o envio não foi configurado.</summary>
    public const string MissingMessage =
        "Falta a configuração de envio: em 1. Google Drive, informe o nome da pasta onde os backups vão ficar e salve.";

    private static readonly char[] Forbidden = ['/', '\\', ':', '*', '?', '"', '<', '>', '|'];

    /// <summary>Nulo quando o nome serve; senão, o motivo.</summary>
    public static string? ValidateFolderName(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
            return "Informe o nome da pasta onde os backups vão ficar no Drive.";
        if (trimmed.Length > MaxNameLength)
            return $"O nome da pasta pode ter até {MaxNameLength} caracteres.";
        if (trimmed is "." or "..")
            return "Escolha um nome de pasta de verdade, não \".\" nem \"..\".";
        if (trimmed.IndexOfAny(Forbidden) >= 0)
            return "O nome da pasta não pode ter / \\ : * ? \" < > |.";
        if (trimmed.Any(char.IsControl))
            return "O nome da pasta tem caracteres inválidos.";
        return null;
    }

    /// <summary>Subpastas abaixo da pasta de envio para um arquivo deste backup.</summary>
    public static IReadOnlyList<string> Subfolders(UploadSettings settings, BackupJob job, DateTimeOffset when, string computerName)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(job);
        return Subfolders(settings, job.Type, job.Name, when, computerName);
    }

    /// <summary>Subpastas abaixo da pasta de envio.</summary>
    public static IReadOnlyList<string> Subfolders(UploadSettings settings, BackupJobType type, string? jobName, DateTimeOffset when, string computerName)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var parts = new List<string>();
        if (settings.SubfolderPerComputer)
            parts.Add(Clean(computerName, "Computador"));
        if (settings.SubfolderPerType)
            parts.Add(type == BackupJobType.Database ? DatabaseFolder : FilesFolder);
        if (settings.SubfolderPerJob)
            parts.Add(Clean(jobName, "Backup"));
        if (settings.SubfolderPerMonth)
            parts.Add(when.ToString("yyyy-MM", CultureInfo.InvariantCulture));
        return parts;
    }

    /// <summary>Exemplo do caminho no Drive para mostrar na tela.</summary>
    public static string Preview(UploadSettings settings, string computerName, DateTimeOffset when)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var root = string.IsNullOrWhiteSpace(settings.FolderName) ? "(nome da pasta)" : settings.FolderName.Trim();
        var parts = new List<string> { root };
        parts.AddRange(Subfolders(settings, BackupJobType.Database, "Meu backup", when, computerName));
        parts.Add("Meu_backup_" + when.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".zip");
        return string.Join(" / ", parts);
    }

    /// <summary>Nome seguro para uma subpasta.</summary>
    public static string Clean(string? value, string fallback)
    {
        var text = new string((value ?? string.Empty).Trim().Select(character =>
            Array.IndexOf(Forbidden, character) >= 0 || char.IsControl(character) ? '_' : character).ToArray()).Trim();
        if (text.Length == 0 || text is "." or "..")
            return fallback;
        return text.Length <= MaxNameLength ? text : text[..MaxNameLength].TrimEnd();
    }
}
