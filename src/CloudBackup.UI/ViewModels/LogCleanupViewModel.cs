using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CloudBackup.Application.Dtos;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Scheduling;
using CloudBackup.Infrastructure.Cleanup;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.Infrastructure.Security;
using CloudBackup.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>Um formato de arquivo que pode ser marcado.</summary>
public partial class FileFormatOption : ObservableObject
{
    /// <summary>Cria a opção.</summary>
    public FileFormatOption(string pattern, string label)
    {
        Pattern = pattern;
        Label = label;
    }

    /// <summary>Padrão gravado (.log, *.log.*).</summary>
    public string Pattern { get; }

    /// <summary>Texto da caixa.</summary>
    public string Label { get; }

    /// <summary>Marcado.</summary>
    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>Regra de limpeza editável.</summary>
public partial class LogCleanupRuleItem : ObservableObject
{
    /// <summary>Formatos comuns oferecidos como caixas.</summary>
    public static readonly (string Pattern, string Label)[] CommonFormats =
    [
        (".log", ".log"),
        ("*.log.*", ".log.1, .log.2... (rotacionados)"),
        (".txt", ".txt"),
        (".out", ".out"),
        (".err", ".err"),
        (".gz", ".gz"),
        (".zip", ".zip"),
        (".bak", ".bak"),
        (".old", ".old"),
        (".tmp", ".tmp"),
        (".trc", ".trc")
    ];

    /// <summary>Cria a regra com as caixas de formato.</summary>
    public LogCleanupRuleItem()
    {
        Formats = CommonFormats.Select(format => new FileFormatOption(format.Pattern, format.Label)).ToList();
        foreach (var format in Formats)
            format.PropertyChanged += (_, _) => OnPropertyChanged(nameof(FormatsSummary));
    }

    /// <summary>Identificador.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>Nome.</summary>
    [ObservableProperty]
    private string _name = "Nova limpeza";

    /// <summary>Ligada.</summary>
    [ObservableProperty]
    private bool _isEnabled = true;

    /// <summary>Pasta.</summary>
    [ObservableProperty]
    private string _folderPath = string.Empty;

    /// <summary>Idade mínima em dias.</summary>
    [ObservableProperty]
    private decimal? _olderThanDays = 30;

    /// <summary>Inclui subpastas.</summary>
    [ObservableProperty]
    private bool _includeSubfolders = true;

    /// <summary>Remove subpastas vazias.</summary>
    [ObservableProperty]
    private bool _deleteEmptyFolders;

    /// <summary>Outros formatos, separados por vírgula.</summary>
    [ObservableProperty]
    private string _customFormats = string.Empty;

    /// <summary>Caixas de formato.</summary>
    public IReadOnlyList<FileFormatOption> Formats { get; }

    /// <summary>Resumo para a lista.</summary>
    public string FormatsSummary
    {
        get
        {
            var patterns = Patterns();
            return patterns.Count == 0 ? "nenhum formato" : string.Join(" ", patterns);
        }
    }

    /// <summary>Linha da lista.</summary>
    public string Detail => (string.IsNullOrWhiteSpace(FolderPath) ? "(sem pasta)" : FolderPath) + " · mais de " + (OlderThanDays ?? 0).ToString("0", CultureInfo.InvariantCulture) + " dias";

    partial void OnFolderPathChanged(string value) => OnPropertyChanged(nameof(Detail));

    partial void OnOlderThanDaysChanged(decimal? value) => OnPropertyChanged(nameof(Detail));

    partial void OnCustomFormatsChanged(string value) => OnPropertyChanged(nameof(FormatsSummary));

    /// <summary>Formatos marcados e digitados, já normalizados.</summary>
    public List<string> Patterns()
    {
        var list = Formats.Where(format => format.IsSelected).Select(format => format.Pattern).ToList();
        list.AddRange((CustomFormats ?? string.Empty)
            .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(LogCleanupRule.NormalizePattern)
            .Where(pattern => pattern.Length > 0));
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Regra do domínio.</summary>
    public LogCleanupRule ToRule()
    {
        var days = OlderThanDays is decimal value && value == decimal.Truncate(value) ? (int)value : 0;
        var rule = new LogCleanupRule
        {
            Id = Id,
            Name = Name?.Trim() ?? string.Empty,
            IsEnabled = IsEnabled,
            FolderPath = FolderPath?.Trim() ?? string.Empty,
            Extensions = Patterns(),
            OlderThanDays = days,
            IncludeSubfolders = IncludeSubfolders,
            DeleteEmptyFolders = DeleteEmptyFolders
        };
        rule.Normalize();
        return rule;
    }

    /// <summary>DTO do config.json.</summary>
    public LogCleanupRuleDto ToDto()
    {
        var rule = ToRule();
        return new LogCleanupRuleDto
        {
            Id = rule.Id,
            Name = rule.Name,
            IsEnabled = rule.IsEnabled,
            FolderPath = rule.FolderPath,
            Extensions = rule.Extensions,
            OlderThanDays = rule.OlderThanDays,
            IncludeSubfolders = rule.IncludeSubfolders,
            DeleteEmptyFolders = rule.DeleteEmptyFolders
        };
    }

    /// <summary>Cria a partir do config.json.</summary>
    public static LogCleanupRuleItem FromDto(LogCleanupRuleDto dto)
    {
        var item = new LogCleanupRuleItem
        {
            Id = string.IsNullOrWhiteSpace(dto.Id) ? Guid.NewGuid().ToString() : dto.Id,
            Name = dto.Name ?? string.Empty,
            IsEnabled = dto.IsEnabled,
            FolderPath = dto.FolderPath ?? string.Empty,
            OlderThanDays = dto.OlderThanDays,
            IncludeSubfolders = dto.IncludeSubfolders,
            DeleteEmptyFolders = dto.DeleteEmptyFolders
        };

        var custom = new List<string>();
        foreach (var pattern in (dto.Extensions ?? []).Select(LogCleanupRule.NormalizePattern))
        {
            var match = item.Formats.FirstOrDefault(format => string.Equals(format.Pattern, pattern, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                match.IsSelected = true;
            else if (pattern.Length > 0)
                custom.Add(pattern);
        }

        item.CustomFormats = string.Join(", ", custom);
        return item;
    }

    /// <summary>Texto para detectar alterações.</summary>
    public string Snapshot()
    {
        var rule = ToRule();
        return string.Join("|", rule.Id, rule.Name, rule.IsEnabled, rule.FolderPath, string.Join(",", rule.Extensions), rule.OlderThanDays, rule.IncludeSubfolders, rule.DeleteEmptyFolders);
    }
}

/// <summary>
/// Aba de limpeza de logs: regras, simulação, limpeza na hora e agendamento próprio.
/// </summary>
public partial class LogCleanupViewModel : ObservableObject, IUnsavedChanges
{
    private readonly ConfigSectionStore _store;
    private readonly IDesktopInteraction _desktop;
    private readonly LogCleanupService _cleanup;
    private readonly ILogCleanupScheduler _scheduler;
    private readonly PortablePaths _paths;
    private readonly UiActivity _activity;
    private string _saved = string.Empty;

    /// <summary>Cria a aba.</summary>
    public LogCleanupViewModel(
        ConfigSectionStore store,
        IDesktopInteraction desktop,
        LogCleanupService cleanup,
        ILogCleanupScheduler scheduler,
        PortablePaths paths,
        UiActivity activity)
    {
        _store = store;
        _desktop = desktop;
        _cleanup = cleanup;
        _scheduler = scheduler;
        _paths = paths;
        _activity = activity;
        _activity.PropertyChanged += OnActivityChanged;
    }

    /// <summary>Regras.</summary>
    public ObservableCollection<LogCleanupRuleItem> Rules { get; } = [];

    /// <summary>Pastas de log encontradas neste computador.</summary>
    public ObservableCollection<LogFolderSuggestion> Suggestions { get; } = [];

    /// <summary>Sugestão escolhida na lista.</summary>
    [ObservableProperty]
    private LogFolderSuggestion? _selectedSuggestion;

    /// <summary>A última ação esbarrou em falta de permissão.</summary>
    [ObservableProperty]
    private bool _needsElevation;

    /// <summary>Texto de ajuda sobre permissão.</summary>
    [ObservableProperty]
    private string _elevationHelp = string.Empty;

    /// <summary>O app está rodando como administrador/root.</summary>
    public bool IsElevated => Elevation.IsElevated;

    /// <summary>Mostra o aviso de permissão.</summary>
    public bool ShowElevation => NeedsElevation && !string.IsNullOrEmpty(ElevationHelp);

    /// <summary>O botão de reabrir elevado faz sentido aqui.</summary>
    public bool CanOfferElevation => !Elevation.IsElevated;

    /// <summary>Linha sobre o nível de permissão atual.</summary>
    public string PrivilegeText => Elevation.IsElevated
        ? "Rodando como " + Elevation.PrivilegeName + ": a tarefa agendada também terá esse acesso."
        : "Rodando como usuário comum. Pastas do sistema podem exigir " + Elevation.PrivilegeName + ".";

    /// <summary>Há sugestões.</summary>
    public bool HasSuggestions => Suggestions.Count > 0;

    /// <summary>Horário da limpeza automática.</summary>
    public ScheduleFormViewModel Schedule { get; } = new();

    /// <summary>Regra aberta.</summary>
    [ObservableProperty]
    private LogCleanupRuleItem? _selectedRule;

    /// <summary>Leitura feita.</summary>
    [ObservableProperty]
    private bool _hasLoaded;

    /// <summary>Resultado da última simulação ou limpeza.</summary>
    [ObservableProperty]
    private string _previewSummary = string.Empty;

    /// <summary>Primeiros arquivos encontrados na simulação.</summary>
    public ObservableCollection<string> PreviewFiles { get; } = [];

    /// <summary>Estado no agendador.</summary>
    [ObservableProperty]
    private string _scheduleStatus = "Consultando o agendador...";

    /// <summary>A tarefa existe no sistema.</summary>
    [ObservableProperty]
    private bool _isRegistered;

    /// <summary>A pasta do aplicativo mudou depois do registro.</summary>
    [ObservableProperty]
    private bool _pathMismatch;

    /// <summary>Nome do agendador.</summary>
    public string PlatformName => OperatingSystem.IsWindows()
        ? "Agendador de Tarefas do Windows"
        : OperatingSystem.IsLinux() ? "crontab do Linux" : "agendador não suportado";

    /// <summary>Há regra aberta.</summary>
    public bool HasSelectedRule => SelectedRule is not null;

    /// <summary>Lista vazia.</summary>
    public bool ShowEmpty => Rules.Count == 0;

    /// <summary>Há arquivos na simulação.</summary>
    public bool HasPreview => PreviewSummary.Length > 0;

    /// <inheritdoc />
    public string SectionName => "Limpeza de logs";

    /// <inheritdoc />
    public bool HasUnsavedChanges => HasLoaded && _saved.Length > 0 && Snapshot() != _saved;

    /// <summary>Lê as regras e consulta o agendador.</summary>
    public async Task LoadAsync()
    {
        var (config, error) = await _store.LoadAsync();
        if (config is null)
        {
            HasLoaded = false;
            _activity.Error(error ?? "Não foi possível carregar a limpeza de logs.");
            return;
        }

        var previous = SelectedRule?.Id;
        Rules.Clear();
        foreach (var rule in config.LogCleanup?.Rules ?? [])
            Rules.Add(LogCleanupRuleItem.FromDto(rule));
        Schedule.Apply(config.LogCleanup?.Schedule ?? new ScheduleSettingsDto { TimeOfDay = "03:00" });
        SelectedRule = Rules.FirstOrDefault(rule => rule.Id == previous) ?? Rules.FirstOrDefault();
        HasLoaded = true;
        _saved = Snapshot();
        LoadSuggestions();
        OnPropertyChanged(nameof(ShowEmpty));
        RefreshCommands();
        await RefreshStatusAsync();
    }

    /// <summary>Consulta o agendador do sistema.</summary>
    public async Task RefreshStatusAsync()
    {
        try
        {
            ApplyStatus(await _scheduler.GetStatusAsync());
        }
        catch (Exception exception)
        {
            ScheduleStatus = exception.Message;
            IsRegistered = false;
            PathMismatch = false;
        }
    }

    /// <summary>Procura de novo as pastas de log conhecidas.</summary>
    public void LoadSuggestions()
    {
        Suggestions.Clear();
        try
        {
            foreach (var suggestion in LogFolderLocator.Suggest(_paths.LogsDirectory))
                Suggestions.Add(suggestion);
        }
        catch (Exception exception)
        {
            _activity.Error("Não foi possível procurar pastas de log: " + exception.Message);
        }

        SelectedSuggestion = Suggestions.FirstOrDefault();
        OnPropertyChanged(nameof(HasSuggestions));
    }

    /// <summary>Cria uma regra já preenchida com a pasta sugerida.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void UseSuggestion()
    {
        if (SelectedSuggestion is not { } suggestion)
            return;

        var rule = new LogCleanupRuleItem { Name = UniqueName(suggestion.Name), FolderPath = suggestion.FolderPath };
        ApplyPatterns(rule, suggestion.Patterns);
        Rules.Add(rule);
        SelectedRule = rule;
        OnPropertyChanged(nameof(ShowEmpty));
        Preview();
        _activity.Info($"Regra criada para {suggestion.FolderPath}. {suggestion.Note} Confira a simulação e clique em Salvar e agendar.");
    }

    /// <summary>Reabre o programa como administrador (Windows) ou explica o sudo (Linux).</summary>
    [RelayCommand]
    private void RestartElevated()
    {
        if (Elevation.TryRestartElevated(out var message))
        {
            _desktop.CloseMainWindow();
            return;
        }

        _activity.Error(message);
    }

    /// <summary>Nova regra, já com os logs do aplicativo como sugestão.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void AddRule()
    {
        var rule = new LogCleanupRuleItem { Name = "Logs " + (Rules.Count + 1).ToString(CultureInfo.InvariantCulture) };
        rule.Formats[0].IsSelected = true;
        Rules.Add(rule);
        SelectedRule = rule;
        OnPropertyChanged(nameof(ShowEmpty));
        _activity.Info("Escolha a pasta e os formatos. Depois clique em Simular para conferir antes de salvar.");
    }

    /// <summary>Remove a regra aberta.</summary>
    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private async Task RemoveRuleAsync()
    {
        if (SelectedRule is null)
            return;

        var answer = await _desktop.ChooseAsync("Excluir regra", $"Excluir a regra '{SelectedRule.Name}'? Nenhum arquivo é apagado por isso.", ["Excluir", "Cancelar"]);
        if (answer != 0)
            return;

        var index = Rules.IndexOf(SelectedRule);
        Rules.Remove(SelectedRule);
        SelectedRule = Rules.Count == 0 ? null : Rules[Math.Clamp(index, 0, Rules.Count - 1)];
        OnPropertyChanged(nameof(ShowEmpty));
    }

    /// <summary>Escolhe a pasta.</summary>
    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private async Task PickFolderAsync()
    {
        if (SelectedRule is null)
            return;

        var folder = await _desktop.PickFolderAsync("Pasta com os logs");
        if (!string.IsNullOrWhiteSpace(folder))
            SelectedRule.FolderPath = folder;
    }

    /// <summary>Usa a pasta logs/ do próprio CloudBackup.</summary>
    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private void UseAppLogs()
    {
        if (SelectedRule is not null)
            SelectedRule.FolderPath = _paths.LogsDirectory;
    }

    /// <summary>Mostra o que seria apagado, sem apagar.</summary>
    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private void Preview()
    {
        if (SelectedRule is null)
            return;

        var result = _cleanup.Preview(SelectedRule.ToRule());
        ShowResult(result, simulation: true);
    }

    /// <summary>Apaga agora o que a regra aberta encontrar, depois de confirmar.</summary>
    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private async Task CleanNowAsync()
    {
        if (SelectedRule is null)
            return;

        var rule = SelectedRule.ToRule();
        var preview = _cleanup.Preview(rule);
        if (preview.Error is not null)
        {
            ShowResult(preview, simulation: true);
            _activity.Error("Não dá para limpar: " + preview.Error);
            return;
        }

        if (preview.Files == 0)
        {
            ShowResult(preview, simulation: true);
            _activity.Info("Nada para apagar com esta regra agora.");
            return;
        }

        var answer = await _desktop.ChooseAsync(
            "Apagar arquivos",
            $"Apagar {preview.Files} arquivo(s) ({LogCleanupService.FormatBytes(preview.Bytes)}) de {rule.FolderPath}? Eles não vão para a lixeira.",
            ["Apagar", "Cancelar"]);
        if (answer != 0)
            return;

        try
        {
            _activity.IsRunning = true;
            _activity.Info("Apagando arquivos antigos...");
            var result = await _cleanup.CleanAsync(rule);
            ShowResult(result, simulation: false);
            var run = new CleanupRunResult([result]);
            if (run.Succeeded)
                _activity.Success("Limpeza concluída: " + run.Summary(simulation: false));
            else
                _activity.Error("Limpeza com problema: " + run.Summary(simulation: false));
        }
        catch (Exception exception)
        {
            _activity.Error(exception.Message);
        }
        finally
        {
            _activity.IsRunning = false;
        }
    }

    /// <summary>Grava as regras e o horário e acerta o agendador do sistema.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task SaveAsync() => await SaveChangesAsync();

    /// <summary>Grava e já registra a limpeza automática no agendador.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task ActivateScheduleAsync()
    {
        if (!Rules.Any(rule => rule.IsEnabled))
        {
            _activity.Error("Crie ou ligue ao menos uma regra antes de agendar a limpeza.");
            return;
        }

        Schedule.Enabled = true;
        await SaveChangesAsync();
    }

    /// <summary>Tira a tarefa do agendador e mantém as regras.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task DeactivateScheduleAsync()
    {
        Schedule.Enabled = false;
        await SaveChangesAsync();
    }

    /// <inheritdoc />
    public async Task<bool> SaveChangesAsync()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in Rules)
        {
            var rule = item.ToRule();
            var errors = rule.Validate();
            if (errors.Count > 0)
            {
                SelectedRule = item;
                _activity.Error(errors[0]);
                return false;
            }

            if (!names.Add(rule.Name))
            {
                SelectedRule = item;
                _activity.Error($"Já existe uma regra chamada '{rule.Name}'.");
                return false;
            }
        }

        var schedule = Schedule.Build();
        schedule.Normalize();
        var scheduleErrors = schedule.Validate();
        if (scheduleErrors.Count > 0)
        {
            _activity.Error(scheduleErrors[0]);
            return false;
        }

        try
        {
            var (config, error) = await _store.LoadAsync();
            if (config is null)
            {
                _activity.Error(error ?? "Não foi possível reler config.json.");
                return false;
            }

            config.LogCleanup = new LogCleanupSettingsDto
            {
                Schedule = Schedule.ToDto(),
                Rules = Rules.Select(rule => rule.ToDto()).ToList()
            };
            var saved = await _store.SaveAsync(config);
            if (!saved.Success)
            {
                _activity.Error(saved.Message);
                return false;
            }

            _saved = Snapshot();
            await SyncSchedulerAsync();
            return true;
        }
        catch (Exception exception)
        {
            _activity.Error(exception.Message);
            return false;
        }
    }

    /// <summary>
    /// Deixa o agendador igual ao que foi salvo: liga, atualiza ou remove a tarefa.
    /// Antes de ligar, simula cada regra para avisar se a tarefa vai esbarrar em permissão.
    /// </summary>
    private async Task SyncSchedulerAsync()
    {
        try
        {
            _activity.IsRunning = true;
            if (Schedule.Enabled)
            {
                if (!Rules.Any(rule => rule.IsEnabled))
                {
                    _activity.Error("Limpeza gravada, mas nenhuma regra está ligada: a tarefa automática não foi criada.");
                    return;
                }

                var settings = Schedule.Build();
                settings.Normalize();
                await _scheduler.RegisterOrUpdateScheduleAsync(settings);

                var blocked = Rules.Where(rule => rule.IsEnabled)
                    .Select(rule => _cleanup.Preview(rule.ToRule()))
                    .Where(result => result.NeedsElevation || result.Error is not null)
                    .ToList();
                if (blocked.Count > 0)
                {
                    var first = blocked[0];
                    ShowElevationIfNeeded(first);
                    _activity.Error($"Limpeza agendada ({Schedule.Summary}), mas a regra '{first.RuleName}' vai falhar: {first.Error ?? Elevation.PermissionHint()}");
                }
                else
                {
                    _activity.Success($"Limpeza gravada e agendada no {PlatformName}: {Schedule.Summary}.");
                }
            }
            else if (IsRegistered)
            {
                await _scheduler.UnregisterScheduleAsync();
                _activity.Success("Limpeza gravada. A limpeza automática foi desligada; as regras continuam salvas.");
            }
            else
            {
                _activity.Success("Limpeza de logs gravada. Ela roda quando você clicar em Limpar agora, ou ligue Salvar e agendar.");
            }
        }
        catch (Exception exception)
        {
            NeedsElevation = !Elevation.IsElevated;
            ElevationHelp = Elevation.PermissionHint();
            _activity.Error("As regras foram gravadas, mas o agendador recusou: " + exception.Message);
        }
        finally
        {
            _activity.IsRunning = false;
        }

        await RefreshStatusAsync();
    }

    private void ShowElevationIfNeeded(CleanupRuleResult result)
    {
        NeedsElevation = result.NeedsElevation;
        ElevationHelp = result.NeedsElevation ? (result.IsPermissionError ? result.Error ?? Elevation.PermissionHint() : Elevation.PermissionHint(result.Denied.FirstOrDefault())) : string.Empty;
    }

    private string UniqueName(string name)
    {
        var candidate = name;
        var index = 2;
        while (Rules.Any(rule => string.Equals(rule.Name, candidate, StringComparison.OrdinalIgnoreCase)))
            candidate = name + " " + (index++).ToString(CultureInfo.InvariantCulture);
        return candidate;
    }

    private static void ApplyPatterns(LogCleanupRuleItem rule, IEnumerable<string> patterns)
    {
        var custom = new List<string>();
        foreach (var format in rule.Formats)
            format.IsSelected = false;
        foreach (var pattern in patterns.Select(LogCleanupRule.NormalizePattern))
        {
            var match = rule.Formats.FirstOrDefault(format => string.Equals(format.Pattern, pattern, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                match.IsSelected = true;
            else
                custom.Add(pattern);
        }

        rule.CustomFormats = string.Join(", ", custom);
    }

    partial void OnNeedsElevationChanged(bool value) => OnPropertyChanged(nameof(ShowElevation));

    partial void OnElevationHelpChanged(string value) => OnPropertyChanged(nameof(ShowElevation));

    partial void OnSelectedRuleChanged(LogCleanupRuleItem? value)
    {
        OnPropertyChanged(nameof(HasSelectedRule));
        PreviewSummary = string.Empty;
        PreviewFiles.Clear();
        RefreshCommands();
    }

    partial void OnPreviewSummaryChanged(string value) => OnPropertyChanged(nameof(HasPreview));

    private void ShowResult(CleanupRuleResult result, bool simulation)
    {
        PreviewFiles.Clear();
        ShowElevationIfNeeded(result);
        if (result.Error is not null)
        {
            PreviewSummary = "Não dá para limpar: " + result.Error;
            return;
        }

        var run = new CleanupRunResult([result]);
        PreviewSummary = (simulation ? "Simulação: " : "Resultado: ") + run.Summary(simulation);
        foreach (var file in result.Candidates.Take(200))
        {
            var when = file.LastWriteUtc.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.GetCultureInfo("pt-BR"));
            PreviewFiles.Add($"{when}  {LogCleanupService.FormatBytes(file.Length),10}  {file.Path}");
        }

        if (result.Candidates.Count > 200)
            PreviewFiles.Add($"... e mais {result.Candidates.Count - 200} arquivo(s).");

        foreach (var folder in result.Denied.Take(20))
            PreviewFiles.Add("SEM PERMISSÃO (não lida): " + folder);
    }

    private void ApplyStatus(ScheduleStatusInfo status)
    {
        IsRegistered = status.IsRegisteredInOs;
        PathMismatch = status.PathMismatchWarning;
        ScheduleStatus = status.IsRegisteredInOs
            ? status.PathMismatchWarning
                ? "A pasta do aplicativo mudou. Clique em Ativar limpeza automática para atualizar o caminho."
                : "Ativa no " + PlatformName + "."
            : "Não registrada no " + PlatformName + ". A limpeza só roda quando você clicar.";
    }

    private string Snapshot() => Schedule.Snapshot() + "#" + string.Join("#", Rules.Select(rule => rule.Snapshot()));

    private bool CanEdit() => HasLoaded && _activity.IsIdle;

    private bool CanEditSelection() => CanEdit() && SelectedRule is not null;

    private void RefreshCommands()
    {
        AddRuleCommand.NotifyCanExecuteChanged();
        RemoveRuleCommand.NotifyCanExecuteChanged();
        PickFolderCommand.NotifyCanExecuteChanged();
        UseAppLogsCommand.NotifyCanExecuteChanged();
        PreviewCommand.NotifyCanExecuteChanged();
        UseSuggestionCommand.NotifyCanExecuteChanged();
        CleanNowCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
        ActivateScheduleCommand.NotifyCanExecuteChanged();
        DeactivateScheduleCommand.NotifyCanExecuteChanged();
    }

    private void OnActivityChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(UiActivity.IsRunning))
            RefreshCommands();
    }
}
