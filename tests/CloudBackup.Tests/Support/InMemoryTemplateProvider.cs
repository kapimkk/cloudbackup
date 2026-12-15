using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Database;

namespace CloudBackup.Tests.Support;

internal sealed class InMemoryTemplateProvider : IDbCommandTemplateProvider
{
    private readonly IReadOnlyList<DbCommandTemplate> _templates = DbCommandCatalog.CreateDefault().Commands;

    public string CatalogFilePath => "db_commands.json";

    public Task EnsureDefaultAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<IReadOnlyList<DbCommandTemplate>> GetAllAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(_templates);

    public Task<DbCommandTemplate?> GetByEngineKeyAsync(string engineKey, CancellationToken cancellationToken = default)
    {
        var match = _templates.FirstOrDefault(template =>
            string.Equals(template.EngineKey, engineKey, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(match);
    }

    public Task SaveAsync(IReadOnlyList<DbCommandTemplate> commands, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
