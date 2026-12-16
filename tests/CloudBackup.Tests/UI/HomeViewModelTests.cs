using CloudBackup.UI.ViewModels;

namespace CloudBackup.Tests.UI;

public sealed class HomeViewModelTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), "cb-home-" + Guid.NewGuid().ToString("N") + ".log");

    [Fact]
    public void Finds_the_last_run_summary()
    {
        File.WriteAllLines(_file,
        [
            "2026-12-15T20:15:17.322-03:00 [INF] Execução local concluída. Sucesso: 0. Falha: 1.",
            "2026-12-15T20:15:31.171-03:00 [INF] Upload concluído no Google Drive: a.zip.",
            "2026-12-15T20:15:32.304-03:00 [INF] Execução local concluída. Sucesso: 1. Falha: 0. Tarefa → C:\\x.zip",
            "2026-12-15T20:16:00.000-03:00 [INF] Configuração salva."
        ]);

        var line = HomeViewModel.FindLastResultLine(_file);

        Assert.NotNull(line);
        Assert.Contains("Sucesso: 1. Falha: 0.", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_log_returns_null()
    {
        Assert.Null(HomeViewModel.FindLastResultLine(_file));
    }

    public void Dispose()
    {
        if (File.Exists(_file))
            File.Delete(_file);
    }
}
