using CloudBackup.Domain.Backups;

namespace CloudBackup.Domain.Abstractions;

/// <summary>
/// Coordena uma execução de backup local.
/// Prepara a origem, compacta quando necessário e deixa o artefato em staging.
/// </summary>
public interface IBackupOrchestrator
{
    /// <summary>
    /// Dispara o fluxo de backup.
    /// </summary>
    /// <param name="jobId">
    /// Identificador opcional. Nulo considera somente as tarefas habilitadas.
    /// Informado, seleciona essa tarefa mesmo se estiver desabilitada.
    /// </param>
    /// <param name="cancellationToken">Cancelamento da execução.</param>
    /// <returns>Resultado do disparo, sem senhas na mensagem.</returns>
    Task<BackupRunResult> RunAsync(string? jobId = null, CancellationToken cancellationToken = default);
}
