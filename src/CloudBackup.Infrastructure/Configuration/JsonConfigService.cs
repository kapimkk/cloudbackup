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
    private readonly SecretVault? _vault;

    /// <summary>Cria o serviço de configuração. Sem cofre informado, usa o cofre do processo.</summary>
    public JsonConfigService(PortablePaths paths, ILoggerService logger, SecretVault? vault = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(logger);
        _paths = paths;
        _logger = logger;
        _vault = vault;
    }

    private SecretVault? Vault => _vault ?? SecretVault.Current;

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
            var vault = Vault;
            var unreadable = UnprotectPasswords(config, Folder, vault);
            if (unreadable > 0)
            {
                await _logger.LogWarningAsync(
                        $"{unreadable} senha(s) do config.json não puderam ser abertas (cofre trancado, ou cifradas em outro usuário ou computador). Abra o programa, digite a senha mestra e, se continuar, digite as senhas de novo na tela.",
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (config.SchemaVersion > AppConfig.CurrentSchemaVersion)
            {
                throw new ConfigurationException(
                    $"O arquivo '{_paths.ConfigFilePath}' usa a versão de esquema {config.SchemaVersion}, mas esta aplicação entende até a versão {AppConfig.CurrentSchemaVersion}. O arquivo não foi alterado.");
            }

            // Cofre aberto: toda senha que ainda não está no cofre (texto, DPAPI ou chave da pasta) é regravada
            // nele. Sem cofre, senhas presas a este Windows passam para a chave da pasta, para a pasta ser portátil.
            var toVault = vault is { IsUnlocked: true } && stored.Any(value => value.Length > 0 && !value.StartsWith(SecretVault.TextPrefix, StringComparison.Ordinal));
            if (unreadable == 0 && (toVault || (vault is not { Exists: true } && NeedsFolderMigration(config, stored))))
            {
                try
                {
                    await WriteProtectedAsync(config, cancellationToken).ConfigureAwait(false);
                    await _logger.LogInformationAsync(
                            toVault
                                ? "Senhas do config.json cifradas no cofre (AES-256-GCM)."
                                : "Senhas do config.json regravadas com a chave da pasta: agora abrem em qualquer computador.",
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    await _logger.LogWarningAsync("Não foi possível regravar as senhas com a chave da pasta: " + exception.Message, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            // A chave antiga das senhas (senhas.key) só é apagada quando nenhuma senha depende mais dela.
            if (vault is { IsUnlocked: true } && unreadable == 0 && File.Exists(_paths.PasswordKeyFilePath))
            {
                var onDisk = CaptureSecrets(await JsonFileStore.ReadAsync<AppConfig>(_paths.ConfigFilePath, cancellationToken).ConfigureAwait(false));
                if (!onDisk.Any(FolderSecretProtector.IsProtected))
                    File.Delete(_paths.PasswordKeyFilePath);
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
        var vault = Vault;
        if (vault is { Exists: true, IsUnlocked: false })
        {
            // Com o cofre trancado as senhas não foram abertas: gravar agora apagaria as senhas guardadas.
            throw new ConfigurationException(
                "O cofre está trancado: abra o CloudBackup e digite a senha mestra antes de alterar a configuração.");
        }

        var plain = CaptureSecrets(config);
        try
        {
            if (vault is { IsUnlocked: true })
            {
                ApplySecrets(config, plain.Select(vault.ProtectText).ToList());
            }
            else if (config.Workspace.ProtectPasswords)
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
    public static int UnprotectPasswords(AppConfig config, FolderSecretProtector? folder = null, SecretVault? vault = null)
    {
        var failures = 0;
        var values = CaptureSecrets(config)
            .Select(value =>
            {
                if (value.StartsWith(SecretVault.TextPrefix, StringComparison.Ordinal))
                {
                    if (vault is not null && vault.TryUnprotectText(value, out var fromVault))
                        return fromVault;

                    failures++;
                    return string.Empty;
                }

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
        {
            values.Add(job.DatabaseConfig?.Password ?? string.Empty);
            values.Add(job.ZipPassword ?? string.Empty);
        }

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
            job.ZipPassword = values[index + 1];
            index += 2;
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
