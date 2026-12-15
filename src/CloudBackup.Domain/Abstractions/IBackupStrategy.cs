using CloudBackup.Domain.Backups;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;

namespace CloudBackup.Domain.Abstractions;

/// <summary>
/// Prepara o artefato de origem de um tipo de tarefa dentro da pasta de trabalho.
/// </summary>
public interface IBackupStrategy
{
    /// <summary>Tipo de tarefa que esta estratégia sabe preparar.</summary>
    BackupJobType SupportedType { get; }

    /// <summary>
    /// Produz o artefato intermediário.
    /// Para arquivos, o caminho é um manifesto com os caminhos de origem.
    /// Para banco, o caminho é o arquivo de dump. Um aviso lista bancos que não entraram.
    /// </summary>
    Task<PreparedArtifact> PrepareSourceArtifactAsync(BackupJob job, string workingDirectory, CancellationToken cancellationToken = default);
}
