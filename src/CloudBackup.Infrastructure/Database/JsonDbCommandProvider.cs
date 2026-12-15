using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Database;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.Infrastructure.Serialization;

namespace CloudBackup.Infrastructure.Database;

/// <summary>
/// Persiste o catálogo de dumps em db_commands.json, na pasta do executável.
/// </summary>
public sealed class JsonDbCommandProvider : IDbCommandTemplateProvider
{
    private readonly PortablePaths _paths;
    private readonly ILoggerService _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Cria o provedor de modelos.</summary>
    public JsonDbCommandProvider(PortablePaths paths, ILoggerService logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(logger);
        _paths = paths;
        _logger = logger;
    }

    /// <inheritdoc />
    public string CatalogFilePath => _paths.DbCommandsFilePath;

    /// <inheritdoc />
    public async Task EnsureDefaultAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (File.Exists(_paths.DbCommandsFilePath))
                return;

            await WriteDefaultAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DbCommandTemplate>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var catalog = await ReadCatalogAsync(cancellationToken).ConfigureAwait(false);
        return catalog.Commands.ToList();
    }

    /// <inheritdoc />
    public async Task SaveAsync(IReadOnlyList<DbCommandTemplate> commands, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(commands);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_paths.DbCommandsFilePath))
                await WriteDefaultAsync(cancellationToken).ConfigureAwait(false);

            var catalog = await JsonFileStore.ReadAsync<DbCommandCatalog>(_paths.DbCommandsFilePath, cancellationToken)
                .ConfigureAwait(false);
            catalog.Normalize();
            catalog.Commands = commands.Where(command => command is not null).ToList();
            catalog.Normalize();
            var errors = catalog.Validate();
            if (errors.Count > 0)
                throw new ConfigurationException(string.Join(Environment.NewLine, errors));

            await JsonFileStore.WriteAtomicAsync(_paths.DbCommandsFilePath, catalog, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<DbCommandTemplate?> GetByEngineKeyAsync(string engineKey, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(engineKey))
            throw new ArgumentException("A chave do motor é obrigatória.", nameof(engineKey));

        var catalog = await ReadCatalogAsync(cancellationToken).ConfigureAwait(false);
        return catalog.Commands.FirstOrDefault(command =>
            string.Equals(command.EngineKey, engineKey.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private async Task<DbCommandCatalog> ReadCatalogAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_paths.DbCommandsFilePath))
                await WriteDefaultAsync(cancellationToken).ConfigureAwait(false);

            var catalog = await JsonFileStore.ReadAsync<DbCommandCatalog>(_paths.DbCommandsFilePath, cancellationToken)
                .ConfigureAwait(false);
            catalog.Normalize();
            if (catalog.MergeMissingDiscoveryTemplates())
            {
                try
                {
                    await JsonFileStore.WriteAtomicAsync(_paths.DbCommandsFilePath, catalog, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    await _logger.LogWarningAsync(
                            "Os comandos de descoberta foram completados na memória, mas db_commands.json não pôde ser atualizado: " + exception.Message,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            var errors = catalog.Validate();
            if (errors.Count > 0)
                throw new ConfigurationException(string.Join(Environment.NewLine, errors));

            return catalog;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task WriteDefaultAsync(CancellationToken cancellationToken)
    {
        var catalog = DbCommandCatalog.CreateDefault();
        await JsonFileStore.WriteAtomicAsync(_paths.DbCommandsFilePath, catalog, cancellationToken).ConfigureAwait(false);
        await _logger.LogInformationAsync(
                $"Modelos de banco criados em '{_paths.DbCommandsFilePath}'.",
                cancellationToken)
            .ConfigureAwait(false);
    }
}
