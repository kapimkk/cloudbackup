using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Monitoring;
using CloudBackup.Infrastructure.Monitoring;
using CloudBackup.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>Um backup dentro do cartão da máquina.</summary>
public sealed class MachineJobRow(MachineJobStatus job, DateTimeOffset now)
{
    /// <summary>Nome do backup.</summary>
    public string Name { get; } = job.Name;

    /// <summary>Data, tamanho e variação.</summary>
    public string Detail { get; } = string.Join(" · ", new[]
    {
        MachinesViewModel.When(job.LastBackup) + " (" + UsageText.Ago(now - job.LastBackup) + ")",
        UsageText.Bytes(job.LastSize),
        UsageText.Change(job.LastSize, job.PreviousSize),
        job.Files == 1 ? "1 cópia no Drive" : $"{job.Files} cópias no Drive ({UsageText.Bytes(job.TotalBytes)})"
    }.Where(text => text.Length > 0));

    /// <summary>Atrasado.</summary>
    public bool IsLate { get; } = job.IsLate;

    /// <summary>O tamanho mudou muito.</summary>
    public bool IsUnusual { get; } = UsageText.IsUnusualChange(job.LastSize, job.PreviousSize);
}

/// <summary>Cartão de uma máquina.</summary>
public sealed class MachineRow(MachineStatus machine, DateTimeOffset now)
{
    /// <summary>Chave usada em Não avisar mais.</summary>
    public string Key { get; } = machine.Key;

    /// <summary>Nome.</summary>
    public string Title { get; } = machine.Machine + (machine.IsThisComputer ? " (este computador)" : string.Empty);

    /// <summary>Último backup e espaço.</summary>
    public string Detail { get; } =
        $"Último backup {UsageText.Ago(now - machine.LastBackup)}, em {MachinesViewModel.When(machine.LastBackup)} · {machine.Files} arquivo(s) · {UsageText.Bytes(machine.TotalBytes)} no Drive";

    /// <summary>Em dia.</summary>
    public bool IsOk { get; } = !machine.IsLate && !machine.HasNameConflict;

    /// <summary>Atrasada.</summary>
    public bool IsLate { get; } = machine.IsLate;

    /// <summary>Nome repetido.</summary>
    public bool HasNameConflict { get; } = machine.HasNameConflict;

    /// <summary>Sem avisos.</summary>
    public bool IsIgnored { get; } = machine.IsIgnored;

    /// <summary>Mostra o botão de avisos.</summary>
    public bool CanToggleIgnore { get; } = machine.IsIgnored || machine.IsLate || machine.HasNameConflict;

    /// <summary>Texto do botão.</summary>
    public string IgnoreText { get; } = machine.IsIgnored ? "Voltar a avisar" : "Não avisar mais";

    /// <summary>Backups.</summary>
    public IReadOnlyList<MachineJobRow> Jobs { get; } = machine.Jobs.Select(job => new MachineJobRow(job, now)).ToList();
}

/// <summary>Linha do histórico deste computador.</summary>
public sealed class HistoryRow(BackupHistoryEntry entry, long? previousSize)
{
    /// <summary>Nome do backup.</summary>
    public string Name { get; } = entry.JobName;

    /// <summary>Data.</summary>
    public string When { get; } = MachinesViewModel.When(entry.StartedAt);

    /// <summary>Tempo, espaço e variação, ou o motivo da falha.</summary>
    public string Detail { get; } = Describe(entry, previousSize);

    /// <summary>Falhou.</summary>
    public bool Failed { get; } = !entry.Succeeded;

    /// <summary>O tamanho mudou muito.</summary>
    public bool IsUnusual { get; } = entry.Succeeded && UsageText.IsUnusualChange(entry.SizeBytes, previousSize);

    /// <summary>Tempo, espaço e variação de uma execução.</summary>
    public static string Describe(BackupHistoryEntry entry, long? previousSize)
    {
        var time = UsageText.Duration(TimeSpan.FromSeconds(entry.DurationSeconds));
        if (!entry.Succeeded)
            return $"Falhou depois de {time}: {entry.Message}";

        return string.Join(" · ", new[]
        {
            UsageText.Bytes(entry.SizeBytes),
            time + " (envio: " + UsageText.Duration(TimeSpan.FromSeconds(entry.UploadSeconds)) + ")",
            UsageText.Change(entry.SizeBytes, previousSize),
            entry.Encrypted ? "com senha" : string.Empty
        }.Where(text => text.Length > 0));
    }

    /// <summary>Tamanho do backup anterior que deu certo, da mesma tarefa.</summary>
    public static long? PreviousSize(IReadOnlyList<BackupHistoryEntry> newestFirst, int index) => newestFirst
        .Skip(index + 1)
        .FirstOrDefault(entry => entry.Succeeded && entry.JobId == newestFirst[index].JobId)?.SizeBytes;
}

/// <summary>
/// Situação das máquinas: lê a pasta do Drive e mostra quem está em dia, quem parou, quem tem nome repetido,
/// quanto espaço cada uma usa, e o histórico de tempo e tamanho deste computador.
/// </summary>
public partial class MachinesViewModel : ObservableObject
{
    private readonly MachineMonitor _monitor;
    private readonly IBackupHistoryStore _history;
    private readonly ConfigSectionStore _store;
    private readonly UiActivity _activity;
    private bool _checking;

    /// <summary>Cria a tela.</summary>
    public MachinesViewModel(MachineMonitor monitor, IBackupHistoryStore history, ConfigSectionStore store, UiActivity activity)
    {
        _monitor = monitor;
        _history = history;
        _store = store;
        _activity = activity;
        _activity.PropertyChanged += OnActivityChanged;
    }

    /// <summary>Máquinas.</summary>
    public ObservableCollection<MachineRow> Machines { get; } = [];

    /// <summary>Execuções recentes deste computador.</summary>
    public ObservableCollection<HistoryRow> History { get; } = [];

    /// <summary>Avisos atuais.</summary>
    public ObservableCollection<string> Alerts { get; } = [];

    /// <summary>Há avisos.</summary>
    public bool HasAlerts => Alerts.Count > 0;

    /// <summary>Resumo dos avisos para o Início.</summary>
    public string AlertSummary => Alerts.Count switch
    {
        0 => string.Empty,
        1 => Alerts[0],
        var count => $"{Alerts[0]} E mais {count - 1} aviso(s)."
    };

    /// <summary>Há histórico.</summary>
    public bool HasHistory => History.Count > 0;

    /// <summary>Texto da consulta.</summary>
    [ObservableProperty]
    private string _status = "Clique em Atualizar para ler a pasta do Drive.";

    /// <summary>Espaço da conta.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQuota))]
    private string _quotaText = string.Empty;

    /// <summary>Percentual usado (0 a 100).</summary>
    [ObservableProperty]
    private double _quotaPercent;

    /// <summary>A conta tem limite conhecido.</summary>
    [ObservableProperty]
    private bool _hasQuotaLimit;

    /// <summary>O Drive informou o espaço.</summary>
    public bool HasQuota => QuotaText.Length > 0;

    /// <summary>Data curta.</summary>
    public static string When(DateTimeOffset value) =>
        value.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.GetCultureInfo("pt-BR"));

    /// <summary>Lê o Drive e o histórico.</summary>
    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task RefreshAsync() => CheckAsync(quiet: false);

    /// <summary>
    /// Consulta sem ocupar a janela. Só chame com a conta já conectada: sem autorização o Drive abriria o navegador.
    /// </summary>
    public async Task CheckAsync(bool quiet)
    {
        await LoadHistoryAsync();
        if (_checking)
            return;

        _checking = true;
        RefreshCommand.NotifyCanExecuteChanged();
        Status = "Lendo a pasta do Drive...";
        try
        {
            Apply(await _monitor.CheckAsync(), DateTimeOffset.Now);
        }
        catch (Exception exception)
        {
            Status = "Não foi possível ler o Drive: " + exception.Message;
            if (!quiet)
                _activity.Error(Status);
        }
        finally
        {
            _checking = false;
            RefreshCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>Mostra o resultado de uma consulta.</summary>
    public void Apply(MachineOverview overview, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(overview);
        Machines.Clear();
        foreach (var machine in overview.Machines)
            Machines.Add(new MachineRow(machine, now));

        Alerts.Clear();
        foreach (var alert in overview.Alerts)
            Alerts.Add(alert.Message);

        Status = overview.Machines.Count == 0
            ? "Nenhum backup do CloudBackup nesta pasta ainda."
            : $"{overview.Machines.Count} computador(es) nesta pasta. Conferido às {now.ToLocalTime():HH:mm}.";
        if (overview.UnidentifiedFiles > 0)
        {
            Status += $" Há também {overview.UnidentifiedFiles} arquivo(s) sem identificação ({UsageText.Bytes(overview.UnidentifiedBytes)}): "
                + "não são backups do CloudBackup ou foram enviados com outro arquivo JSON do Google.";
        }

        HasQuotaLimit = overview.Quota?.Limit is > 0;
        QuotaPercent = HasQuotaLimit ? Math.Clamp(overview.Quota!.Usage * 100d / overview.Quota.Limit!.Value, 0, 100) : 0;
        QuotaText = overview.Quota switch
        {
            null => string.Empty,
            { Limit: > 0 } quota => $"Espaço da conta Google: {UsageText.Bytes(quota.Usage)} de {UsageText.Bytes(quota.Limit.Value)} usados ({QuotaPercent:0}%).",
            var quota => $"Espaço usado na conta Google: {UsageText.Bytes(quota.Usage)}."
        };

        OnPropertyChanged(nameof(HasAlerts));
        OnPropertyChanged(nameof(AlertSummary));
    }

    /// <summary>Relê o histórico local.</summary>
    public async Task LoadHistoryAsync()
    {
        var entries = await _history.ReadAsync();
        History.Clear();
        for (var index = 0; index < Math.Min(entries.Count, 40); index++)
            History.Add(new HistoryRow(entries[index], HistoryRow.PreviousSize(entries, index)));

        OnPropertyChanged(nameof(HasHistory));
    }

    /// <summary>Liga ou desliga os avisos de uma máquina (por exemplo, uma VM que foi aposentada).</summary>
    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task ToggleIgnoreAsync(MachineRow? row)
    {
        if (row is null)
            return;

        var (config, error) = await _store.LoadAsync();
        if (config is null)
        {
            _activity.Error(error ?? "Não foi possível ler config.json.");
            return;
        }

        config.Notifications ??= new();
        config.Notifications.IgnoredMachines ??= [];
        if (row.IsIgnored)
            config.Notifications.IgnoredMachines.Remove(row.Key);
        else if (!config.Notifications.IgnoredMachines.Contains(row.Key))
            config.Notifications.IgnoredMachines.Add(row.Key);

        var saved = await _store.SaveAsync(config);
        if (!saved.Success)
        {
            _activity.Error(saved.Message);
            return;
        }

        await CheckAsync(quiet: false);
    }

    private bool CanRefresh() => _activity.IsIdle && !_checking;

    private void OnActivityChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(UiActivity.IsRunning))
            return;

        RefreshCommand.NotifyCanExecuteChanged();
        ToggleIgnoreCommand.NotifyCanExecuteChanged();
        if (_activity.IsIdle)
            _ = LoadHistoryAsync();
    }
}
