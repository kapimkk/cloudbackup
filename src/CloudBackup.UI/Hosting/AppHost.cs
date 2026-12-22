using CloudBackup.Infrastructure.Updates;
using CloudBackup.Application.Orchestration;
using CloudBackup.Application.UseCases;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Dispatch;
using CloudBackup.Infrastructure.Backup;
using CloudBackup.Infrastructure.Compression;
using CloudBackup.Infrastructure.Configuration;
using CloudBackup.Infrastructure.Database;
using CloudBackup.Infrastructure.Dispatch;
using CloudBackup.Infrastructure.GoogleDrive;
using CloudBackup.Infrastructure.Cleanup;
using CloudBackup.Infrastructure.Logging;
using CloudBackup.Infrastructure.Monitoring;
using CloudBackup.Infrastructure.Notifications;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.Infrastructure.Security;
using CloudBackup.Infrastructure.Processes;
using CloudBackup.Infrastructure.Scheduling;
using CloudBackup.UI.Services;
using CloudBackup.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace CloudBackup.UI.Hosting;

/// <summary>
/// Contêiner compartilhado pelo modo gráfico e pelo modo headless.
/// </summary>
internal static class AppHost
{
    private static ServiceProvider? _services;

    /// <summary>Estado de preparação dos arquivos portáteis.</summary>
    public static StartupState Startup { get; } = new();

    /// <summary>Provedor já configurado.</summary>
    public static IServiceProvider Services =>
        _services ?? throw new InvalidOperationException("O contêiner de DI ainda não foi configurado.");

    /// <summary>
    /// Registra os mesmos serviços nos dois modos.
    /// O console só entra no modo headless, para a interface não depender de um terminal.
    /// </summary>
    public static void Configure(bool includeConsoleLogger)
    {
        var services = new ServiceCollection();
        services.AddSingleton(Startup);
        services.AddSingleton<PortablePaths>();
        services.AddSingleton<IMachineKeyStore>(new MachineKeyStore());
        services.AddSingleton(provider => new SecretVault(
            provider.GetRequiredService<PortablePaths>().CredentialsDirectory,
            provider.GetRequiredService<IMachineKeyStore>()));
        services.AddSingleton<IScheduledRunJournal, ScheduledRunJournal>();
        services.AddSingleton<IInstallationIdentity>(_ => new InstallationIdentity());
        services.AddSingleton<IBackupHistoryStore, BackupHistoryStore>();
        services.AddSingleton<UploadSessionStore>();
        services.AddSingleton<IArchiveProtector, ArchiveProtector>();
        services.AddSingleton<ZipPasswordBook>();
        services.AddSingleton<MachineMonitor>();
        services.AddSingleton<FileLoggerService>();

        if (includeConsoleLogger)
        {
            services.AddSingleton<ConsoleLoggerService>();
            services.AddSingleton<ILoggerService>(provider => new CompositeLoggerService(
                provider.GetRequiredService<FileLoggerService>(),
                provider.GetRequiredService<ConsoleLoggerService>()));
        }
        else
        {
            services.AddSingleton<ILoggerService>(provider => provider.GetRequiredService<FileLoggerService>());
        }

        services.AddSingleton<IRuntimeContext>(new RuntimeContext(allowInteractiveAuthorization: !includeConsoleLogger));
        services.AddSingleton<IConfigService, JsonConfigService>();
        services.AddSingleton<IDbCommandTemplateProvider, JsonDbCommandProvider>();
        services.AddSingleton<IBackupWorkspace, PortableBackupWorkspace>();
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<ITaskSchedulerService>(provider => TaskSchedulerServiceFactory.Create(
            provider.GetRequiredService<IProcessRunner>(),
            provider.GetRequiredService<PortablePaths>(),
            provider.GetRequiredService<ILoggerService>()));
        services.AddSingleton<ICompressionService, CompressionService>();
        services.AddSingleton<ILogCleanupScheduler>(provider => new LogCleanupScheduler(TaskSchedulerServiceFactory.Create(
            provider.GetRequiredService<IProcessRunner>(),
            provider.GetRequiredService<PortablePaths>(),
            provider.GetRequiredService<ILoggerService>(),
            ScheduleProfile.LogCleanup)));
        services.AddSingleton<LogCleanupService>();
        services.AddSingleton(provider => new UpdateService(
            provider.GetRequiredService<PortablePaths>(),
            provider.GetRequiredService<ILoggerService>()));
        services.AddSingleton<SystemNotifier>();
        services.AddSingleton<IDatabaseDiscoveryService, DatabaseDiscoveryService>();
        services.AddSingleton<IDatabaseRestoreService, PostgresRestoreService>();
        services.AddSingleton<IDriveDeskService, DriveDeskService>();
        services.AddSingleton<OAuthBrowserChoice>();
        services.AddSingleton<IGoogleDriveAuthProvider, GoogleDriveAuthProvider>();
        services.AddSingleton<GoogleDriveStorageService>();
        services.AddSingleton<ICloudStorageService>(provider => provider.GetRequiredService<GoogleDriveStorageService>());
        services.AddSingleton<IDriveRestoreService>(provider => provider.GetRequiredService<GoogleDriveStorageService>());
        services.AddSingleton<IInterruptedUploadService>(provider => provider.GetRequiredService<GoogleDriveStorageService>());
        services.AddSingleton<IDriveUploadFolderService>(provider => provider.GetRequiredService<GoogleDriveStorageService>());
        services.AddSingleton<IBackupStrategy, FilesBackupStrategy>();
        services.AddSingleton<IBackupStrategy, DatabaseBackupStrategy>();
        services.AddSingleton<IBackupOrchestrator, BackupOrchestrator>();
        services.AddSingleton<ILoadConfigurationUseCase, LoadConfigurationUseCase>();
        services.AddSingleton<ISaveConfigurationUseCase, SaveConfigurationUseCase>();
        services.AddSingleton<ILoadDbCommandTemplatesUseCase, LoadDbCommandTemplatesUseCase>();

        if (!includeConsoleLogger)
        {
            services.AddSingleton<UiActivity>();
            services.AddSingleton<IDesktopInteraction, AvaloniaDesktopInteraction>();
            services.AddSingleton<VaultDialogs>();
            services.AddSingleton<IVaultDialogs>(provider => provider.GetRequiredService<VaultDialogs>());
            services.AddSingleton<ConfigSectionStore>();
            services.AddSingleton<EngineCatalog>();
            services.AddSingleton<LogsViewModel>();
            services.AddSingleton<BackupRunController>();
            services.AddSingleton<JobsViewModel>();
            services.AddSingleton<CommandTemplatesViewModel>();
            services.AddSingleton<SettingsViewModel>();
            services.AddSingleton<SendDeskViewModel>();
            services.AddSingleton<CloudConfigViewModel>();
            services.AddSingleton<SchedulerViewModel>();
            services.AddSingleton<HomeViewModel>();
            services.AddSingleton<HelpViewModel>();
            services.AddSingleton<UpdateViewModel>();
            services.AddSingleton<RestoreViewModel>();
            services.AddSingleton<DbRestoreViewModel>();
            services.AddSingleton<MachinesViewModel>();
            services.AddSingleton<LogCleanupViewModel>();
            services.AddSingleton<MainWindowViewModel>();
        }

        _services = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });

        // O cofre é do processo: arquivos protegidos são lidos por ele em qualquer serviço.
        // Neste computador já desbloqueado, abre sem pedir a senha mestra.
        var vault = _services.GetRequiredService<SecretVault>();
        SecretVault.Current = vault;
        try
        {
            vault.TryUnlockFromMachine();
        }
        catch (CloudBackup.Domain.Exceptions.BackupExecutionException)
        {
            // cofre.json danificado: a janela mostra o problema na tela de desbloqueio.
        }
    }

    /// <summary>
    /// Garante config.json e db_commands.json na pasta do executável.
    /// </summary>
    public static async Task EnsurePortableFilesAsync(CancellationToken cancellationToken)
    {
        await Services.GetRequiredService<IConfigService>().EnsureDefaultAsync(cancellationToken);
        await Services.GetRequiredService<IDbCommandTemplateProvider>().EnsureDefaultAsync(cancellationToken);
    }

    /// <summary>Descarta o contêiner e o logger de arquivo.</summary>
    public static async ValueTask DisposeAsync()
    {
        if (_services is null)
            return;

        await _services.DisposeAsync();
        _services = null;
    }
}
