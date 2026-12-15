using CloudBackup.Application.Orchestration;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Backups;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Database;
using CloudBackup.Domain.Enums;
using CloudBackup.Infrastructure.Configuration;
using CloudBackup.Infrastructure.Logging;
using CloudBackup.Tests.Support;

namespace CloudBackup.Tests.Orchestration;

public sealed class BackupOrchestratorTests : TempWorkspace
{
    [Fact]
    public async Task Run_without_job_logs_the_trigger_and_skips_disabled_jobs()
    {
        var configService = new InMemoryConfigService();
        var database = configService.Config.BackupJobs[1].DatabaseConfig!;
        database.Password = "S3nha-Super-Secreta";
        database.Username = "conta-secreta-xyz";
        var logger = new RecordingLogger();
        var orchestrator = TestPipeline.Create(configService, logger, Paths);

        var result = await orchestrator.RunAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(0, result.JobsConsidered);
        Assert.Contains(logger.Information, line => line == BackupLogMessages.HeadlessTriggered);
        Assert.Contains(logger.Information, line => line.Contains("Exemplo - PostgreSQL", StringComparison.Ordinal));
        Assert.Contains(logger.Information, line => line.Contains("host=localhost", StringComparison.Ordinal));
        Assert.DoesNotContain("S3nha-Super-Secreta", logger.AllText, StringComparison.Ordinal);
        Assert.DoesNotContain("conta-secreta-xyz", logger.AllText, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(Root, "staging")) && Directory.EnumerateFiles(Path.Combine(Root, "staging")).Any());
    }

    [Fact]
    public async Task Explicit_disabled_job_still_creates_a_zip()
    {
        var source = Path.Combine(Root, "docs");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "nota.txt"), "conteúdo");
        var configService = new InMemoryConfigService();
        var job = configService.Config.BackupJobs[0];
        job.IsEnabled = false;
        job.KeepLocalCopy = true;
        job.SourcePaths = [source];
        var logger = new RecordingLogger();
        var orchestrator = TestPipeline.Create(configService, logger, Paths);

        var result = await orchestrator.RunAsync(job.Id);

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.JobsConsidered);
        Assert.Contains("Exemplo - arquivos locais", result.Message, StringComparison.Ordinal);
        var artifact = Assert.Single(result.Artifacts);
        Assert.True(artifact.Success);
        Assert.NotNull(artifact.FinalFilePath);
        Assert.True(File.Exists(artifact.FinalFilePath));
        Assert.EndsWith(".zip", artifact.FinalFilePath, StringComparison.OrdinalIgnoreCase);
        AssertNoLeftoverTemp();
    }

    [Fact]
    public async Task Missing_job_fails()
    {
        var logger = new RecordingLogger();
        var orchestrator = TestPipeline.Create(new InMemoryConfigService(), logger, Paths);

        var result = await orchestrator.RunAsync("nao-existe");

        Assert.False(result.Succeeded);
        Assert.Equal(0, result.JobsConsidered);
        Assert.Contains("nao-existe", result.Message, StringComparison.Ordinal);
        Assert.NotEmpty(logger.Errors);
    }

    [Fact]
    public async Task Enabled_file_job_is_zipped_and_uploaded_as_stub()
    {
        var source = Path.Combine(Root, "docs");
        Directory.CreateDirectory(Path.Combine(source, "nested"));
        await File.WriteAllTextAsync(Path.Combine(source, "nested", "a.txt"), "aaa");
        var configService = new InMemoryConfigService();
        configService.Config.BackupJobs[0].IsEnabled = true;
        configService.Config.BackupJobs[0].SourcePaths = [source];
        var logger = new RecordingLogger();
        var cloud = new RecordingCloudStorage();
        var orchestrator = TestPipeline.Create(configService, logger, Paths, cloudStorage: cloud);

        var result = await orchestrator.RunAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.JobsConsidered);
        var uploaded = Assert.Single(cloud.Uploads);
        Assert.False(File.Exists(uploaded));
        Assert.Equal(1, cloud.RetentionCalls);
        Assert.Contains(logger.Information, line => line.Contains("Cópia local removida", StringComparison.Ordinal));
        AssertNoLeftoverTemp();
    }

    [Fact]
    public async Task One_failing_job_does_not_stop_the_next()
    {
        var source = Path.Combine(Root, "ok");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "ok.txt"), "ok");
        var configService = new InMemoryConfigService();
        configService.Config.BackupJobs[0].IsEnabled = true;
        configService.Config.BackupJobs[0].SourcePaths = [Path.Combine(Root, "nao-existe")];
        configService.Config.BackupJobs[1].IsEnabled = true;
        configService.Config.BackupJobs[1].Type = CloudBackup.Domain.Enums.BackupJobType.FilesAndFolders;
        configService.Config.BackupJobs[1].DatabaseConfig = null;
        configService.Config.BackupJobs[1].KeepLocalCopy = true;
        configService.Config.BackupJobs[1].SourcePaths = [source];
        var logger = new RecordingLogger();
        var orchestrator = TestPipeline.Create(configService, logger, Paths);

        var result = await orchestrator.RunAsync();

        Assert.False(result.Succeeded);
        Assert.Equal(2, result.JobsConsidered);
        Assert.Equal(2, result.Artifacts.Count);
        Assert.False(result.Artifacts[0].Success);
        Assert.True(result.Artifacts[1].Success);
        Assert.NotNull(result.Artifacts[1].FinalFilePath);
        Assert.True(File.Exists(result.Artifacts[1].FinalFilePath));
        AssertNoLeftoverTemp();
    }

    [Fact]
    public async Task Real_files_are_read_end_to_end()
    {
        using var fileLogger = new FileLoggerService(Paths);
        var orchestrator = TestPipeline.Create(new JsonConfigService(Paths, fileLogger), fileLogger, Paths);

        var result = await orchestrator.RunAsync();
        var log = await File.ReadAllTextAsync(fileLogger.DailyLogFilePath);

        Assert.True(result.Succeeded);
        Assert.Contains(BackupLogMessages.HeadlessTriggered, log, StringComparison.Ordinal);
        Assert.Contains("Exemplo - arquivos locais", log, StringComparison.Ordinal);
        Assert.Contains("modelo=encontrado", log, StringComparison.Ordinal);
        Assert.Contains("postgres", log, StringComparison.Ordinal);
        Assert.DoesNotContain(DbCommandCatalog.PostgresCommand, log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancellation_removes_the_working_directory()
    {
        var source = Path.Combine(Root, "docs");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "a.txt"), "a");
        var config = new InMemoryConfigService();
        config.Config.BackupJobs[0].IsEnabled = true;
        config.Config.BackupJobs[0].SourcePaths = [source];
        var strategy = new HoldingStrategy();
        var orchestrator = TestPipeline.Create(
            config,
            new RecordingLogger(),
            Paths,
            strategies: [strategy]);
        using var cancellation = new CancellationTokenSource();
        var run = orchestrator.RunAsync(null, cancellation.Token);

        await strategy.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        AssertNoLeftoverTemp();
    }

    [Fact]
    public async Task Upload_failure_keeps_the_local_artifact()
    {
        var source = Path.Combine(Root, "docs");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "a.txt"), "a");
        var config = new InMemoryConfigService();
        config.Config.BackupJobs[0].IsEnabled = true;
        config.Config.BackupJobs[0].SourcePaths = [source];
        var cloud = new RecordingCloudStorage { UploadError = new InvalidOperationException("rede indisponível") };
        var orchestrator = TestPipeline.Create(config, new RecordingLogger(), Paths, cloudStorage: cloud);

        var result = await orchestrator.RunAsync();

        Assert.False(result.Succeeded);
        Assert.Equal(0, cloud.RetentionCalls);
        var zip = Assert.Single(Directory.GetFiles(Path.Combine(Root, "staging"), "*.zip"));
        Assert.True(new FileInfo(zip).Length > 0);
    }

    [Fact]
    public async Task Retention_failure_does_not_fail_a_completed_upload()
    {
        var source = Path.Combine(Root, "docs");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "a.txt"), "a");
        var config = new InMemoryConfigService();
        config.Config.BackupJobs[0].IsEnabled = true;
        config.Config.BackupJobs[0].SourcePaths = [source];
        var logger = new RecordingLogger();
        var cloud = new RecordingCloudStorage { RetentionError = new InvalidOperationException("falha de retenção") };
        var orchestrator = TestPipeline.Create(config, logger, Paths, cloudStorage: cloud);

        var result = await orchestrator.RunAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(1, cloud.RetentionCalls);
        Assert.Contains(logger.Warnings, warning => warning.Contains("retenção no Drive falhou", StringComparison.Ordinal));
        Assert.False(File.Exists(cloud.Uploads[0]));
    }

    private void AssertNoLeftoverTemp()
    {
        var temp = Path.Combine(Root, "temp");
        if (!Directory.Exists(temp))
            return;

        Assert.Empty(Directory.EnumerateFileSystemEntries(temp));
    }

    private sealed class HoldingStrategy : IBackupStrategy
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public BackupJobType SupportedType => BackupJobType.FilesAndFolders;

        public async Task<PreparedArtifact> PrepareSourceArtifactAsync(
            BackupJob job,
            string workingDirectory,
            CancellationToken cancellationToken = default)
        {
            await File.WriteAllTextAsync(Path.Combine(workingDirectory, "marker.txt"), "x", cancellationToken);
            Started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return PreparedArtifact.Ready(workingDirectory);
        }
    }
}
