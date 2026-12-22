using CloudBackup.Application.Orchestration;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
using CloudBackup.Infrastructure.Backup;
using CloudBackup.Infrastructure.Compression;
using CloudBackup.Infrastructure.Monitoring;
using CloudBackup.Tests.Support;
using CloudBackup.UI.ViewModels;

namespace CloudBackup.Tests.Orchestration;

public sealed class ProtectedBackupTests : TempWorkspace
{
    private readonly RecordingLogger _logger = new();
    private readonly RecordingCloudStorage _cloud = new();
    private readonly InMemoryConfigService _config = new();

    private BackupOrchestrator Create(IInterruptedUploadService? interrupted = null) => new(
        _config, new InMemoryTemplateProvider(), _logger, [new FilesBackupStrategy(_logger)], new CompressionService(_logger), _cloud,
        new PortableBackupWorkspace(Paths), new ArchiveProtector(_logger), new BackupHistoryStore(Paths), interrupted);

    private void Job(string password)
    {
        var source = Path.Combine(Root, "origem");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "a.txt"), "conteudo");
        _config.Config.BackupJobs =
        [
            new BackupJob { Id = "j", Name = "Docs", IsEnabled = true, Type = BackupJobType.FilesAndFolders, SourcePaths = [source], KeepLocalCopy = true, EncryptZip = true, ZipPassword = password }
        ];
    }

    [Fact]
    public async Task Backup_with_password_uploads_only_the_protected_zip_and_records_usage()
    {
        Job("frase longa 123");

        var result = await Create().RunAsync("j");

        Assert.True(result.Succeeded, result.Message);
        Assert.True(EncryptedZip.IsEncrypted(Assert.Single(_cloud.Uploads)));
        Assert.DoesNotContain("frase longa", _logger.AllText, StringComparison.Ordinal);
        var entry = Assert.Single(await new BackupHistoryStore(Paths).ReadAsync());
        Assert.True(entry is { Succeeded: true, Encrypted: true, SizeBytes: > 0 });
    }

    [Fact]
    public async Task Without_the_password_nothing_is_uploaded_nor_left_open()
    {
        Job(string.Empty);

        var result = await Create().RunAsync("j");

        Assert.False(result.Succeeded);
        Assert.Empty(_cloud.Uploads);
        Assert.Empty(Directory.GetFiles(Paths.StagingDirectory));
        Assert.False(Assert.Single(await new BackupHistoryStore(Paths).ReadAsync()).Succeeded);
    }

    [Fact]
    public async Task Failure_resuming_old_uploads_does_not_stop_the_backup()
    {
        Job("frase longa 123");
        Assert.True((await Create(new Broken()).RunAsync("j")).Succeeded);
    }

    [Fact]
    public void Editor_requires_a_good_repeated_password_and_keeps_it()
    {
        var item = new BackupJobItemViewModel { Id = "j", Name = "Docs", SelectedType = FieldOptions.JobTypes.First(type => type.Value == BackupJobType.FilesAndFolders), EncryptZip = true };
        item.AddPath(Root);
        item.ZipPassword = "frase longa 123";
        Assert.False(item.TryCreateDto(out _, out var error));
        Assert.Contains("diferentes", error, StringComparison.Ordinal);

        item.ZipPasswordConfirm = item.ZipPassword;
        Assert.True(item.TryCreateDto(out var dto, out error), error);
        Assert.True(dto.EncryptZip);
        Assert.Equal("frase longa 123", dto.ZipPassword);
    }

    private sealed class Broken : IInterruptedUploadService
    {
        public Task<int> ResumeInterruptedAsync(CancellationToken cancellationToken = default) => throw new IOException("sem rede");
    }
}
