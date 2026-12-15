using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.Infrastructure.Serialization;

namespace CloudBackup.Infrastructure.Configuration;

/// <summary>
/// Persiste <see cref="AppConfig"/> em config.json, na pasta do executável.
/// </summary>
public sealed class JsonConfigService : IConfigService
{
    private readonly PortablePaths _paths;
    private readonly ILoggerService _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Cria o serviço de configuração.</summary>
    public JsonConfigService(PortablePaths paths, ILoggerService logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(logger);
        _paths = paths;
        _logger = logger;
    }

    /// <inheritdoc />
    public string ConfigFilePath => _paths.ConfigFilePath;

    /// <inheritdoc />
    public async Task EnsureDefaultAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (File.Exists(_paths.ConfigFilePath))
                return;

            await WriteDefaultAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<AppConfig> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_paths.ConfigFilePath))
                await WriteDefaultAsync(cancellationToken).ConfigureAwait(false);

            var config = await JsonFileStore.ReadAsync<AppConfig>(_paths.ConfigFilePath, cancellationToken)
                .ConfigureAwait(false);
            config.Normalize();

            if (config.SchemaVersion > AppConfig.CurrentSchemaVersion)
            {
                throw new ConfigurationException(
                    $"O arquivo '{_paths.ConfigFilePath}' usa a versão de esquema {config.SchemaVersion}, mas esta aplicação entende até a versão {AppConfig.CurrentSchemaVersion}. O arquivo não foi alterado.");
            }

            return config;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task SaveAsync(AppConfig config, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.Normalize();
        config.SchemaVersion = AppConfig.CurrentSchemaVersion;

        var errors = config.Validate();
        if (errors.Count > 0)
            throw new ConfigurationException(string.Join(Environment.NewLine, errors));

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await JsonFileStore.WriteAtomicAsync(_paths.ConfigFilePath, config, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task WriteDefaultAsync(CancellationToken cancellationToken)
    {
        await JsonFileStore.WriteAtomicAsync(_paths.ConfigFilePath, AppConfig.CreateDefault(), cancellationToken)
            .ConfigureAwait(false);
        await _logger.LogInformationAsync(
                $"Arquivo de configuração criado em '{_paths.ConfigFilePath}'.",
                cancellationToken)
            .ConfigureAwait(false);
    }
}
