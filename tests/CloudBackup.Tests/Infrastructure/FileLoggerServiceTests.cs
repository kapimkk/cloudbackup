using CloudBackup.Infrastructure.Logging;
using CloudBackup.Tests.Support;

namespace CloudBackup.Tests.Infrastructure;

public sealed class FileLoggerServiceTests : TempWorkspace
{
    [Fact]
    public async Task Writes_the_same_line_to_the_daily_file_and_backup_log()
    {
        using var logger = new FileLoggerService(Paths);

        await logger.LogInformationAsync("evento portátil");

        var daily = await File.ReadAllTextAsync(logger.DailyLogFilePath);
        var stable = await File.ReadAllTextAsync(logger.StableLogFilePath);
        Assert.Contains("evento portátil", daily, StringComparison.Ordinal);
        Assert.Contains("[INF]", daily, StringComparison.Ordinal);
        Assert.Equal(daily, stable);
        Assert.EndsWith(".log", logger.DailyLogFilePath, StringComparison.Ordinal);
        Assert.Contains("backup-", Path.GetFileName(logger.DailyLogFilePath), StringComparison.Ordinal);
        Assert.Equal("backup.log", Path.GetFileName(logger.StableLogFilePath));
    }

    [Fact]
    public async Task Redacts_password_assignments()
    {
        using var logger = new FileLoggerService(Paths);

        await logger.LogWarningAsync("conexão password=segredo-unico falhou");

        var daily = await File.ReadAllTextAsync(logger.DailyLogFilePath);
        Assert.Contains("password=[redigido]", daily, StringComparison.Ordinal);
        Assert.DoesNotContain("segredo-unico", daily, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Concurrent_writes_keep_every_line()
    {
        using var logger = new FileLoggerService(Paths);
        var ids = Enumerable.Range(0, 40).ToArray();

        await Task.WhenAll(ids.Select(id => logger.LogInformationAsync($"linha-{id}")));

        var daily = await File.ReadAllTextAsync(logger.DailyLogFilePath);
        foreach (var id in ids)
            Assert.Contains($"linha-{id}", daily, StringComparison.Ordinal);
    }
}
