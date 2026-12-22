using System.ComponentModel;
using System.Globalization;
using System.Text;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Infrastructure.Portability;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Tela inicial: os três passos para deixar o backup automático pronto e o último resultado.
/// </summary>
public partial class HomeViewModel : ObservableObject
{
    private const int TailBytes = 256 * 1024;

    private readonly CloudConfigViewModel _cloud;
    private readonly JobsViewModel _jobs;
    private readonly SchedulerViewModel _scheduler;
    private readonly PortablePaths _paths;
    private readonly IBackupHistoryStore? _history;

    /// <summary>Cria a tela inicial.</summary>
    public HomeViewModel(CloudConfigViewModel cloud, JobsViewModel jobs, SchedulerViewModel scheduler, PortablePaths paths, IBackupHistoryStore? history = null)
    {
        _history = history;
        _cloud = cloud;
        _jobs = jobs;
        _scheduler = scheduler;
        _paths = paths;
        _cloud.StatusChanged += (_, _) => NotifyAll();
        _cloud.PropertyChanged += OnChildChanged;
        _jobs.PropertyChanged += OnChildChanged;
        _scheduler.PropertyChanged += OnChildChanged;
    }

    /// <summary>Pedido de navegação para outra seção.</summary>
    public event EventHandler<AppSection>? NavigateRequested;

    /// <summary>Passo 1 pronto.</summary>
    public bool DriveDone => _cloud.HasLoaded && _cloud.IsReady;

    /// <summary>Texto do passo 1.</summary>
    public string DriveStatus => _cloud.HasLoaded ? _cloud.AccountStatus : "Lendo a configuração...";

    /// <summary>Passo 2 pronto.</summary>
    public bool JobsDone => _jobs.EnabledJobCount > 0;

    /// <summary>Texto do passo 2.</summary>
    public string JobsStatus => _jobs.EnabledJobCount switch
    {
        0 when _jobs.JobCount == 0 => "Nenhum backup criado ainda.",
        0 => $"{_jobs.JobCount} backup(s) criado(s), mas nenhum está ligado.",
        1 => "1 backup ligado.",
        var count => $"{count} backups ligados."
    };

    /// <summary>Passo 3 pronto.</summary>
    public bool ScheduleDone => _scheduler.ScheduleEnabled && _scheduler.IsRegistered && _scheduler.IsEnabledInOs && !_scheduler.PathMismatchWarning;

    /// <summary>Texto do passo 3.</summary>
    public string ScheduleStatus
    {
        get
        {
            if (_scheduler.PathMismatchWarning)
                return "A pasta do aplicativo mudou de lugar. Abra Agendamento e atualize o caminho.";
            if (ScheduleDone)
                return "Automático: " + _scheduler.ScheduleSummary + ".";
            if (_scheduler.IsRegistered && !_scheduler.IsEnabledInOs)
                return "A tarefa está desativada no Windows e não roda. Abra Agendamento e clique em Ativar agendamento.";
            if (_scheduler.ScheduleEnabled && !_scheduler.IsRegistered)
                return "Horário escolhido, mas ainda não registrado no sistema.";
            return "Desligado. O backup só roda quando você clicar.";
        }
    }

    /// <summary>Todos os passos prontos.</summary>
    public bool AllDone => DriveDone && JobsDone && ScheduleDone;

    /// <summary>Passos concluídos (0 a 3).</summary>
    public int StepsDone => (DriveDone ? 1 : 0) + (JobsDone ? 1 : 0) + (ScheduleDone ? 1 : 0);

    /// <summary>Texto do progresso.</summary>
    public string StepsText => StepsDone + " de 3 passos concluídos";

    /// <summary>Frase de topo.</summary>
    public string Headline => AllDone
        ? "Tudo pronto. Seus backups estão automáticos."
        : $"Faltam {3 - CountDone()} de 3 passos para o backup ficar automático.";

    /// <summary>Último resultado lido do log.</summary>
    [ObservableProperty]
    private string _lastRun = "Nenhum backup registrado ainda.";

    /// <summary>Quando o último resultado aconteceu.</summary>
    [ObservableProperty]
    private string _lastRunWhen = string.Empty;

    /// <summary>O último resultado teve falha.</summary>
    [ObservableProperty]
    private bool _lastRunFailed;

    /// <summary>Tempo e espaço do último backup.</summary>
    [ObservableProperty]
    private string _lastUsage = string.Empty;

    /// <summary>Aviso sobre outra máquina parada ou nome repetido. Vazio esconde.</summary>
    [ObservableProperty]
    private string _machineAlert = string.Empty;

    /// <summary>Abre Situação das máquinas.</summary>
    [RelayCommand]
    private void GoToMachines() => NavigateRequested?.Invoke(this, AppSection.Machines);

    private async Task LoadUsageAsync()
    {
        if (_history is null)
            return;

        var entries = await _history.ReadAsync();
        LastUsage = entries.Count == 0
            ? string.Empty
            : entries[0].JobName + ": " + HistoryRow.Describe(entries[0], HistoryRow.PreviousSize(entries, 0));
    }

    /// <summary>Relê o log e o estado das outras telas.</summary>
    public void Refresh()
    {
        _cloud.RefreshTokenState();
        ReadLastRun();
        _ = LoadUsageAsync();
        NotifyAll();
    }

    /// <summary>Vai para a aba do Google Drive.</summary>
    [RelayCommand]
    private void GoToDrive() => NavigateRequested?.Invoke(this, AppSection.GoogleDrive);

    /// <summary>Vai para a aba de backups.</summary>
    [RelayCommand]
    private void GoToJobs() => NavigateRequested?.Invoke(this, AppSection.Jobs);

    /// <summary>Vai para a aba de agendamento.</summary>
    [RelayCommand]
    private void GoToSchedule() => NavigateRequested?.Invoke(this, AppSection.Schedule);

    /// <summary>Vai para o envio rápido.</summary>
    [RelayCommand]
    private void GoToSend() => NavigateRequested?.Invoke(this, AppSection.Send);

    /// <summary>Vai para os registros.</summary>
    [RelayCommand]
    private void GoToLogs() => NavigateRequested?.Invoke(this, AppSection.Logs);

    private int CountDone() => (DriveDone ? 1 : 0) + (JobsDone ? 1 : 0) + (ScheduleDone ? 1 : 0);

    private void ReadLastRun()
    {
        var line = FindLastResultLine(_paths.StableLogFilePath);
        if (line is null)
            return;

        var (when, text) = SplitLogLine(line);
        LastRunWhen = when;
        LastRun = text;
        LastRunFailed = line.Contains("[ERR]", StringComparison.Ordinal)
            || (text.Contains("Falha: ", StringComparison.Ordinal) && !text.Contains("Falha: 0", StringComparison.Ordinal));
    }

    /// <summary>Procura, de trás para frente, a última linha que fecha uma execução ou um envio.</summary>
    public static string? FindLastResultLine(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > TailBytes)
                stream.Seek(-TailBytes, SeekOrigin.End);

            using var reader = new StreamReader(stream, Encoding.UTF8);
            var lines = reader.ReadToEnd().Split('\n');
            for (var index = lines.Length - 1; index >= 0; index--)
            {
                var current = lines[index].TrimEnd('\r');
                if (current.Contains("Execução local concluída", StringComparison.Ordinal)
                    || current.Contains("Upload concluído no Google Drive", StringComparison.Ordinal))
                {
                    return current;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return null;
    }

    private static (string When, string Text) SplitLogLine(string line)
    {
        var firstSpace = line.IndexOf(' ', StringComparison.Ordinal);
        if (firstSpace <= 0)
            return (string.Empty, line);

        var stamp = line[..firstSpace];
        var rest = line[(firstSpace + 1)..];
        if (rest.StartsWith('[') && rest.IndexOf(']', StringComparison.Ordinal) is var close and > 0)
            rest = rest[(close + 1)..].TrimStart();

        // Linhas de execução trazem caminhos longos depois da contagem; o resumo basta.
        var arrow = rest.IndexOf(" → ", StringComparison.Ordinal);
        if (arrow < 0)
        {
            var dot = rest.IndexOf(". Falha: ", StringComparison.Ordinal);
            if (dot > 0)
            {
                var end = rest.IndexOf('.', dot + 2);
                if (end > 0)
                    rest = rest[..(end + 1)];
            }
        }
        else
        {
            rest = rest[..arrow];
        }

        var counts = System.Text.RegularExpressions.Regex.Match(rest, @"Sucesso: (\d+)\. Falha: (\d+)");
        if (counts.Success)
        {
            var ok = int.Parse(counts.Groups[1].Value, CultureInfo.InvariantCulture);
            var failed = int.Parse(counts.Groups[2].Value, CultureInfo.InvariantCulture);
            rest = failed == 0
                ? $"Backup concluído: {ok} tarefa(s) enviada(s) ao Drive."
                : $"Backup com problema: {ok} tarefa(s) ok, {failed} com falha.";
        }
        else if (rest.StartsWith("Upload concluído no Google Drive:", StringComparison.Ordinal))
        {
            rest = "Envio concluído:" + rest["Upload concluído no Google Drive:".Length..];
        }

        var when = DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed.ToLocalTime().ToString("dd/MM/yyyy 'às' HH:mm", CultureInfo.GetCultureInfo("pt-BR"))
            : stamp;
        return (when, rest);
    }

    private void OnChildChanged(object? sender, PropertyChangedEventArgs args) => NotifyAll();

    private void NotifyAll()
    {
        OnPropertyChanged(nameof(StepsDone));
        OnPropertyChanged(nameof(StepsText));
        OnPropertyChanged(nameof(DriveDone));
        OnPropertyChanged(nameof(DriveStatus));
        OnPropertyChanged(nameof(JobsDone));
        OnPropertyChanged(nameof(JobsStatus));
        OnPropertyChanged(nameof(ScheduleDone));
        OnPropertyChanged(nameof(ScheduleStatus));
        OnPropertyChanged(nameof(AllDone));
        OnPropertyChanged(nameof(Headline));
    }
}
