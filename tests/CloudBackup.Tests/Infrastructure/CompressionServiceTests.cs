using System.IO.Compression;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Compression;
using CloudBackup.Tests.Support;

namespace CloudBackup.Tests.Infrastructure;

public sealed class CompressionServiceTests : TempWorkspace
{
    [Fact]
    public async Task Zips_files_and_directories_and_skips_an_exclusive_lock_on_windows()
    {
        var root = Path.Combine(Root, "dados");
        Directory.CreateDirectory(Path.Combine(root, "sub"));
        await File.WriteAllTextAsync(Path.Combine(root, "a.txt"), "aaa");
        await File.WriteAllTextAsync(Path.Combine(root, "sub", "b.txt"), "bbb");
        var loose = Path.Combine(Root, "solto.txt");
        await File.WriteAllTextAsync(loose, "ccc");
        var lockedPath = Path.Combine(root, "locked.txt");
        await File.WriteAllTextAsync(lockedPath, "lock");

        var zip = Path.Combine(Root, "out", "backup.zip");
        var logger = new RecordingLogger();
        var service = new CompressionService(logger);
        var progress = new List<double>();
        await using var locked = new FileStream(lockedPath, FileMode.Open, FileAccess.Read, FileShare.None);

        var result = await service.CompressAsync([root, loose], zip, new Progress<double>(progress.Add));

        Assert.Equal(Path.GetFullPath(zip), result);
        Assert.Equal(CompressionService.CopyBufferSize, 81920);
        Assert.Contains(progress, value => value >= 1);
        using var archive = ZipFile.OpenRead(result);
        var names = archive.Entries.Select(entry => entry.FullName.Replace('\\', '/')).ToList();
        Assert.Contains("dados/a.txt", names);
        Assert.Contains("dados/sub/b.txt", names);
        Assert.Contains("solto.txt", names);
        if (OperatingSystem.IsWindows())
        {
            Assert.DoesNotContain(names, name => name.EndsWith("locked.txt", StringComparison.Ordinal));
            Assert.Contains(logger.Warnings, warning => warning.Contains("locked.txt", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Fails_when_no_source_can_be_read()
    {
        var service = new CompressionService(new RecordingLogger());

        await Assert.ThrowsAsync<BackupExecutionException>(() =>
            service.CompressAsync([Path.Combine(Root, "ausente")], Path.Combine(Root, "vazio.zip")));
    }
}
