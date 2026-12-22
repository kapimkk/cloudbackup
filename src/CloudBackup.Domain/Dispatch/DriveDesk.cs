namespace CloudBackup.Domain.Dispatch;

/// <summary>Um item do controle de envio.</summary>
public sealed record DriveDeskEntry(string Title, string Detail);

/// <summary>Pendentes e o que já está no Drive.</summary>
public sealed record DriveDeskBoard(
    IReadOnlyList<DriveDeskEntry> Pending,
    IReadOnlyList<DriveDeskEntry> Updated);

/// <summary>Resultado de um clique em enviar.</summary>
public sealed record DriveDeskResult(bool Uploaded, string Message);

/// <summary>
/// Gera o arquivo na pasta backup e envia ao Drive, sem o operador editar JSON.
/// </summary>
public interface IDriveDeskService
{
    /// <summary>Lê a pasta backup e o controle.</summary>
    Task<DriveDeskBoard> LoadBoardAsync(CancellationToken cancellationToken = default);

    /// <summary>Compacta os caminhos escolhidos (com senha, se informada) e envia, se ainda não estiverem atualizados.</summary>
    Task<DriveDeskResult> SendPathsAsync(IReadOnlyList<string> paths, string? zipPassword = null, CancellationToken cancellationToken = default);

    /// <summary>Gera o dump do PostgreSQL local (com senha no ZIP, se informada) e envia.</summary>
    Task<DriveDeskResult> SendLocalPostgresAsync(string? zipPassword = null, CancellationToken cancellationToken = default);

    /// <summary>Envia os arquivos que ainda estão em backup/pendentes.</summary>
    Task<DriveDeskResult> SendPendingAsync(CancellationToken cancellationToken = default);
}
