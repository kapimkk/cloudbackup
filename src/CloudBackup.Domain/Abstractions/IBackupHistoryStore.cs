using CloudBackup.Domain.Monitoring;

namespace CloudBackup.Domain.Abstractions;

/// <summary>Histórico local das execuções: quanto tempo levaram e quanto espaço usaram.</summary>
public interface IBackupHistoryStore
{
    /// <summary>Acrescenta uma execução. Falha de gravação nunca interrompe o backup.</summary>
    Task AppendAsync(BackupHistoryEntry entry, CancellationToken cancellationToken = default);

    /// <summary>Execuções, da mais nova para a mais antiga.</summary>
    Task<IReadOnlyList<BackupHistoryEntry>> ReadAsync(CancellationToken cancellationToken = default);
}
