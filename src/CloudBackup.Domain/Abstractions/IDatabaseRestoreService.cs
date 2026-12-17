using CloudBackup.Domain.Database;

namespace CloudBackup.Domain.Abstractions;

/// <summary>Restaura um backup num banco PostgreSQL (existente ou criado na hora).</summary>
public interface IDatabaseRestoreService
{
    /// <summary>Reconhece o formato do arquivo e, no ZIP, os dumps dentro dele.</summary>
    DumpInspection Inspect(string path);

    /// <summary>Lista os bancos do servidor (também serve como teste de conexão).</summary>
    Task<IReadOnlyList<string>> ListDatabasesAsync(PostgresConnection connection, CancellationToken cancellationToken = default);

    /// <summary>Restaura. Erros esperados voltam no resultado, não como exceção.</summary>
    Task<DatabaseRestoreResult> RestoreAsync(
        DatabaseRestoreRequest request,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default);
}
