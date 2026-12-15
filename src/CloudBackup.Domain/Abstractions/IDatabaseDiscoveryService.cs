using CloudBackup.Domain.Configuration;

namespace CloudBackup.Domain.Abstractions;

/// <summary>
/// Lista os bancos de um servidor usando o comando de descoberta do motor.
/// </summary>
public interface IDatabaseDiscoveryService
{
    /// <summary>
    /// Executa a descoberta e devolve os nomes, sem os esquemas de sistema.
    /// </summary>
    Task<IReadOnlyList<string>> FetchAvailableDatabasesAsync(
        DatabaseConfig config,
        CancellationToken cancellationToken = default);
}
