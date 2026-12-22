using CloudBackup.UI.ViewModels;

namespace CloudBackup.Tests.UI;

public sealed class BackupJobItemViewModelTests
{
    private static readonly EngineOption[] Catalog =
    [
        new() { Key = "mysql", Label = "MySQL", CommandTemplate = "mysqldump" },
        new() { Key = "postgres", Label = "PostgreSQL", CommandTemplate = "pg_dump" }
    ];

    [Fact]
    public void Engine_list_is_announced_before_the_selected_engine()
    {
        var job = new BackupJobItemViewModel { EngineKey = "postgres" };
        var changes = new List<string?>();
        job.PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        job.SetEngines(Catalog);

        Assert.True(changes.IndexOf(nameof(job.Engines)) < changes.IndexOf(nameof(job.SelectedEngine)));
        Assert.Contains(job.SelectedEngine, job.Engines);
        Assert.Equal("postgres", job.SelectedEngine!.Key);
    }

    [Fact]
    public void Jobs_do_not_share_the_same_engine_instance()
    {
        var first = new BackupJobItemViewModel { EngineKey = "postgres" };
        var second = new BackupJobItemViewModel { EngineKey = "postgres" };

        first.SetEngines(Catalog);
        second.SetEngines(Catalog);

        Assert.NotSame(first.SelectedEngine, second.SelectedEngine);
        Assert.Equal(first.SelectedEngine!.Key, second.SelectedEngine!.Key);
    }
}
