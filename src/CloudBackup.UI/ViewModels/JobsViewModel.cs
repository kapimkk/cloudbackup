using System.Collections.ObjectModel;
using System.ComponentModel;
using CloudBackup.Application.Dtos;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
using CloudBackup.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Lista e formulário das tarefas. Salvar grava só a seção de tarefas.
/// </summary>
public partial class JobsViewModel : ObservableObject, IUnsavedChanges
{
    private readonly ConfigSectionStore _store;
    private readonly IDesktopInteraction _desktop;
    private readonly EngineCatalog _catalog;
    private readonly BackupRunController _runner;
    private readonly IDatabaseDiscoveryService _discovery;
    private readonly UiActivity _activity;
    private readonly IBackupHistoryStore? _history;

    /// <summary>Cria o módulo de tarefas.</summary>
    public JobsViewModel(
        ConfigSectionStore store,
        IDesktopInteraction desktop,
        EngineCatalog catalog,
        BackupRunController runner,
        IDatabaseDiscoveryService discovery,
        UiActivity activity,
        IBackupHistoryStore? history = null)
    {
        _history = history;
        _store = store;
        _desktop = desktop;
        _catalog = catalog;
        _runner = runner;
        _discovery = discovery;
        _activity = activity;
        _catalog.Reloaded += (_, _) => ApplyEngines();
        _activity.PropertyChanged += OnActivityChanged;
    }

    /// <summary>Tarefas editáveis.</summary>
    public ObservableCollection<BackupJobItemViewModel> Jobs { get; } = [];

    /// <summary>Tarefa aberta no formulário.</summary>
    [ObservableProperty]
    private BackupJobItemViewModel? _selectedJob;

    /// <summary>Verdadeiro depois de uma leitura bem-sucedida.</summary>
    [ObservableProperty]
    private bool _hasLoaded;

    /// <summary>A lista de bancos está sendo consultada.</summary>
    [ObservableProperty]
    private bool _isFetchingDatabases;

    /// <summary>Resultado da última consulta de bancos.</summary>
    [ObservableProperty]
    private string _databaseStatus = string.Empty;

    /// <summary>Quantidade de tarefas na memória.</summary>
    public int JobCount => Jobs.Count;

    /// <summary>Quantidade de tarefas habilitadas na memória.</summary>
    public int EnabledJobCount => Jobs.Count(job => job.IsEnabled);

    /// <summary>Há uma tarefa selecionada.</summary>
    public bool HasSelectedJob => SelectedJob is not null;

    /// <summary>A lista está vazia.</summary>
    public bool ShowEmptyJobs => Jobs.Count == 0;

    private string _saved = string.Empty;

    /// <inheritdoc />
    public string SectionName => "Backups";

    /// <inheritdoc />
    public bool HasUnsavedChanges => HasLoaded && _saved.Length > 0 && Snapshot() != _saved;

    /// <inheritdoc />
    public Task<bool> SaveChangesAsync() => SaveCoreAsync();

    private string Snapshot()
    {
        if (!TryBuildJobs(out var jobs, out _))
            return "invalid:" + Guid.NewGuid();

        return System.Text.Json.JsonSerializer.Serialize(jobs);
    }

    /// <summary>Lê as tarefas do config.json.</summary>
    public async Task LoadAsync()
    {
        var (config, error) = await _store.LoadAsync();
        if (config is null)
        {
            HasLoaded = false;
            _activity.Error(error ?? "Não foi possível carregar as tarefas.");
            return;
        }

        var previousId = SelectedJob?.Id;
        Replace(config.BackupJobs.Select(BackupJobItemViewModel.FromDto));
        SelectedJob = Jobs.FirstOrDefault(job => string.Equals(job.Id, previousId, StringComparison.OrdinalIgnoreCase))
            ?? Jobs.FirstOrDefault();
        ApplyEngines();
        HasLoaded = true;
        _saved = Snapshot();
        await RefreshHistoryAsync();
    }

    /// <summary>Mostra em cada backup quanto tempo e espaço a última execução usou.</summary>
    public async Task RefreshHistoryAsync()
    {
        if (_history is null)
            return;

        var entries = await _history.ReadAsync();
        foreach (var job in Jobs)
        {
            var index = -1;
            for (var candidate = 0; candidate < entries.Count && index < 0; candidate++)
            {
                if (string.Equals(entries[candidate].JobId, job.Id, StringComparison.OrdinalIgnoreCase))
                    index = candidate;
            }

            job.LastRunText = index < 0
                ? string.Empty
                : MachinesViewModel.When(entries[index].StartedAt) + " · " + HistoryRow.Describe(entries[index], HistoryRow.PreviousSize(entries, index));
        }
    }

    /// <summary>Acrescenta uma tarefa desligada.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void AddJob()
    {
        var job = Attach(BackupJobItemViewModel.CreateNew());
        job.SetEngines(_catalog.Engines.ToList());
        Jobs.Add(job);
        SelectedJob = job;
        NotifyCounts();
        _activity.Info("Tarefa adicionada. Salve para gravar config.json.");
    }

    /// <summary>Duplica a tarefa selecionada.</summary>
    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private void DuplicateJob()
    {
        if (SelectedJob is null)
            return;

        var copy = Attach(SelectedJob.Duplicate());
        var index = Jobs.IndexOf(SelectedJob);
        Jobs.Insert(Math.Min(index + 1, Jobs.Count), copy);
        SelectedJob = copy;
        NotifyCounts();
        _activity.Info("Cópia criada na lista. Salve para gravar config.json.");
    }

    /// <summary>Remove a tarefa selecionada da lista.</summary>
    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private void DeleteJob()
    {
        if (SelectedJob is null)
            return;

        var removed = SelectedJob;
        removed.PropertyChanged -= OnJobPropertyChanged;
        var index = Jobs.IndexOf(removed);
        Jobs.Remove(removed);
        SelectedJob = Jobs.Count == 0 ? null : Jobs[Math.Clamp(index, 0, Jobs.Count - 1)];
        NotifyCounts();
        _activity.Info("Tarefa removida da lista. Salve para gravar config.json.");
    }

    /// <summary>Grava as tarefas no config.json sem mexer no Drive nem no agendamento.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task SaveAsync()
    {
        await SaveCoreAsync();
    }

    /// <summary>Abre o seletor de pastas e acrescenta os caminhos.</summary>
    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private async Task AddFolderAsync()
    {
        if (SelectedJob is null)
            return;

        var paths = await _desktop.PickFoldersAsync();
        foreach (var path in paths)
            SelectedJob.AddPath(path);
    }

    /// <summary>Consulta o servidor e completa a lista de bancos da tarefa aberta.</summary>
    [RelayCommand(CanExecute = nameof(CanRefreshDatabases))]
    private async Task RefreshDatabasesAsync()
    {
        if (SelectedJob is null)
            return;

        try
        {
            IsFetchingDatabases = true;
            DatabaseStatus = "Consultando o servidor...";
            var names = await _discovery.FetchAvailableDatabasesAsync(SelectedJob.ToConnectionConfig());
            SelectedJob.MergeDiscoveredDatabases(names);
            DatabaseStatus = names.Count == 1
                ? "1 banco encontrado."
                : names.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " bancos encontrados.";
        }
        catch (OperationCanceledException)
        {
            DatabaseStatus = "A consulta dos bancos foi cancelada.";
        }
        catch (Exception exception)
        {
            DatabaseStatus = exception.Message;
        }
        finally
        {
            IsFetchingDatabases = false;
        }
    }

    /// <summary>Marca todos os bancos da lista.</summary>
    [RelayCommand(CanExecute = nameof(CanChangeDatabaseSelection))]
    private void SelectAllDatabases() => SelectedJob?.SetAllDatabases(true);

    /// <summary>Desmarca todos os bancos da lista.</summary>
    [RelayCommand(CanExecute = nameof(CanChangeDatabaseSelection))]
    private void UnselectAllDatabases() => SelectedJob?.SetAllDatabases(false);

    /// <summary>Inclui um nome digitado quando o servidor não está acessível.</summary>
    [RelayCommand(CanExecute = nameof(CanChangeDatabaseSelection))]
    private void AddCustomDatabase()
    {
        if (SelectedJob is null)
            return;

        SelectedJob.AddDatabase(SelectedJob.CustomDatabaseName);
        SelectedJob.CustomDatabaseName = string.Empty;
        DatabaseStatus = "Banco acrescentado à lista.";
    }

    /// <summary>Abre o seletor de arquivos e acrescenta os caminhos.</summary>
    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private async Task AddFilesAsync()
    {
        if (SelectedJob is null)
            return;

        var paths = await _desktop.PickFilesAsync();
        foreach (var path in paths)
            SelectedJob.AddPath(path);
    }

    /// <summary>
    /// Aplica o PostgreSQL local às tarefas na memória, sem reler o disco,
    /// para não perder edições de tarefas ainda não salvas.
    /// </summary>
    public Task ApplyPostgresAsync(WorkspaceSettingsDto workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        if (!HasLoaded)
            return LoadAsync();

        var wasClean = !HasUnsavedChanges;

        foreach (var job in Jobs)
        {
            if (!job.IsDatabaseJob || string.IsNullOrWhiteSpace(job.EngineKey))
                continue;

            if (!job.EngineKey.Equals("postgres", StringComparison.OrdinalIgnoreCase)
                && !job.EngineKey.Equals("postgresql", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            job.Host = workspace.PostgresHost;
            job.Port = workspace.PostgresPort;
            job.Username = workspace.PostgresUsername;
            job.Password = workspace.PostgresPassword;
        }

        if (wasClean)
            _saved = Snapshot();

        return Task.CompletedTask;
    }

    /// <summary>Salva e executa só a tarefa informada.</summary>
    public async Task RunJobAsync(BackupJobItemViewModel job)
    {
        ArgumentNullException.ThrowIfNull(job);
        SelectedJob = job;
        if (!await SaveCoreAsync())
            return;

        await _runner.RunAsync(job.Id);
    }

    /// <summary>Salva e devolve falso quando a validação recusa o documento.</summary>
    public async Task<bool> SaveCoreAsync()
    {
        if (!TryBuildJobs(out var jobs, out var error))
        {
            _activity.Error(error ?? "As tarefas ainda não podem ser salvas.");
            return false;
        }

        try
        {
            _activity.IsRunning = true;
            _activity.Info("Salvando tarefas em config.json...");
            var (config, loadError) = await _store.LoadAsync();
            if (config is null)
            {
                _activity.Error(loadError ?? "Não foi possível reler config.json.");
                return false;
            }

            config.BackupJobs = jobs;
            var saved = await _store.SaveAsync(config);
            if (!saved.Success)
            {
                _activity.Error(saved.Message);
                return false;
            }

            HasLoaded = true;
            _saved = Snapshot();
            _activity.Success("Tarefas gravadas em config.json.");
            return true;
        }
        catch (Exception exception)
        {
            _activity.Error(exception.Message);
            return false;
        }
        finally
        {
            _activity.IsRunning = false;
        }
    }

    private BackupJobItemViewModel? _watchedJob;

    partial void OnSelectedJobChanged(BackupJobItemViewModel? value)
    {
        if (_watchedJob is not null)
            _watchedJob.PropertyChanged -= OnSelectedJobDetailsChanged;

        _watchedJob = value;
        if (value is not null)
            value.PropertyChanged += OnSelectedJobDetailsChanged;

        OnPropertyChanged(nameof(HasSelectedJob));
        DuplicateJobCommand.NotifyCanExecuteChanged();
        DeleteJobCommand.NotifyCanExecuteChanged();
        AddFolderCommand.NotifyCanExecuteChanged();
        AddFilesCommand.NotifyCanExecuteChanged();
        RefreshDatabasesCommand.NotifyCanExecuteChanged();
        SelectAllDatabasesCommand.NotifyCanExecuteChanged();
        UnselectAllDatabasesCommand.NotifyCanExecuteChanged();
        AddCustomDatabaseCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsFetchingDatabasesChanged(bool value)
    {
        RefreshDatabasesCommand.NotifyCanExecuteChanged();
        SelectAllDatabasesCommand.NotifyCanExecuteChanged();
        UnselectAllDatabasesCommand.NotifyCanExecuteChanged();
        AddCustomDatabaseCommand.NotifyCanExecuteChanged();
    }

    private bool CanEdit() => HasLoaded && _activity.IsIdle;

    private bool CanEditSelection() => CanEdit() && SelectedJob is not null;

    private bool CanRefreshDatabases()
    {
        return CanEditSelection()
            && !IsFetchingDatabases
            && SelectedJob!.IsDatabaseJob;
    }

    private bool CanChangeDatabaseSelection()
    {
        return CanRefreshDatabases() && !SelectedJob!.BackupAllDatabases;
    }

    private void ApplyEngines()
    {
        var engines = _catalog.Engines.ToList();
        foreach (var job in Jobs)
            job.SetEngines(engines);
    }

    private bool TryBuildJobs(out List<BackupJobDto> jobs, out string? error)
    {
        jobs = new List<BackupJobDto>(Jobs.Count);
        foreach (var job in Jobs)
        {
            if (!job.TryCreateDto(out var dto, out var jobError))
            {
                error = jobError;
                return false;
            }

            jobs.Add(dto);
        }

        error = null;
        return true;
    }

    private void Replace(IEnumerable<BackupJobItemViewModel> jobs)
    {
        foreach (var existing in Jobs)
            existing.PropertyChanged -= OnJobPropertyChanged;

        Jobs.Clear();
        foreach (var job in jobs)
            Jobs.Add(Attach(job));

        NotifyCounts();
    }

    private BackupJobItemViewModel Attach(BackupJobItemViewModel job)
    {
        job.BindRun(RunJobAsync);
        job.PropertyChanged += OnJobPropertyChanged;
        return job;
    }

    private void OnSelectedJobDetailsChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(BackupJobItemViewModel.BackupAllDatabases) or nameof(BackupJobItemViewModel.IsDatabaseJob))
        {
            RefreshDatabasesCommand.NotifyCanExecuteChanged();
            SelectAllDatabasesCommand.NotifyCanExecuteChanged();
            UnselectAllDatabasesCommand.NotifyCanExecuteChanged();
            AddCustomDatabaseCommand.NotifyCanExecuteChanged();
        }
    }

    private void OnJobPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(BackupJobItemViewModel.IsEnabled))
            OnPropertyChanged(nameof(EnabledJobCount));
    }

    private void OnActivityChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(UiActivity.IsRunning))
        {
            SaveCommand.NotifyCanExecuteChanged();
            AddJobCommand.NotifyCanExecuteChanged();
            DuplicateJobCommand.NotifyCanExecuteChanged();
            DeleteJobCommand.NotifyCanExecuteChanged();
            AddFolderCommand.NotifyCanExecuteChanged();
            AddFilesCommand.NotifyCanExecuteChanged();
            RefreshDatabasesCommand.NotifyCanExecuteChanged();
            SelectAllDatabasesCommand.NotifyCanExecuteChanged();
            UnselectAllDatabasesCommand.NotifyCanExecuteChanged();
            AddCustomDatabaseCommand.NotifyCanExecuteChanged();
            if (_activity.IsIdle)
                _ = RefreshHistoryAsync();
        }
    }

    private void NotifyCounts()
    {
        OnPropertyChanged(nameof(JobCount));
        OnPropertyChanged(nameof(EnabledJobCount));
        OnPropertyChanged(nameof(ShowEmptyJobs));
        OnPropertyChanged(nameof(HasSelectedJob));
    }
}
