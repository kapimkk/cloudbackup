using CloudBackup.Domain.Configuration;
using CloudBackup.Infrastructure.Configuration;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.Infrastructure.Security;
using CloudBackup.Tests.Support;

namespace CloudBackup.Tests.Infrastructure;

public sealed class PortablePasswordsTests : TempWorkspace
{
    private static AppConfig WithPassword(string password)
    {
        var config = AppConfig.CreateDefault();
        config.BackupJobs[1].DatabaseConfig!.Password = password;
        config.Workspace.PostgresPassword = "local-" + password;
        return config;
    }

    private static void CopyFolder(string source, string target)
    {
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, overwrite: true);
        }
    }

    [Fact]
    public async Task Passwords_open_after_the_folder_is_moved_to_another_place()
    {
        await new JsonConfigService(Paths, new RecordingLogger()).SaveAsync(WithPassword("s3nha"));
        var text = await File.ReadAllTextAsync(Paths.ConfigFilePath);
        Assert.DoesNotContain("s3nha", text, StringComparison.Ordinal);
        Assert.Contains(FolderSecretProtector.Prefix, text, StringComparison.Ordinal);
        Assert.True(File.Exists(Paths.PasswordKeyFilePath));

        var moved = Path.Combine(Path.GetTempPath(), "cb-movida-" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyFolder(Paths.RootDirectory, moved);
            var loaded = await new JsonConfigService(new PortablePaths(moved), new RecordingLogger()).LoadAsync();

            Assert.Equal("s3nha", loaded.BackupJobs[1].DatabaseConfig!.Password);
            Assert.Equal("local-s3nha", loaded.Workspace.PostgresPassword);
        }
        finally
        {
            Directory.Delete(moved, recursive: true);
        }
    }

    [Fact]
    public async Task Missing_folder_key_is_reported_instead_of_using_a_wrong_password()
    {
        await new JsonConfigService(Paths, new RecordingLogger()).SaveAsync(WithPassword("s3nha"));
        File.Delete(Paths.PasswordKeyFilePath);
        var logger = new RecordingLogger();

        var loaded = await new JsonConfigService(Paths, logger).LoadAsync();

        Assert.Equal(string.Empty, loaded.BackupJobs[1].DatabaseConfig!.Password);
        Assert.Contains(logger.Warnings, entry => entry.Contains("não puderam ser abertas", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Passwords_locked_to_this_windows_are_rewritten_with_the_folder_key()
    {
        if (!SecretProtector.IsSupported)
            return;
        var service = new JsonConfigService(Paths, new RecordingLogger());
        var locked = WithPassword("antiga");
        locked.Workspace.PasswordsTravelWithFolder = false;
        await service.SaveAsync(locked);
        Assert.Contains(SecretProtector.Prefix, await File.ReadAllTextAsync(Paths.ConfigFilePath), StringComparison.Ordinal);

        var text = (await File.ReadAllTextAsync(Paths.ConfigFilePath))
            .Replace("\"passwordsTravelWithFolder\": false", "\"passwordsTravelWithFolder\": true", StringComparison.Ordinal);
        await File.WriteAllTextAsync(Paths.ConfigFilePath, text);

        var loaded = await service.LoadAsync();

        Assert.Equal("antiga", loaded.BackupJobs[1].DatabaseConfig!.Password);
        var after = await File.ReadAllTextAsync(Paths.ConfigFilePath);
        Assert.DoesNotContain(SecretProtector.Prefix, after, StringComparison.Ordinal);
        Assert.Contains(FolderSecretProtector.Prefix, after, StringComparison.Ordinal);
    }

    [Fact]
    public void Folder_key_round_trips_and_rejects_another_key()
    {
        var protector = new FolderSecretProtector(Path.Combine(Paths.RootDirectory, "credentials", "senhas.key"));
        var stored = protector.Protect("çãõ senha");

        Assert.True(protector.TryUnprotect(stored, out var plain));
        Assert.Equal("çãõ senha", plain);
        Assert.Equal(string.Empty, protector.Protect(string.Empty));

        var other = new FolderSecretProtector(Path.Combine(Paths.RootDirectory, "outra.key"));
        other.Protect("x");
        Assert.False(other.TryUnprotect(stored, out _));
    }
}
