using System.ComponentModel;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.UI.Hosting;
using CloudBackup.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Casca da janela: navegação, status e a execução de todos os backups habilitados.
/// </summary>
public partial class MainWindowViewModel : ObservableObject
{
    private readonly HomeViewModel _home;
    private readonly HelpViewModel _help;
    private readonly UpdateViewModel _update;
    private readonly RestoreViewModel _restore;
    private readonly DbRestoreViewModel _dbRestore;
    private readonly MachinesViewModel _machines;
    private readonly LogCleanupViewModel _cleanup;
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
    private readonly IDesktopInteraction _updateDesktop;

    /// <summary>Cria a casca com os quatro módulos.</summary>
    public MainWindowViewModel(
        HomeViewModel home,
        HelpViewModel help,
        UpdateViewModel update,
        RestoreViewModel restore,
        LogCleanupViewModel cleanup,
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
        PortablePaths paths,
        IDesktopInteraction desktop,
        DbRestoreViewModel dbRestore,
        MachinesViewModel machines)
    {
        _machines = machines;
        _dbRestore = dbRestore;
        _updateDesktop = desktop;
        _home = home;
        _help = help;
        _update = update;
        _restore = restore;
        _cleanup = cleanup;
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
        Groups = NavigationGroup.CreateAll();
        Sections = Groups.SelectMany(group => group.Items).ToList();
        SelectedNavigation = Sections[0];
        _home.NavigateRequested += (_, section) => NavigateTo(section);
        _help.NavigateRequested += (_, section) => NavigateTo(section);
        _update.ConfirmCloseAsync = ConfirmCloseForUpdateAsync;
        _update.AvailabilityChanged += (_, available) =>
        {
            var item = Sections.FirstOrDefault(candidate => candidate.Section == AppSection.Update);
            if (item is not null)
                item.Badge = available ? "Nova" : null;
        };
        _home.PropertyChanged += (_, _) => RefreshStepStatus();
        _machines.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(MachinesViewModel.AlertSummary))
                return;

            _home.MachineAlert = _machines.AlertSummary;
            var item = Sections.FirstOrDefault(candidate => candidate.Section == AppSection.Machines);
            if (item is not null)
                item.Badge = _machines.HasAlerts ? _machines.Alerts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        };
        _activity.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(UiActivity.IsRunning))
            {
                RunAllCommand.NotifyCanExecuteChanged();
                if (!_activity.IsRunning)
                    _home.Refresh();
            }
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

    /// <summary>Itens da barra lateral, em ordem.</summary>
    public IReadOnlyList<NavigationItem> Sections { get; }

    /// <summary>Grupos da barra lateral, com seta para abrir e fechar.</summary>
    public IReadOnlyList<NavigationGroup> Groups { get; }

    /// <summary>Módulo de ajuda.</summary>
    public HelpViewModel Help => _help;

    /// <summary>Atualização do sistema.</summary>
    public UpdateViewModel Update => _update;

    /// <summary>Atualizar visível.</summary>
    public bool IsUpdateSelected => SelectedSection == AppSection.Update;

    /// <summary>O fechamento já foi confirmado (pela atualização); a janela não pergunta de novo.</summary>
    public bool SkipClosePrompt { get; private set; }

    private async Task<bool> ConfirmCloseForUpdateAsync()
    {
        var unsaved = UnsavedEditors();
        if (unsaved.Count > 0)
        {
            var names = string.Join(", ", unsaved.Select(editor => editor.SectionName));
            var choice = await _updateDesktop.ChooseAsync(
                "Alterações não salvas",
                "Há alterações não salvas em: " + names + ". O programa vai fechar para atualizar.",
                ["Salvar e atualizar", "Atualizar sem salvar", "Voltar"]);
            if (choice == 2 || choice < 0)
                return false;

            if (choice == 0)
            {
                foreach (var editor in unsaved)
                {
                    if (!await editor.SaveChangesAsync())
                        return false;
                }
            }
        }

        SkipClosePrompt = true;
        return true;
    }

    /// <summary>Ajuda visível.</summary>
    public bool IsHelpSelected => SelectedSection == AppSection.Help;

    /// <summary>Abre um módulo clicado na barra lateral.</summary>
    [RelayCommand]
    private void OpenSection(NavigationItem? item)
    {
        if (item is not null)
            SelectedNavigation = item;
    }

    /// <summary>Abre um módulo pelo nome (usado pelos blocos do Início).</summary>
    [RelayCommand]
    private void OpenModule(AppSection section) => NavigateTo(section);

    private void RefreshStepStatus()
    {
        foreach (var item in Sections)
        {
            item.IsDone = item.Section switch
            {
                AppSection.GoogleDrive => _home.DriveDone,
                AppSection.Jobs => _home.JobsDone,
                AppSection.Schedule => _home.ScheduleDone,
                _ => item.IsDone
            };
        }
    }

    /// <summary>Aba de restauração.</summary>
    public RestoreViewModel Restore => _restore;

    /// <summary>Ferramenta Restaurar banco.</summary>
    public DbRestoreViewModel DbRestore => _dbRestore;

    /// <summary>Restaurar banco visível.</summary>
    public bool IsDbRestoreSelected => SelectedSection == AppSection.DbRestore;

    /// <summary>Situação das máquinas.</summary>
    public MachinesViewModel Machines => _machines;

    /// <summary>Situação das máquinas visível.</summary>
    public bool IsMachinesSelected => SelectedSection == AppSection.Machines;

    /// <summary>Aba de limpeza de logs.</summary>
    public LogCleanupViewModel Cleanup => _cleanup;

    /// <summary>Restaurar visível.</summary>
    public bool IsRestoreSelected => SelectedSection == AppSection.Restore;

    /// <summary>Limpeza visível.</summary>
    public bool IsCleanupSelected => SelectedSection == AppSection.LogCleanup;

    /// <summary>Abas com formulário que podem ter alterações pendentes.</summary>
    public IReadOnlyList<IUnsavedChanges> Editors => [_cloud, _jobs, _scheduler, _cleanup, _settings, _settings.CommandTemplates];

    /// <summary>Abas com alterações ainda não gravadas.</summary>
    public IReadOnlyList<IUnsavedChanges> UnsavedEditors() => Editors.Where(editor => editor.HasUnsavedChanges).ToList();

    /// <summary>Tela inicial.</summary>
    public HomeViewModel Home => _home;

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
    private AppSection _selectedSection = AppSection.Home;

    /// <summary>Quantidade de tarefas na memória.</summary>
    public int JobCount => _jobs.JobCount;

    /// <summary>Quantidade de tarefas habilitadas na memória.</summary>
    public int EnabledJobCount => _jobs.EnabledJobCount;

    /// <summary>Início visível.</summary>
    public bool IsHomeSelected => SelectedSection == AppSection.Home;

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
        await _cleanup.LoadAsync();
        await _logs.RefreshLogsAsync();
        _home.Refresh();
        _update.AnnounceFinishedUpdate();

        if (!string.IsNullOrWhiteSpace(_catalog.Error) && _activity.Kind != NoticeKind.Error)
            _activity.Error(_catalog.Error);
        else if (_activity.Kind != NoticeKind.Error)
            _activity.Info(_home.AllDone
                ? "Pronto. Os backups ligados rodam no horário agendado."
                : "Bem-vindo. Siga os passos da tela Início para deixar o backup automático.");

        // Procura atualização em segundo plano; sem internet, só a tela Atualizar sistema mostra o erro.
        _ = _update.CheckInBackgroundAsync();

        // Só com a conta conectada: sem autorização, consultar o Drive abriria o navegador sem ninguém pedir.
        if (_home.DriveDone)
            _ = _machines.CheckAsync(quiet: true);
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
        foreach (var item in Sections)
            item.IsSelected = ReferenceEquals(item, value);
        var group = Groups.FirstOrDefault(candidate => candidate.Items.Contains(value));
        if (group is not null)
            group.IsExpanded = true;

        if (value.Section == AppSection.Home)
            _home.Refresh();

        if (value.Section == AppSection.Send)
            _ = _send.LoadAsync();

        // Recarregar só quando não há edição pendente, para não apagar o que o usuário digitou.
        if (value.Section == AppSection.Settings && !_settings.HasUnsavedChanges && !_settings.CommandTemplates.HasUnsavedChanges)
            _ = _settings.LoadAsync();

        if (value.Section == AppSection.GoogleDrive && !_cloud.HasUnsavedChanges)
            _ = _cloud.LoadAsync();

        if (value.Section == AppSection.LogCleanup)
        {
            if (_cleanup.HasUnsavedChanges)
                _ = _cleanup.RefreshStatusAsync();
            else
                _ = _cleanup.LoadAsync();
        }

        if (value.Section == AppSection.Schedule)
            _ = _scheduler.RefreshStatusAsync();

        if (value.Section == AppSection.Logs)
            _ = _logs.RefreshLogsAsync();

        if (value.Section == AppSection.DbRestore)
            _ = _dbRestore.LoadAsync();

        if (value.Section == AppSection.Machines)
            _ = _home.DriveDone ? _machines.CheckAsync(quiet: true) : _machines.LoadHistoryAsync();
    }

    partial void OnSelectedSectionChanged(AppSection value)
    {
        OnPropertyChanged(nameof(IsHomeSelected));
        OnPropertyChanged(nameof(IsHelpSelected));
        OnPropertyChanged(nameof(IsUpdateSelected));
        OnPropertyChanged(nameof(IsRestoreSelected));
        OnPropertyChanged(nameof(IsDbRestoreSelected));
        OnPropertyChanged(nameof(IsCleanupSelected));
        OnPropertyChanged(nameof(IsMachinesSelected));
        OnPropertyChanged(nameof(IsSendSelected));
        OnPropertyChanged(nameof(IsSettingsSelected));
        OnPropertyChanged(nameof(IsJobsSelected));
        OnPropertyChanged(nameof(IsCloudSelected));
        OnPropertyChanged(nameof(IsScheduleSelected));
        OnPropertyChanged(nameof(IsLogsSelected));
    }

    private void NavigateTo(AppSection section)
    {
        var target = Sections.FirstOrDefault(item => item.Section == section);
        if (target is not null)
            SelectedNavigation = target;
    }

    private bool CanRunAll() => _jobs.HasLoaded && _activity.IsIdle;
}
