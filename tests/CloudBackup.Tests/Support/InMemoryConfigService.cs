using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;

namespace CloudBackup.Tests.Support;

internal sealed class InMemoryConfigService : IConfigService
{
    public AppConfig Config { get; set; } = AppConfig.CreateDefault();

    public string ConfigFilePath => "config.json";

    public Task EnsureDefaultAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<AppConfig> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Config);

    public Task SaveAsync(AppConfig config, CancellationToken cancellationToken = default)
    {
        Config = config;
        return Task.CompletedTask;
    }
}
