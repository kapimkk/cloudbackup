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
