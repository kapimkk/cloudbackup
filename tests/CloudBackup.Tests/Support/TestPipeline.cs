using CloudBackup.Application.Orchestration;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Infrastructure.Backup;
using CloudBackup.Infrastructure.Compression;
using CloudBackup.Infrastructure.Logging;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.Infrastructure.Processes;

namespace CloudBackup.Tests.Support;

internal static class TestPipeline
{
    public static BackupOrchestrator Create(
        IConfigService config,
        ILoggerService logger,
        PortablePaths paths,
        IProcessRunner? processRunner = null,
        IEnumerable<IBackupStrategy>? strategies = null,
        ICloudStorageService? cloudStorage = null)
    {
        var templates = new InMemoryTemplateProvider();
        var runner = processRunner ?? new ProcessRunner(logger);
        var selectedStrategies = strategies ??
        [
            new FilesBackupStrategy(logger),
            new DatabaseBackupStrategy(templates, runner, logger, new IdleDatabaseDiscovery(), new CompressionService(logger))
        ];

        return new BackupOrchestrator(
            config,
            templates,
            logger,
            selectedStrategies,
            new CompressionService(logger),
            cloudStorage ?? new RecordingCloudStorage(),
            new PortableBackupWorkspace(paths));
    }
}
