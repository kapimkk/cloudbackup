using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.Infrastructure.Security;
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
            var stored = CaptureSecrets(config);
            var unreadable = UnprotectPasswords(config, Folder);
            if (unreadable > 0)
            {
                await _logger.LogWarningAsync(
                        $"{unreadable} senha(s) do config.json foram cifradas em outro usuário ou computador e não puderam ser abertas. Digite-as de novo na tela.",
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (config.SchemaVersion > AppConfig.CurrentSchemaVersion)
            {
                throw new ConfigurationException(
                    $"O arquivo '{_paths.ConfigFilePath}' usa a versão de esquema {config.SchemaVersion}, mas esta aplicação entende até a versão {AppConfig.CurrentSchemaVersion}. O arquivo não foi alterado.");
            }

            // Senhas cifradas só para este Windows e a pasta configurada para ser levada: regrava com a
            // chave da pasta enquanto ainda dá para abri-las aqui, para o próximo computador abrir também.
            if (unreadable == 0 && NeedsFolderMigration(config, stored))
            {
                try
                {
                    await WriteProtectedAsync(config, cancellationToken).ConfigureAwait(false);
                    await _logger.LogInformationAsync("Senhas do config.json regravadas com a chave da pasta: agora abrem em qualquer computador.", cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    await _logger.LogWarningAsync("Não foi possível regravar as senhas com a chave da pasta: " + exception.Message, cancellationToken)
                        .ConfigureAwait(false);
                }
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
            await WriteProtectedAsync(config, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private FolderSecretProtector Folder => new(_paths.PasswordKeyFilePath);

    private async Task WriteProtectedAsync(AppConfig config, CancellationToken cancellationToken)
    {
        var plain = CaptureSecrets(config);
        try
        {
            if (config.Workspace.ProtectPasswords)
            {
                if (config.Workspace.PasswordsTravelWithFolder)
                    ApplySecrets(config, plain.Select(Folder.Protect).ToList());
                else if (SecretProtector.IsSupported)
                    ApplySecrets(config, plain.Select(SecretProtector.Protect).ToList());
            }

            await JsonFileStore.WriteAtomicAsync(_paths.ConfigFilePath, config, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ApplySecrets(config, plain);
        }
    }

    private static bool NeedsFolderMigration(AppConfig config, IReadOnlyList<string> stored) =>
        config.Workspace.ProtectPasswords
        && config.Workspace.PasswordsTravelWithFolder
        && stored.Any(SecretProtector.IsProtected);

    /// <summary>Decifra as senhas no lugar e conta as que não abriram.</summary>
    public static int UnprotectPasswords(AppConfig config, FolderSecretProtector? folder = null)
    {
        var failures = 0;
        var values = CaptureSecrets(config)
            .Select(value =>
            {
                if (FolderSecretProtector.IsProtected(value))
                {
                    if (folder is not null && folder.TryUnprotect(value, out var opened))
                        return opened;

                    failures++;
                    return string.Empty;
                }

                if (SecretProtector.TryUnprotect(value, out var plain))
                    return plain;

                failures++;
                return string.Empty;
            })
            .ToList();
        ApplySecrets(config, values);
        return failures;
    }

    private static List<string> CaptureSecrets(AppConfig config)
    {
        var values = new List<string> { config.Workspace?.PostgresPassword ?? string.Empty };
        foreach (var job in config.BackupJobs ?? [])
            values.Add(job.DatabaseConfig?.Password ?? string.Empty);
        return values;
    }

    private static void ApplySecrets(AppConfig config, IReadOnlyList<string> values)
    {
        if (config.Workspace is not null)
            config.Workspace.PostgresPassword = values[0];

        var index = 1;
        foreach (var job in config.BackupJobs ?? [])
        {
            if (job.DatabaseConfig is not null)
                job.DatabaseConfig.Password = values[index];
            index++;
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
