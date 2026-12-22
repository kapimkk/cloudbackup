using CloudBackup.Domain.Backups;

namespace CloudBackup.Infrastructure.GoogleDrive;

/// <summary>
/// Monta as consultas do Drive usadas na retenção, sem alcançar arquivos de outras tarefas.
/// </summary>
public static class DriveFileQuery
{
    /// <summary>Chave gravada em appProperties.</summary>
    public const string JobIdProperty = "CloudBackupJobId";

    /// <summary>Nome da tarefa gravado em appProperties.</summary>
    public const string JobNameProperty = "CloudBackupJobName";

    /// <summary>Arquivos da tarefa dentro da pasta, pelo identificador gravado no upload.</summary>
    public static string ByJobId(string folderId, string jobId)
    {
        return $"'{Escape(folderId)}' in parents and trashed = false and appProperties has {{ key='{JobIdProperty}' and value='{Escape(jobId)}' }}";
    }

    /// <summary>Computador que enviou o arquivo, gravado em appProperties.</summary>
    public const string MachineProperty = "CloudBackupMachine";

    /// <summary>Instalação que enviou o arquivo: diferencia computadores com o mesmo nome.</summary>
    public const string InstallationProperty = "CloudBackupInstall";

    /// <summary>Tipo do conteúdo: banco ou arquivos.</summary>
    public const string KindProperty = "CloudBackupKind";

    /// <summary>Espera normal entre dois backups daquela máquina, em horas.</summary>
    public const string IntervalProperty = "CloudBackupEvery";

    /// <summary>Marca as pastas criadas pelo CloudBackup.</summary>
    public const string FolderMarkerProperty = "CloudBackupFolder";

    /// <summary>Tipo MIME de pasta no Drive.</summary>
    public const string FolderMimeType = "application/vnd.google-apps.folder";

    /// <summary>
    /// Arquivos da tarefa em qualquer pasta (a pasta de envio pode ter subpastas por mês).
    /// O id da tarefa é um GUID gravado pelo próprio CloudBackup, então não alcança arquivos alheios.
    /// </summary>
    public static string ByJobIdAnywhere(string jobId)
    {
        return $"trashed = false and mimeType != '{FolderMimeType}' and appProperties has {{ key='{JobIdProperty}' and value='{Escape(jobId)}' }}";
    }

    /// <summary>Subpasta com o nome exato dentro da pasta mãe.</summary>
    public static string ChildFolder(string parentId, string name)
    {
        return $"'{Escape(parentId)}' in parents and trashed = false and mimeType = '{FolderMimeType}' and name = '{Escape(name)}'";
    }

    /// <summary>Itens (arquivos e pastas) dentro da pasta.</summary>
    public static string Children(string parentId)
    {
        return $"'{Escape(parentId)}' in parents and trashed = false";
    }

    /// <summary>
    /// Arquivo enviado por outro computador (quando ambos gravaram o nome do computador).
    /// A retenção de um computador não apaga as cópias do outro.
    /// </summary>
    public static bool FromOtherComputer(IDictionary<string, string>? appProperties, string computerName)
    {
        return appProperties is not null
               && appProperties.TryGetValue(MachineProperty, out var machine)
               && !string.IsNullOrWhiteSpace(machine)
               && !string.Equals(machine, computerName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Arquivo de outra instalação. Quando o arquivo tem o identificador, ele decide sozinho (mesmo que o nome
    /// do computador seja igual); arquivos de versões antigas são comparados pelo nome.
    /// </summary>
    public static bool FromOtherInstallation(IDictionary<string, string>? appProperties, string installationId, string computerName)
    {
        var owner = Property(appProperties, InstallationProperty);
        return owner.Length > 0
            ? !string.Equals(owner, installationId, StringComparison.Ordinal)
            : FromOtherComputer(appProperties, computerName);
    }

    /// <summary>Valor gravado no arquivo, ou vazio.</summary>
    public static string Property(IDictionary<string, string>? appProperties, string key) =>
        appProperties is not null && appProperties.TryGetValue(key, out var value) ? value ?? string.Empty : string.Empty;

    /// <summary>Corta o valor para caber no limite do Drive (124 bytes somando chave e valor).</summary>
    public static string FitProperty(string key, string? value)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        var room = 124 - System.Text.Encoding.UTF8.GetByteCount(key);
        while (System.Text.Encoding.UTF8.GetByteCount(trimmed) > room)
            trimmed = trimmed[..^(char.IsLowSurrogate(trimmed[^1]) && trimmed.Length > 1 ? 2 : 1)];

        return trimmed;
    }

    /// <summary>Fallback pelo prefixo do nome do artefato, ainda limitado à pasta de destino.</summary>
    public static string ByNamePrefix(string folderId, string namePrefix)
    {
        return $"'{Escape(folderId)}' in parents and trashed = false and name contains '{Escape(namePrefix)}'";
    }

    /// <summary>Prefixo estável do arquivo local, com sublinhado final.</summary>
    public static string NamePrefix(string jobName)
    {
        return ArtifactNames.Sanitize(jobName) + "_";
    }

    /// <summary>Escapa aspas e barras para a linguagem de consulta do Drive.</summary>
    /// <summary>
    /// Confere, já com o arquivo em mãos, se ele pertence mesmo à tarefa. A consulta por nome usa
    /// "contains" no Drive e pegaria "mydb_..." para a tarefa "db"; aqui o prefixo precisa ser exato
    /// e um arquivo marcado com o id de outra tarefa nunca entra.
    /// </summary>
    public static bool BelongsToJob(string? name, IDictionary<string, string>? appProperties, string? jobId, string? jobName)
    {
        if (appProperties is not null && appProperties.TryGetValue(JobIdProperty, out var owner) && !string.IsNullOrWhiteSpace(owner))
            return !string.IsNullOrWhiteSpace(jobId) && string.Equals(owner, jobId.Trim(), StringComparison.Ordinal);

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(jobName))
            return false;

        return name.StartsWith(NamePrefix(jobName), StringComparison.OrdinalIgnoreCase);
    }

    public static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        return value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);
    }
}
