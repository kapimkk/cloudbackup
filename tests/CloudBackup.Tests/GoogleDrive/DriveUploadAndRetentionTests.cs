using System.Net;
using System.Security.Cryptography;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Infrastructure.GoogleDrive;
using CloudBackup.Tests.Support;
using CloudBackup.UI.Services;

namespace CloudBackup.Tests.GoogleDrive;

public sealed class DriveUploadAndRetentionTests : TempWorkspace
{
    private const int Chunk = GoogleDriveStorageService.UploadChunkSize;
    private readonly FakeDrive _drive = new();
    private readonly RecordingLogger _logger = new();
    private readonly InMemoryConfigService _config = FakeDrive.Config();
    private readonly BackupJob _job = new() { Id = "job", Name = "Vendas", RetentionCount = 1 };

    private (string Path, byte[] Bytes) BigFile()
    {
        var bytes = RandomNumberGenerator.GetBytes(Chunk * 2 + 12345);
        Directory.CreateDirectory(Paths.StagingDirectory);
        var path = Path.Combine(Paths.StagingDirectory, "Vendas_1.zip");
        File.WriteAllBytes(path, bytes);
        return (path, bytes);
    }

    private async Task<(string Path, byte[] Bytes)> InterruptAfterFirstChunk()
    {
        var file = BigFile();
        using var power = new CancellationTokenSource();
        _drive.AfterChunk = _ =>
        {
            power.Cancel();
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _drive.Service(_config, _logger, Paths).UploadAsync(file.Path, _job, power.Token));
        _drive.AfterChunk = null;
        return file;
    }

    [Fact]
    public async Task Another_run_continues_the_upload_from_where_it_stopped()
    {
        var (path, bytes) = await InterruptAfterFirstChunk();
        _config.Config.BackupJobs = [_job];

        Assert.Equal(1, await _drive.Service(_config, _logger, Paths).ResumeInterruptedAsync());

        Assert.Equal(1, _drive.SessionsOpened);
        Assert.Equal(bytes.Length, _drive.BytesReceived);
        Assert.Equal(bytes, _drive.Uploaded);
        Assert.False(File.Exists(path));
        Assert.Empty(await new UploadSessionStore(Paths).ReadAsync());
    }

    [Fact]
    public async Task Expired_session_or_changed_file_starts_a_new_upload()
    {
        var (path, bytes) = await InterruptAfterFirstChunk();
        _drive.ExpireSessions();
        await _drive.Service(_config, _logger, Paths).UploadAsync(path, _job);
        Assert.Equal(2, _drive.SessionsOpened);
        Assert.Equal(bytes, _drive.Uploaded);

        (path, _) = await InterruptAfterFirstChunk();
        var changed = File.ReadAllBytes(path);
        changed[0] ^= 1;
        File.WriteAllBytes(path, changed);
        await _drive.Service(_config, _logger, Paths).UploadAsync(path, _job);
        Assert.Equal(4, _drive.SessionsOpened);
        Assert.Equal(changed, _drive.Uploaded);
    }

    [Fact]
    public async Task Connection_drop_in_the_middle_does_not_send_the_same_bytes_again()
    {
        var (path, bytes) = BigFile();
        _drive.AfterChunk = chunk => chunk == 1 ? throw new HttpRequestException("rede caiu") : null;

        await _drive.Service(_config, _logger, Paths).UploadAsync(path, _job);

        Assert.Equal(bytes, _drive.Uploaded);
        Assert.Equal(bytes.Length, _drive.BytesReceived);
        Assert.Equal(1, _drive.SessionsOpened);
        Assert.Contains("\"CloudBackupInstall\":\"esta\"", _drive.LastMetadata, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Session_address_outside_google_is_never_used()
    {
        var store = new UploadSessionStore(Paths);
        var session = new UploadSession { LocalFile = "a", Length = 1, Md5 = "m", TargetFolderId = "p", StartedAt = DateTimeOffset.Now };
        foreach (var address in new[] { "https://exemplo.com/x", "http://www.googleapis.com/x", "https://googleapis.com.exemplo.com/x" })
        {
            session.SessionUri = address;
            await store.SaveAsync(session);
            Assert.Null(await store.FindAsync("a", 1, "m", "p", default));
        }

        session.SessionUri = "https://www.googleapis.com/x";
        await store.SaveAsync(session);
        Assert.NotNull(await store.FindAsync("a", 1, "m", "p", default));
        Assert.Null(await store.FindAsync("a", 1, "m", "outra-pasta", default));
    }

    [Fact]
    public async Task Retention_never_deletes_backups_of_a_computer_with_the_same_name()
    {
        var now = DateTimeOffset.Now;
        var name = Environment.MachineName;
        _drive.Files.AddRange(
        [
            FakeDrive.File("meu-novo", "Vendas_4.zip", now, "esta", name),
            FakeDrive.File("dele-novo", "Vendas_4.zip", now.AddHours(-1), "outra", name),
            FakeDrive.File("meu-velho", "Vendas_3.zip", now.AddDays(-1), "esta", name),
            FakeDrive.File("dele-velho", "Vendas_3.zip", now.AddDays(-1), "outra", name),
            FakeDrive.File("sem-id", "Vendas_1.zip", now.AddDays(-9), null, name)
        ]);

        await _drive.Service(_config, _logger, Paths).ApplyRetentionPolicyAsync(_job);

        Assert.Equal(["meu-velho"], _drive.Deleted);
        Assert.Contains("mesmo nome", _logger.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Retention_alone_with_the_name_still_cleans_files_from_old_versions()
    {
        var now = DateTimeOffset.Now;
        _drive.Files.AddRange(
        [
            FakeDrive.File("novo", "Vendas_4.zip", now, "esta", Environment.MachineName),
            FakeDrive.File("antigo", "Vendas_1.zip", now.AddDays(-9), null, Environment.MachineName),
            FakeDrive.File("de-outro", "Vendas_1.zip", now.AddDays(-9), null, "OUTRO-PC")
        ]);

        await _drive.Service(_config, _logger, Paths).ApplyRetentionPolicyAsync(_job);

        Assert.Equal(["antigo"], _drive.Deleted);
    }

    [Fact]
    public async Task Download_is_verified_and_reused_and_bad_downloads_leave_nothing()
    {
        var bytes = RandomNumberGenerator.GetBytes(5000);
        _drive.Contents["f"] = bytes;
        var file = new RemoteBackupFile("f", "a.zip", bytes.Length, DateTimeOffset.Now, Convert.ToHexString(MD5.HashData(bytes)));
        var service = _drive.Service(_config, _logger, Paths);

        var (target, already) = await RemoteBackupDownloader.ChooseTargetAsync(file, Root);
        Assert.False(already);
        await service.DownloadAsync(file, target);
        Assert.Equal(bytes, File.ReadAllBytes(target));
        Assert.Equal((target, true), await RemoteBackupDownloader.ChooseTargetAsync(file, Root));

        var other = file with { Id = "g", Md5 = new string('0', 32) };
        _drive.Contents["g"] = bytes;
        var (second, _) = await RemoteBackupDownloader.ChooseTargetAsync(other, Root);
        Assert.NotEqual(target, second);
        await Assert.ThrowsAnyAsync<Exception>(() => service.DownloadAsync(other, second));
        Assert.False(File.Exists(second));
        Assert.False(File.Exists(second + ".part"));
    }
}
