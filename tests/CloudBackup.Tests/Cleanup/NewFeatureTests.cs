using System.IO.Compression;
using CloudBackup.Application.Cli;
using CloudBackup.Domain.Configuration;
using CloudBackup.Infrastructure.Cleanup;
using CloudBackup.Infrastructure.Configuration;
using CloudBackup.Infrastructure.GoogleDrive;
using CloudBackup.Infrastructure.Notifications;
using CloudBackup.Infrastructure.Scheduling;
using CloudBackup.Infrastructure.Security;
using CloudBackup.Tests.Support;
using CloudBackup.UI.ViewModels;

namespace CloudBackup.Tests.Cleanup;

public sealed class NewFeatureTests : TempWorkspace
{
    private string LogFolder => Path.Combine(Paths.RootDirectory, "app-logs");

    private void Touch(string relative, int ageDays)
    {
        var path = Path.Combine(LogFolder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-ageDays));
    }

    private LogCleanupRule Rule(params string[] formats) => new()
    {
        Name = "teste",
        FolderPath = LogFolder,
        Extensions = formats.ToList(),
        OlderThanDays = 10,
        IncludeSubfolders = true
    };

    [Fact]
    public void Preview_finds_only_old_files_of_the_chosen_formats()
    {
        Touch("velho.log", 30);
        Touch("novo.log", 1);
        Touch("velho.txt", 30);
        Touch("sub/rotacionado.log.3", 40);
        var service = new LogCleanupService(new InMemoryConfigService(), new RecordingLogger());

        var result = service.Preview(Rule(".log", "*.log.*"));

        Assert.Null(result.Error);
        Assert.Equal(2, result.Files);
        Assert.DoesNotContain(result.Candidates, file => file.Path.EndsWith("novo.log", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Candidates, file => file.Path.EndsWith(".txt", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Clean_deletes_and_keeps_recent_files()
    {
        Touch("velho.log", 30);
        Touch("novo.log", 1);
        var service = new LogCleanupService(new InMemoryConfigService(), new RecordingLogger());

        var result = await service.CleanAsync(Rule("log"));

        Assert.Equal(1, result.Files);
        Assert.False(File.Exists(Path.Combine(LogFolder, "velho.log")));
        Assert.True(File.Exists(Path.Combine(LogFolder, "novo.log")));
    }

    [Fact]
    public void Disk_root_and_wildcard_everything_are_refused()
    {
        var root = Path.GetPathRoot(Paths.RootDirectory)!;
        var service = new LogCleanupService(new InMemoryConfigService(), new RecordingLogger());

        var atRoot = service.Preview(new LogCleanupRule { Name = "raiz", FolderPath = root, Extensions = [".log"], OlderThanDays = 10 });
        var everything = service.Preview(Rule("*.*"));

        Assert.NotNull(atRoot.Error);
        Assert.NotNull(everything.Error);
    }

    [Theory]
    [InlineData("log", ".log")]
    [InlineData("*.LOG", ".log")]
    [InlineData("app-*.log", "app-*.log")]
    public void Patterns_are_normalized(string input, string expected)
    {
        Assert.Equal(expected, LogCleanupRule.NormalizePattern(input));
    }

    [Fact]
    public void Clean_logs_flag_is_parsed_and_conflicts_with_run()
    {
        var clean = CliRunRequest.Parse(["--clean-logs"]);
        var both = CliRunRequest.Parse(["--clean-logs", "--run"]);

        Assert.True(clean.IsCleanLogs);
        Assert.True(clean.IsHeadless);
        Assert.True(both.HasError);
    }

    [Fact]
    public void Backup_and_cleanup_cron_lines_coexist()
    {
        var launch = new PortableLaunchCommand("/opt/cb/CloudBackup", ["--run"], "/opt/cb");
        var cleanup = new PortableLaunchCommand("/opt/cb/CloudBackup", ["--clean-logs"], "/opt/cb");
        var lines = CrontabDocument.Upsert(["0 1 * * * outro"], CrontabDocument.BuildLine("0 2 * * *", launch, "/opt/cb/logs/c.log"));
        lines = CrontabDocument.Upsert(lines, CrontabDocument.BuildLine("0 3 * * *", cleanup, "/opt/cb/logs/c.log", ScheduleProfile.LogCleanup.CronMarker), ScheduleProfile.LogCleanup.CronMarker);
        lines = CrontabDocument.Upsert(lines, CrontabDocument.BuildLine("0 4 * * *", cleanup, "/opt/cb/logs/c.log", ScheduleProfile.LogCleanup.CronMarker), ScheduleProfile.LogCleanup.CronMarker);

        Assert.Equal(3, lines.Count);
        Assert.Contains(lines, line => line.StartsWith("0 2", StringComparison.Ordinal) && line.Contains("--run", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("0 4", StringComparison.Ordinal) && line.Contains("--clean-logs", StringComparison.Ordinal));
        Assert.Equal("--clean-logs", CrontabDocument.ReadArguments(CrontabDocument.FindManaged(lines, ScheduleProfile.LogCleanup.CronMarker)!));

        var removed = CrontabDocument.Remove(lines, ScheduleProfile.LogCleanup.CronMarker);
        Assert.Equal(2, removed.Count);
    }

    [Fact]
    public async Task Passwords_are_encrypted_on_disk_on_windows_and_readable_back()
    {
        var service = new JsonConfigService(Paths, new RecordingLogger());
        var config = AppConfig.CreateDefault();
        config.Workspace.PostgresPassword = "senha-local";
        config.BackupJobs[1].DatabaseConfig!.Password = "senha-job";

        await service.SaveAsync(config);
        var disk = await File.ReadAllTextAsync(Paths.ConfigFilePath);
        var loaded = await service.LoadAsync();

        Assert.Equal("senha-local", config.Workspace.PostgresPassword);
        Assert.Equal("senha-local", loaded.Workspace.PostgresPassword);
        Assert.Equal("senha-job", loaded.BackupJobs[1].DatabaseConfig!.Password);
        Assert.DoesNotContain("senha-local", disk, StringComparison.Ordinal);
        Assert.Contains(FolderSecretProtector.Prefix, disk, StringComparison.Ordinal);

        if (SecretProtector.IsSupported)
        {
            config.Workspace.PasswordsTravelWithFolder = false;
            await service.SaveAsync(config);
            var locked = await File.ReadAllTextAsync(Paths.ConfigFilePath);
            Assert.Contains(SecretProtector.Prefix, locked, StringComparison.Ordinal);
            Assert.Equal("senha-job", (await service.LoadAsync()).BackupJobs[1].DatabaseConfig!.Password);
        }
    }

    [Fact]
    public async Task Protection_can_be_turned_off()
    {
        var service = new JsonConfigService(Paths, new RecordingLogger());
        var config = AppConfig.CreateDefault();
        config.Workspace.ProtectPasswords = false;
        config.Workspace.PostgresPassword = "em-texto";

        await service.SaveAsync(config);

        Assert.Contains("em-texto", await File.ReadAllTextAsync(Paths.ConfigFilePath), StringComparison.Ordinal);
    }

    [Fact]
    public void Garbage_ciphertext_becomes_empty_instead_of_crashing()
    {
        var ok = SecretProtector.TryUnprotect(SecretProtector.Prefix + "AAAA", out var plain);

        Assert.False(ok);
        Assert.Equal(string.Empty, plain);
    }

    [Fact]
    public void Oauth_client_file_roundtrips()
    {
        var path = Path.Combine(Paths.CredentialsDirectory, "client_secret.json");

        OAuthClientDocument.Write(path, new OAuthClientDocument.Fields("123-abc.apps.googleusercontent.com", "GOCSPX-x", string.Empty));
        var read = OAuthClientDocument.TryRead(path);

        Assert.NotNull(read);
        Assert.Equal("123-abc.apps.googleusercontent.com", read!.ClientId);
        Assert.Equal("GOCSPX-x", read.ClientSecret);
        Assert.Throws<CloudBackup.Domain.Exceptions.BackupExecutionException>(() =>
            OAuthClientDocument.Write(path, new OAuthClientDocument.Fields("errado", "x", string.Empty)));
    }

    [Fact]
    public void Zip_slip_entries_are_refused()
    {
        var zip = Path.Combine(Paths.RootDirectory, "mau.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("../fora.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("x");
        }

        Assert.Throws<IOException>(() => RestoreViewModel.ExtractSafely(zip, Path.Combine(Paths.RootDirectory, "destino")));
        Assert.False(File.Exists(Path.Combine(Paths.RootDirectory, "fora.txt")));
    }

    [Fact]
    public void Toast_script_escapes_quotes_and_markup()
    {
        var script = SystemNotifier.BuildToastScript("Falhou 'x'", "<b>&");

        Assert.Contains("&apos;x&apos;", script, StringComparison.Ordinal);
        Assert.DoesNotContain("'x'", script, StringComparison.Ordinal);
        Assert.Contains("&lt;b&gt;&amp;", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Project_is_taken_from_service_account_email()
    {
        Assert.Equal("meu-projeto", CloudConfigViewModel.ProjectFromEmail("bk@meu-projeto.iam.gserviceaccount.com"));
        Assert.Equal(string.Empty, CloudConfigViewModel.ProjectFromEmail("pessoa@gmail.com"));
    }
}
