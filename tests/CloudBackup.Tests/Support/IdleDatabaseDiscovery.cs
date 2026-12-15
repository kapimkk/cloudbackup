using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;

namespace CloudBackup.Tests.Support;

internal sealed class IdleDatabaseDiscovery : IDatabaseDiscoveryService
{
    public Task<IReadOnlyList<string>> FetchAvailableDatabasesAsync(
        DatabaseConfig config,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<string>>([]);
    }
}
