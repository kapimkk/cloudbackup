using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Monitoring;
using CloudBackup.Infrastructure.Monitoring;
using CloudBackup.Infrastructure.Security;
using CloudBackup.Tests.Support;
using CloudBackup.UI.ViewModels;

namespace CloudBackup.Tests.Monitoring;

public sealed class MachineAnalyzerTests : TempWorkspace
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly FixedIdentity Self = new("eu", "PC-A");

    private static RemoteBackupFile File(string install, string machine, double daysAgo, string job = "j", int every = 24, long size = 100) =>
        new(Guid.NewGuid().ToString(), "f.zip", size, Now.AddDays(-daysAgo))
        {
            JobId = job, JobName = "Vendas", Machine = machine, InstallationId = install, ExpectedEveryHours = every
        };

    private static MachineOverview Analyze(int lateDays, string[] ignored, params RemoteBackupFile[] files) =>
        MachineAnalyzer.Analyze(files, Now, new MachineRules(lateDays, ignored), Self);

    [Fact]
    public void Stopped_machine_is_reported_and_the_others_are_not()
    {
        var overview = Analyze(2, [], File("eu", "PC-A", 0.1), File("b", "PC-B", 5), File("c", "PC-C", 5, every: 168), File("d", "PC-D", 30, job: "paths-1"));

        var alert = Assert.Single(overview.Alerts);
        Assert.Contains("PC-B", alert.Message, StringComparison.Ordinal);
        Assert.True(overview.Machines[0].IsThisComputer);
        Assert.Empty(Analyze(2, ["b"], File("b", "PC-B", 5)).Alerts);
        Assert.Empty(Analyze(0, [], File("b", "PC-B", 5)).Alerts);
    }

    [Fact]
    public void Same_name_is_reported_only_when_both_are_active()
    {
        var both = Analyze(0, [], File("eu", "VM", 1), File("eu", "VM", 3), File("b", "vm", 2), File("b", "vm", 0));
        Assert.Contains("nome VM", Assert.Single(both.Alerts).Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, both.Machines.Count);

        // Computador trocado por outro com o mesmo nome: o antigo parou antes de o novo começar.
        Assert.Empty(Analyze(0, [], File("velho", "VM", 9), File("velho", "VM", 7), File("novo", "VM", 5), File("novo", "VM", 0)).Alerts);
    }

    [Fact]
    public void Files_from_old_versions_join_the_machine_and_foreign_files_are_counted_apart()
    {
        var overview = Analyze(2, [], File("eu", "PC-A", 0), File("", "PC-A", 9), new RemoteBackupFile("x", "foto.jpg", 50, Now));

        var machine = Assert.Single(overview.Machines);
        Assert.Equal(2, machine.Files);
        Assert.Equal((1, 50L), (overview.UnidentifiedFiles, overview.UnidentifiedBytes));
    }

    [Fact]
    public void Identity_survives_restarts_but_a_cloned_disk_gets_a_new_one()
    {
        var first = new InstallationIdentity(Root, () => ["AA"]).Id;

        Assert.Equal(first, new InstallationIdentity(Root, () => ["AA", "BB"]).Id);
        Assert.Equal(first, new InstallationIdentity(Root, () => ["BB"]).Id);
        Assert.Equal(first, new InstallationIdentity(Root, () => []).Id);
        Assert.NotEqual(first, new InstallationIdentity(Root, () => ["CC"]).Id);
    }

    [Fact]
    public async Task Same_alert_shows_once_a_day()
    {
        var monitor = new MachineMonitor(new NoDrive(), new InMemoryConfigService(), Self, Paths);
        var overview = Analyze(2, [], File("b", "PC-B", 5));

        Assert.Single(monitor.TakeNewAlerts(overview, Now));
        Assert.Empty(monitor.TakeNewAlerts(overview, Now.AddHours(1)));
        Assert.Single(monitor.TakeNewAlerts(overview, Now.AddDays(1)));
        Assert.Empty((await monitor.CheckAsync()).Machines);
    }

    [Fact]
    public async Task History_keeps_the_newest_first_even_with_two_writers()
    {
        var entries = Enumerable.Range(0, 20).Select(index => new BackupHistoryEntry { JobId = "j", JobName = "n" + index, Succeeded = true, SizeBytes = 100 });
        await Task.WhenAll(entries.Select(entry => new BackupHistoryStore(Paths).AppendAsync(entry)));
        var store = new BackupHistoryStore(Paths);
        await store.AppendAsync(new BackupHistoryEntry { JobId = "j", JobName = "ultimo", Succeeded = true, SizeBytes = 1000, DurationSeconds = 65 });

        var all = await store.ReadAsync();
        Assert.Equal(21, all.Count);
        Assert.Equal("ultimo", all[0].JobName);
        Assert.Equal(100, HistoryRow.PreviousSize(all, 0));
        Assert.True(new HistoryRow(all[0], 100).IsUnusual);
    }

    private sealed class NoDrive : IDriveRestoreService
    {
        public Task<bool> HasJobBackupAsync(string jobId, CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task<IReadOnlyList<RemoteBackupFile>> ListBackupsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RemoteBackupFile>>([]);

        public Task DownloadAsync(RemoteBackupFile file, string destinationPath, IProgress<double>? progress = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
