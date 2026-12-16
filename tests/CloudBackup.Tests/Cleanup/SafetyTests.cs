using System.IO.Compression;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Cleanup;
using CloudBackup.Infrastructure.Compression;
using CloudBackup.Infrastructure.GoogleDrive;
using CloudBackup.Infrastructure.Scheduling;
using CloudBackup.Infrastructure.Security;
using CloudBackup.Tests.Support;

namespace CloudBackup.Tests.Cleanup;

public sealed class SafetyTests : TempWorkspace
{
    [Theory]
    [InlineData("db_20260101.zip", null, "id-db", "db", true)]
    [InlineData("mydb_20260101.zip", null, "id-db", "db", false)]
    [InlineData("db_20260101.zip", "id-outra", "id-db", "db", false)]
    [InlineData("qualquer.zip", "id-db", "id-db", "db", true)]
    public void Retention_only_touches_files_of_the_same_job(string name, string? owner, string jobId, string jobName, bool expected)
    {
        var properties = owner is null ? null : new Dictionary<string, string> { [DriveFileQuery.JobIdProperty] = owner };

        Assert.Equal(expected, DriveFileQuery.BelongsToJob(name, properties, jobId, jobName));
    }

    [Fact]
    public async Task Md5_matches_the_drive_hex_format()
    {
        var path = Path.Combine(Root, "a.txt");
        await File.WriteAllTextAsync(path, "abc");

        Assert.Equal("900150983cd24fb0d6963f7d28e17f72", await GoogleDriveStorageService.ComputeMd5Async(path, CancellationToken.None));
    }

    [Fact]
    public async Task Missing_selected_folder_stops_the_backup()
    {
        var service = new CompressionService(new RecordingLogger());

        await Assert.ThrowsAsync<BackupExecutionException>(() =>
            service.CompressAsync([Path.Combine(Root, "nao-existe")], Path.Combine(Root, "out.zip")));
    }

    [Fact]
    public async Task Locked_selected_file_stops_the_backup_instead_of_vanishing()
    {
        var file = Path.Combine(Root, "travado.txt");
        await File.WriteAllTextAsync(file, "x");
        var service = new CompressionService(new RecordingLogger());
        var zip = Path.Combine(Root, "out.zip");

        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            if (!OperatingSystem.IsWindows())
                return; // Linux não tem trava obrigatória de arquivo.

            await Assert.ThrowsAsync<BackupExecutionException>(() => service.CompressAsync([file], zip));
        }

        Assert.False(File.Exists(zip));
    }

    [Fact]
    public async Task Locked_file_inside_folder_is_listed_in_the_zip()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var folder = Path.Combine(Root, "pasta");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "ok.txt"), "ok");
        var locked = Path.Combine(folder, "travado.txt");
        await File.WriteAllTextAsync(locked, "x");
        var zip = Path.Combine(Root, "out.zip");
        var logger = new RecordingLogger();

        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            await new CompressionService(logger).CompressAsync([folder], zip);

        using var archive = ZipFile.OpenRead(zip);
        Assert.Contains(archive.Entries, entry => entry.FullName == "pasta/ok.txt");
        var report = archive.Entries.Single(entry => entry.FullName == "_CLOUDBACKUP_NAO_INCLUIDOS.txt");
        using var reader = new StreamReader(report.Open());
        Assert.Contains("travado.txt", await reader.ReadToEndAsync(), StringComparison.Ordinal);
        Assert.Contains("ficaram fora do ZIP", logger.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Read_only_old_log_is_deleted_and_confirmed()
    {
        var folder = Path.Combine(Root, "logs-ro");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "velho.log");
        await File.WriteAllTextAsync(file, "x");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-40));
        File.SetAttributes(file, FileAttributes.ReadOnly);
        var service = new LogCleanupService(new InMemoryConfigService(), new RecordingLogger());

        var result = await service.CleanAsync(new LogCleanupRule { Name = "ro", FolderPath = folder, Extensions = [".log"], OlderThanDays = 10 });

        Assert.Equal(1, result.Files);
        Assert.Equal(0, result.Failures);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task Locked_log_is_counted_as_failure_and_kept()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var folder = Path.Combine(Root, "logs-lock");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "em-uso.log");
        await File.WriteAllTextAsync(file, "x");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-40));
        var service = new LogCleanupService(new InMemoryConfigService(), new RecordingLogger());

        CloudBackup.Infrastructure.Cleanup.CleanupRuleResult result;
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            result = await service.CleanAsync(new LogCleanupRule { Name = "lock", FolderPath = folder, Extensions = [".log"], OlderThanDays = 10 });

        Assert.Equal(0, result.Files);
        Assert.Equal(1, result.Failures);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void Missing_folder_is_reported_not_crashing()
    {
        var service = new LogCleanupService(new InMemoryConfigService(), new RecordingLogger());

        var result = service.Preview(new LogCleanupRule { Name = "x", FolderPath = Path.Combine(Root, "sumiu"), Extensions = [".log"], OlderThanDays = 10 });

        Assert.NotNull(result.Error);
    }

    [Fact]
    public void App_logs_folder_is_always_suggested()
    {
        Directory.CreateDirectory(Paths.LogsDirectory);

        var suggestions = LogFolderLocator.Suggest(Paths.LogsDirectory);

        Assert.Contains(suggestions, item => item.FolderPath == Paths.LogsDirectory && item.Patterns.Contains(".log"));
        Assert.All(suggestions, item => Assert.False(LogCleanupRule.IsProtectedFolder(item.FolderPath)));
    }

    [Fact]
    public void Elevated_registration_asks_for_highest_privileges()
    {
        var launch = new PortableLaunchCommand(@"C:\cb\CloudBackup.exe", ["--clean-logs"], @"C:\cb");
        var schedule = new ScheduleSettings { Enabled = true, TimeOfDay = "03:00" };
        schedule.Normalize();

        var normal = WindowsScheduledTaskXml.Create(schedule, launch, "PC\\user").ToString();
        var elevated = WindowsScheduledTaskXml.Create(schedule, launch, "PC\\user", highestPrivileges: true).ToString();

        Assert.Contains("LeastPrivilege", normal, StringComparison.Ordinal);
        Assert.Contains("HighestAvailable", elevated, StringComparison.Ordinal);
    }

    [Fact]
    public void Crontab_permission_errors_get_a_clear_message()
    {
        var error = Assert.Throws<BackupExecutionException>(() =>
            CrontabDocument.Read(1, string.Empty, "You (bob) are not allowed to use this program (crontab)"));

        Assert.Equal(CrontabDocument.NotAllowedMessage, error.Message);
        Assert.False(string.IsNullOrWhiteSpace(Elevation.PermissionHint("/var/log/nginx")));
    }

    [Fact]
    public void System_folders_cannot_be_cleaned()
    {
        Assert.True(LogCleanupRule.IsProtectedFolder(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        if (OperatingSystem.IsWindows())
            Assert.True(LogCleanupRule.IsProtectedFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)));
        else
            Assert.True(LogCleanupRule.IsProtectedFolder("/var/lib"));
    }
}
