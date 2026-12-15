using System.ComponentModel;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.UI.Hosting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Casca da janela: navegação, status e a execução de todos os backups habilitados.
/// </summary>
public partial class MainWindowViewModel : ObservableObject
{
    private readonly SendDeskViewModel _send;
    private readonly SettingsViewModel _settings;
    private readonly JobsViewModel _jobs;
    private readonly CloudConfigViewModel _cloud;
    private readonly SchedulerViewModel _scheduler;
    private readonly LogsViewModel _logs;
    private readonly EngineCatalog _catalog;
    private readonly BackupRunController _runner;
    private readonly UiActivity _activity;
    private readonly StartupState _startup;
    private readonly PortablePaths _paths;

    /// <summary>Cria a casca com os quatro módulos.</summary>
    public MainWindowViewModel(
        SendDeskViewModel send,
        SettingsViewModel settings,
        JobsViewModel jobs,
        CloudConfigViewModel cloud,
        SchedulerViewModel scheduler,
        LogsViewModel logs,
        EngineCatalog catalog,
        BackupRunController runner,
        UiActivity activity,
        StartupState startup,
        PortablePaths paths)
    {
        _send = send;
        _settings = settings;
        _jobs = jobs;
        _cloud = cloud;
        _scheduler = scheduler;
        _logs = logs;
        _catalog = catalog;
        _runner = runner;
        _activity = activity;
        _startup = startup;
        _paths = paths;
        Sections = NavigationItem.CreateAll();
        SelectedNavigation = Sections[0];
        _activity.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(UiActivity.IsRunning))
                RunAllCommand.NotifyCanExecuteChanged();
        };
        _jobs.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(JobsViewModel.JobCount) or nameof(JobsViewModel.EnabledJobCount) or nameof(JobsViewModel.HasLoaded))
            {
                OnPropertyChanged(nameof(JobCount));
                OnPropertyChanged(nameof(EnabledJobCount));
                RunAllCommand.NotifyCanExecuteChanged();
            }
        };
    }

    /// <summary>Itens da barra lateral.</summary>
    public IReadOnlyList<NavigationItem> Sections { get; }

    /// <summary>Módulo de envio.</summary>
    public SendDeskViewModel Send => _send;

    /// <summary>Módulo de configurações.</summary>
    public SettingsViewModel Settings => _settings;

    /// <summary>Módulo de tarefas.</summary>
    public JobsViewModel Jobs => _jobs;

    /// <summary>Módulo do Google Drive.</summary>
    public CloudConfigViewModel Cloud => _cloud;

    /// <summary>Módulo de agendamento.</summary>
    public SchedulerViewModel Scheduler => _scheduler;

    /// <summary>Módulo de log e modelos.</summary>
    public LogsViewModel Logs => _logs;

    /// <summary>Aviso e ocupação compartilhados.</summary>
    public UiActivity Activity => _activity;

    /// <summary>Versão exibida no rodapé.</summary>
    public string AppVersion { get; } = typeof(MainWindowViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";

    /// <summary>Pasta em que o executável guarda config.json.</summary>
    public string PortableRoot => _paths.RootDirectory;

    /// <summary>Seção escolhida.</summary>
    [ObservableProperty]
    private NavigationItem? _selectedNavigation;

    /// <summary>Seção atual.</summary>
    [ObservableProperty]
    private AppSection _selectedSection = AppSection.Send;

    /// <summary>Quantidade de tarefas na memória.</summary>
    public int JobCount => _jobs.JobCount;

    /// <summary>Quantidade de tarefas habilitadas na memória.</summary>
    public int EnabledJobCount => _jobs.EnabledJobCount;

    /// <summary>Envio visível.</summary>
    public bool IsSendSelected => SelectedSection == AppSection.Send;

    /// <summary>Configurações visíveis.</summary>
    public bool IsSettingsSelected => SelectedSection == AppSection.Settings;

    /// <summary>Tarefas visíveis.</summary>
    public bool IsJobsSelected => SelectedSection == AppSection.Jobs;

    /// <summary>Google Drive visível.</summary>
    public bool IsCloudSelected => SelectedSection == AppSection.GoogleDrive;

    /// <summary>Agendamento visível.</summary>
    public bool IsScheduleSelected => SelectedSection == AppSection.Schedule;

    /// <summary>Registros visíveis.</summary>
    public bool IsLogsSelected => SelectedSection == AppSection.Logs;

    /// <summary>Carrega os quatro módulos quando a janela abre.</summary>
    [RelayCommand]
    private async Task InitializeAsync()
    {
        if (!string.IsNullOrWhiteSpace(_startup.PortableStorageError))
            _activity.Error(_startup.PortableStorageError);

        await _catalog.ReloadAsync();
        await _settings.LoadAsync();
        await _send.LoadAsync();
        await _jobs.LoadAsync();
        await _cloud.LoadAsync();
        await _scheduler.LoadAsync();
        await _logs.RefreshLogsAsync();

        if (!string.IsNullOrWhiteSpace(_catalog.Error) && _activity.Kind != NoticeKind.Error)
            _activity.Error(_catalog.Error);
        else if (_activity.Kind != NoticeKind.Error)
            _activity.Info($"{JobCount} tarefa(s), {EnabledJobCount} habilitada(s).");
    }

    /// <summary>Salva as tarefas da tela e executa as habilitadas.</summary>
    [RelayCommand(CanExecute = nameof(CanRunAll))]
    private async Task RunAllAsync()
    {
        if (!await _jobs.SaveCoreAsync())
            return;

        await _runner.RunAsync(null);
    }

    partial void OnSelectedNavigationChanged(NavigationItem? value)
    {
        if (value is null)
            return;

        SelectedSection = value.Section;
        if (value.Section == AppSection.Send)
            _ = _send.LoadAsync();

        if (value.Section == AppSection.Settings)
            _ = _settings.LoadAsync();

        if (value.Section == AppSection.GoogleDrive)
            _ = _cloud.LoadAsync();

        if (value.Section == AppSection.Schedule)
            _ = _scheduler.RefreshStatusAsync();

        if (value.Section == AppSection.Logs)
            _ = _logs.RefreshLogsAsync();
    }

    partial void OnSelectedSectionChanged(AppSection value)
    {
        OnPropertyChanged(nameof(IsSendSelected));
        OnPropertyChanged(nameof(IsSettingsSelected));
        OnPropertyChanged(nameof(IsJobsSelected));
        OnPropertyChanged(nameof(IsCloudSelected));
        OnPropertyChanged(nameof(IsScheduleSelected));
        OnPropertyChanged(nameof(IsLogsSelected));
    }

    private bool CanRunAll() => _jobs.HasLoaded && _activity.IsIdle;
}
