namespace CloudBackup.Domain.Configuration;

/// <summary>
/// Uma pasta onde arquivos antigos de certos formatos são apagados.
/// </summary>
public sealed class LogCleanupRule
{
    /// <summary>Identificador estável.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>Nome mostrado na tela.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>A regra entra na limpeza automática.</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>Pasta no Windows ou no Linux.</summary>
    public string FolderPath { get; set; } = string.Empty;

    /// <summary>Formatos aceitos, como <c>.log</c> ou <c>*.log.gz</c>.</summary>
    public List<string> Extensions { get; set; } = [".log"];

    /// <summary>Apaga arquivos modificados há mais que esta quantidade de dias.</summary>
    public int OlderThanDays { get; set; } = 30;

    /// <summary>Inclui as subpastas.</summary>
    public bool IncludeSubfolders { get; set; } = true;

    /// <summary>Remove subpastas que ficaram vazias depois da limpeza.</summary>
    public bool DeleteEmptyFolders { get; set; }

    /// <summary>Ajusta valores nulos e formatos.</summary>
    public void Normalize()
    {
        Id = string.IsNullOrWhiteSpace(Id) ? Guid.NewGuid().ToString() : Id.Trim();
        Name = Name?.Trim() ?? string.Empty;
        FolderPath = FolderPath?.Trim().Trim('"') ?? string.Empty;
        Extensions = (Extensions ?? [])
            .Select(NormalizePattern)
            .Where(pattern => pattern.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Transforma <c>log</c>, <c>.log</c> e <c>*.log</c> no mesmo formato <c>.log</c>.</summary>
    public static string NormalizePattern(string? value)
    {
        var text = value?.Trim() ?? string.Empty;
        if (text.Length == 0)
            return string.Empty;

        if (text.Contains('*', StringComparison.Ordinal) || text.Contains('?', StringComparison.Ordinal))
            return text.StartsWith("*.", StringComparison.Ordinal) && text.IndexOfAny(['*', '?'], 2) < 0
                ? text[1..].ToLowerInvariant()
                : text;

        return (text.StartsWith('.') ? text : "." + text).ToLowerInvariant();
    }

    /// <summary>Erros da regra.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        var label = string.IsNullOrWhiteSpace(Name) ? FolderPath : Name;
        if (string.IsNullOrWhiteSpace(Name))
            errors.Add("Toda regra de limpeza precisa de um nome.");
        if (string.IsNullOrWhiteSpace(FolderPath))
            errors.Add($"A regra de limpeza '{label}' precisa de uma pasta.");
        else if (!Path.IsPathRooted(FolderPath))
            errors.Add($"A pasta da regra '{label}' precisa ser um caminho completo.");
        else if (IsProtectedFolder(FolderPath))
            errors.Add($"A pasta '{FolderPath}' é uma raiz de disco ou pasta do sistema e não pode ser limpa.");
        if (Extensions is null || Extensions.Count == 0)
            errors.Add($"A regra de limpeza '{label}' precisa de ao menos um formato de arquivo.");
        else if (Extensions.Any(pattern => pattern is "*" or "*.*" or ".*"))
            errors.Add($"A regra '{label}' não pode apagar todos os formatos. Escolha extensões específicas.");
        if (OlderThanDays is < 1 or > 36500)
            errors.Add($"A regra '{label}' precisa de uma idade entre 1 e 36500 dias.");
        return errors;
    }

    /// <summary>Raízes de disco e pastas do sistema que nunca são limpas.</summary>
    public static bool IsProtectedFolder(string folder)
    {
        string full;
        try
        {
            full = Path.GetFullPath(folder).TrimEnd('\\', '/');
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return true;
        }

        if (full.Length == 0)
            return true;

        var root = Path.GetPathRoot(Path.GetFullPath(folder))?.TrimEnd('\\', '/') ?? string.Empty;
        if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            return true;

        string[] blocked = OperatingSystem.IsWindows()
            ? [
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) ?? string.Empty
            ]
            : ["/bin", "/boot", "/dev", "/etc", "/lib", "/lib64", "/proc", "/root", "/sbin", "/sys", "/usr", "/var", "/home",
                "/opt", "/srv", "/run", "/mnt", "/media", "/var/lib",
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)];
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return blocked.Where(path => !string.IsNullOrWhiteSpace(path))
            .Any(path => string.Equals(full, path.TrimEnd('\\', '/'), comparison));
    }
}
