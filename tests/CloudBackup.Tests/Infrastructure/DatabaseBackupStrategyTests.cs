using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Backups;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Database;
using CloudBackup.Domain.Enums;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Backup;
using CloudBackup.Tests.Support;

namespace CloudBackup.Tests.Infrastructure;

public sealed class DatabaseBackupStrategyTests : TempWorkspace
{
    [Fact]
    public async Task Postgres_password_goes_to_the_environment_and_not_the_arguments()
    {
        var runner = new RecordingProcessRunner();
        var logger = new RecordingLogger();
        var strategy = new DatabaseBackupStrategy(new InMemoryTemplateProvider(), runner, logger, new IdleDatabaseDiscovery(), new CloudBackup.Infrastructure.Compression.CompressionService(logger));
        var job = DatabaseJob("postgres", "S3nha-Super-Secreta");

        var dump = await strategy.PrepareSourceArtifactAsync(job, Path.Combine(Root, "work"));

        Assert.True(new FileInfo(dump).Length > 0);
        Assert.NotNull(runner.Last);
        Assert.Equal("pg_dump", runner.Last.FileName);
        Assert.DoesNotContain("S3nha-Super-Secreta", runner.Last.Arguments, StringComparison.Ordinal);
        Assert.Equal("S3nha-Super-Secreta", runner.Last.EnvironmentVariables["PGPASSWORD"]);
        Assert.Contains("-h localhost", runner.Last.Arguments, StringComparison.Ordinal);
        Assert.DoesNotContain("S3nha-Super-Secreta", logger.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Legacy_mysql_password_switch_is_removed_from_the_process_command()
    {
        var runner = new RecordingProcessRunner();
        var logger = new RecordingLogger();
        var template = new DbCommandTemplate
        {
            EngineKey = "mysql",
            CommandTemplate = "mysqldump -h {host} -P {port} -u {user} -p\"{password}\" {database} --result-file=\"{output}\"",
            DefaultExtension = ".sql",
            EnvironmentVariables = []
        };
        var strategy = new DatabaseBackupStrategy(new FixedTemplateProvider(template), runner, logger, new IdleDatabaseDiscovery(), new CloudBackup.Infrastructure.Compression.CompressionService(logger));

        await strategy.PrepareSourceArtifactAsync(DatabaseJob("mysql", "Segredo-Mysql"), Path.Combine(Root, "work"));

        Assert.NotNull(runner.Last);
        Assert.Equal("mysqldump", runner.Last.FileName);
        Assert.DoesNotContain("Segredo-Mysql", runner.Last.Arguments, StringComparison.Ordinal);
        Assert.DoesNotContain("-p\"", runner.Last.Arguments, StringComparison.Ordinal);
        Assert.Equal("Segredo-Mysql", runner.Last.EnvironmentVariables["MYSQL_PWD"]);
        Assert.DoesNotContain("Segredo-Mysql", logger.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Non_zero_exit_fails_without_keeping_the_password_in_the_message()
    {
        var runner = new RecordingProcessRunner { ExitCode = 3, WriteQuotedOutput = false };
        var strategy = new DatabaseBackupStrategy(new InMemoryTemplateProvider(), runner, new RecordingLogger(), new IdleDatabaseDiscovery(), new CloudBackup.Infrastructure.Compression.CompressionService(new RecordingLogger()));

        var exception = await Assert.ThrowsAsync<BackupExecutionException>(() =>
            strategy.PrepareSourceArtifactAsync(DatabaseJob("postgres", "segredo-codigo"), Path.Combine(Root, "work")));

        Assert.Contains("código 3", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("segredo-codigo", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Empty_dump_is_rejected()
    {
        var runner = new RecordingProcessRunner { OutputContent = string.Empty };
        var strategy = new DatabaseBackupStrategy(new InMemoryTemplateProvider(), runner, new RecordingLogger(), new IdleDatabaseDiscovery(), new CloudBackup.Infrastructure.Compression.CompressionService(new RecordingLogger()));

        var exception = await Assert.ThrowsAsync<BackupExecutionException>(() =>
            strategy.PrepareSourceArtifactAsync(DatabaseJob("postgres", "x"), Path.Combine(Root, "work")));

        Assert.Contains("vazio", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Several_databases_become_one_zip_and_a_failed_dump_is_named()
    {
        var runner = new RecordingProcessRunner();
        var strategy = new DatabaseBackupStrategy(
            new InMemoryTemplateProvider(),
            runner,
            new RecordingLogger(),
            new IdleDatabaseDiscovery(),
            new CloudBackup.Infrastructure.Compression.CompressionService(new RecordingLogger()));
        var job = DatabaseJob("postgres", "segredo");
        job.DatabaseConfig!.SelectedDatabases = ["loja", "erp"];
        job.DatabaseConfig.DatabaseName = "loja";
        job.CompressToZip = false;

        var artifact = await strategy.PrepareSourceArtifactAsync(job, Path.Combine(Root, "varios"));

        Assert.Equal(".zip", Path.GetExtension(artifact));
        using (var archive = System.IO.Compression.ZipFile.OpenRead(artifact))
        {
            Assert.Equal(2, archive.Entries.Count);
        }

        runner.ExitCode = 1;
        job.DatabaseConfig.SelectedDatabases = ["loja", "erp"];
        var failed = await Assert.ThrowsAsync<BackupExecutionException>(() =>
            strategy.PrepareSourceArtifactAsync(job, Path.Combine(Root, "falha")));

        Assert.Contains("erp", failed.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("segredo", failed.Message, StringComparison.Ordinal);
    }

    private static BackupJob DatabaseJob(string engine, string password)
    {
        return new BackupJob
        {
            Id = "db-1",
            Name = "Banco",
            IsEnabled = true,
            Type = BackupJobType.Database,
            CompressToZip = false,
            DatabaseConfig = new DatabaseConfig
            {
                EngineKey = engine,
                Host = "localhost",
                Port = 5432,
                DatabaseName = "exemplo",
                Username = "usuario",
                Password = password
            }
        };
    }

    private sealed class FixedTemplateProvider(DbCommandTemplate template) : IDbCommandTemplateProvider
    {
        public string CatalogFilePath => "db_commands.json";

        public Task EnsureDefaultAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<DbCommandTemplate>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<DbCommandTemplate>>([template]);

        public Task<DbCommandTemplate?> GetByEngineKeyAsync(string engineKey, CancellationToken cancellationToken = default)
            => Task.FromResult<DbCommandTemplate?>(
                string.Equals(engineKey, template.EngineKey, StringComparison.OrdinalIgnoreCase) ? template : null);

        public Task SaveAsync(IReadOnlyList<DbCommandTemplate> commands, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}
