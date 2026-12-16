using System.ComponentModel;
using System.Globalization;
using CloudBackup.Application.Dtos;
using CloudBackup.Application.Mapping;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
using CloudBackup.Domain.Scheduling;
using CloudBackup.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Preferência de horário e o registro no agendador do sistema.
/// </summary>
public partial class SchedulerViewModel : ObservableObject, IUnsavedChanges
{
    private readonly ConfigSectionStore _store;
    private readonly ITaskSchedulerService _scheduler;
    private readonly UiActivity _activity;

    /// <summary>Cria o módulo de agendamento.</summary>
    public SchedulerViewModel(ConfigSectionStore store, ITaskSchedulerService scheduler, UiActivity activity)
    {
        _store = store;
        _scheduler = scheduler;
        _activity = activity;
        WeekDays =
        [
            new WeekDayOption(DayOfWeek.Sunday, "Domingo"),
            new WeekDayOption(DayOfWeek.Monday, "Segunda"),
            new WeekDayOption(DayOfWeek.Tuesday, "Terça"),
            new WeekDayOption(DayOfWeek.Wednesday, "Quarta"),
            new WeekDayOption(DayOfWeek.Thursday, "Quinta"),
            new WeekDayOption(DayOfWeek.Friday, "Sexta"),
            new WeekDayOption(DayOfWeek.Saturday, "Sábado")
        ];
        foreach (var day in WeekDays)
            day.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(WeekDayOption.IsSelected))
                    OnPropertyChanged(nameof(ScheduleSummary));
            };

        _activity.PropertyChanged += OnActivityChanged;
    }

    /// <summary>Opções de frequência.</summary>
    public IReadOnlyList<EnumOption<ScheduleFrequency>> Frequencies => FieldOptions.Frequencies;

    /// <summary>Dias do agendamento semanal.</summary>
    public IReadOnlyList<WeekDayOption> WeekDays { get; }

    /// <summary>Agendamento ligado.</summary>
    [ObservableProperty]
    private bool _scheduleEnabled;

    /// <summary>Horário HH:mm.</summary>
    [ObservableProperty]
    private string _timeOfDay = "02:00";

    /// <summary>Intervalo horário.</summary>
    [ObservableProperty]
    private decimal? _intervalHours = 6;

    /// <summary>Expressão cron de cinco campos.</summary>
    [ObservableProperty]
    private string _customCronExpression = string.Empty;

    /// <summary>Frequência selecionada.</summary>
    [ObservableProperty]
    private EnumOption<ScheduleFrequency> _selectedFrequency = FieldOptions.Frequencies[0];

    /// <summary>Nome da plataforma.</summary>
    [ObservableProperty]
    private string _platformName = "Consultando o sistema...";

    /// <summary>Resumo lido do sistema.</summary>
    [ObservableProperty]
    private string _statusSummary = "O estado do agendamento ainda não foi consultado.";

    /// <summary>Executável registrado.</summary>
    [ObservableProperty]
    private string _registeredPath = string.Empty;

    /// <summary>A pasta portátil foi movida depois do registro.</summary>
    [ObservableProperty]
    private bool _pathMismatchWarning;

    /// <summary>Existe uma tarefa desta aplicação.</summary>
    [ObservableProperty]
    private bool _isRegistered;

    /// <summary>Verdadeiro depois da leitura do config.json.</summary>
    [ObservableProperty]
    private bool _hasLoaded;

    /// <summary>Resumo da preferência, ainda sem olhar o sistema.</summary>
    public string ScheduleSummary => ScheduleEnabled
        ? ScheduleExpression.Describe(BuildSettings())
        : "Desligado";

    /// <summary>O horário aparece no diário e no semanal.</summary>
    public bool IsTimeSelected => SelectedFrequency.Value is ScheduleFrequency.Daily or ScheduleFrequency.Weekly;

    /// <summary>Os dias aparecem só no semanal.</summary>
    public bool IsWeeklySelected => SelectedFrequency.Value == ScheduleFrequency.Weekly;

    /// <summary>O intervalo aparece só no horário.</summary>
    public bool IsHourlySelected => SelectedFrequency.Value == ScheduleFrequency.Hourly;

    /// <summary>A expressão aparece só no cron personalizado.</summary>
    public bool IsCustomCronSelected => SelectedFrequency.Value == ScheduleFrequency.CustomCron;

    /// <summary>Há um executável registrado para mostrar.</summary>
    public bool HasRegisteredExecutable => !string.IsNullOrWhiteSpace(RegisteredPath);

    /// <summary>Linha com o caminho registrado.</summary>
    public string RegisteredExecutableDisplay => HasRegisteredExecutable
        ? "Executável registrado: " + RegisteredPath
        : string.Empty;

    /// <summary>Lê a preferência e consulta o sistema.</summary>
    private string _saved = string.Empty;

    /// <inheritdoc />
    public string SectionName => "Agendamento";

    /// <inheritdoc />
    public bool HasUnsavedChanges => HasLoaded && _saved.Length > 0 && Snapshot() != _saved;

    /// <inheritdoc />
    public async Task<bool> SaveChangesAsync()
    {
        await SaveAndRegisterAsync();
        return !HasUnsavedChanges;
    }

    private string Snapshot()
    {
        var settings = BuildSettings();
        return string.Join("|", settings.Enabled, settings.Frequency, settings.TimeOfDay, string.Join(",", settings.DaysOfWeek), settings.IntervalHours, settings.CustomCronExpression);
    }

    /// <summary>Lê a preferência e consulta o sistema.</summary>
    public async Task LoadAsync()
    {
        var (config, error) = await _store.LoadAsync();
        if (config is null)
        {
            HasLoaded = false;
            _activity.Error(error ?? "Não foi possível carregar o agendamento.");
            return;
        }

        Apply(config.Schedule);
        HasLoaded = true;
        _saved = Snapshot();
        await RefreshStatusAsync();
    }

    /// <summary>Consulta o agendador sem marcar a janela como ocupada.</summary>
    public async Task RefreshStatusAsync()
    {
        try
        {
            var status = await _scheduler.GetStatusAsync();
            ApplyStatus(status);
        }
        catch (OperationCanceledException)
        {
            StatusSummary = "A consulta do agendamento foi cancelada.";
            PathMismatchWarning = false;
        }
        catch (Exception exception)
        {
            PlatformName = OperatingSystem.IsWindows()
                ? ScheduleStatusInfo.WindowsPlatform
                : OperatingSystem.IsLinux()
                    ? ScheduleStatusInfo.LinuxPlatform
                    : ScheduleStatusInfo.UnsupportedPlatform;
            StatusSummary = exception.Message;
            PathMismatchWarning = false;
        }
    }

    /// <summary>Grava a preferência e registra ou atualiza a tarefa no sistema.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task ConfigureAsync() => SaveAndRegisterAsync();

    /// <summary>Regrava a tarefa com o executável desta pasta.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task UpdatePathAsync() => SaveAndRegisterAsync();

    /// <summary>Remove só a tarefa do sistema. O config.json permanece.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task RemoveAsync()
    {
        try
        {
            _activity.IsRunning = true;
            _activity.Info("Removendo o agendamento do sistema...");
            await _scheduler.UnregisterScheduleAsync();
            _activity.Success("Agendamento automático removido.");
        }
        catch (OperationCanceledException)
        {
            _activity.Error("Remoção do agendamento cancelada.");
        }
        catch (Exception exception)
        {
            _activity.Error(exception.Message);
        }
        finally
        {
            _activity.IsRunning = false;
        }

        await RefreshStatusAsync();
    }

    partial void OnScheduleEnabledChanged(bool value) => OnPropertyChanged(nameof(ScheduleSummary));

    partial void OnTimeOfDayChanged(string value) => OnPropertyChanged(nameof(ScheduleSummary));

    partial void OnIntervalHoursChanged(decimal? value) => OnPropertyChanged(nameof(ScheduleSummary));

    partial void OnCustomCronExpressionChanged(string value) => OnPropertyChanged(nameof(ScheduleSummary));

    partial void OnRegisteredPathChanged(string value)
    {
        OnPropertyChanged(nameof(HasRegisteredExecutable));
        OnPropertyChanged(nameof(RegisteredExecutableDisplay));
    }

    partial void OnSelectedFrequencyChanged(EnumOption<ScheduleFrequency> value)
    {
        OnPropertyChanged(nameof(ScheduleSummary));
        OnPropertyChanged(nameof(IsTimeSelected));
        OnPropertyChanged(nameof(IsWeeklySelected));
        OnPropertyChanged(nameof(IsHourlySelected));
        OnPropertyChanged(nameof(IsCustomCronSelected));
    }

    private bool CanEdit() => HasLoaded && _activity.IsIdle;

    private async Task SaveAndRegisterAsync()
    {
        if (!TryBuild(out var schedule, out var error))
        {
            _activity.Error(error ?? "O agendamento ainda não pode ser registrado.");
            return;
        }

        try
        {
            _activity.IsRunning = true;
            _activity.Info("Salvando o agendamento em config.json...");
            var (config, loadError) = await _store.LoadAsync();
            if (config is null)
            {
                _activity.Error(loadError ?? "Não foi possível reler config.json.");
                return;
            }

            config.Schedule = ToDto(schedule);
            var saved = await _store.SaveAsync(config);
            if (!saved.Success)
            {
                _activity.Error(saved.Message);
                return;
            }

            var domain = ConfigurationMapper.ToDomain(config).Schedule;
            Apply(ToDto(domain));
            _saved = Snapshot();
            _activity.Info("Registrando o agendamento no sistema...");
            await _scheduler.RegisterOrUpdateScheduleAsync(domain);
            _activity.Success("Agendamento gravado no sistema.");
        }
        catch (OperationCanceledException)
        {
            _activity.Error("Registro do agendamento cancelado.");
        }
        catch (Exception exception)
        {
            _activity.Error(exception.Message);
        }
        finally
        {
            _activity.IsRunning = false;
        }

        await RefreshStatusAsync();
    }

    private void Apply(ScheduleSettingsDto schedule)
    {
        ScheduleEnabled = schedule.Enabled;
        TimeOfDay = string.IsNullOrWhiteSpace(schedule.TimeOfDay) ? "02:00" : schedule.TimeOfDay;
        IntervalHours = schedule.IntervalHours <= 0 ? 6 : schedule.IntervalHours;
        CustomCronExpression = schedule.CustomCronExpression ?? string.Empty;
        SelectedFrequency = FieldOptions.ForFrequency(schedule.Frequency);
        var selected = schedule.DaysOfWeek?.ToHashSet() ?? [];
        foreach (var day in WeekDays)
            day.IsSelected = selected.Contains(day.Day);
    }

    private void ApplyStatus(ScheduleStatusInfo status)
    {
        PlatformName = status.PlatformName;
        StatusSummary = status.HumanReadableSummary;
        RegisteredPath = status.RegisteredExecutablePath ?? string.Empty;
        PathMismatchWarning = status.PathMismatchWarning;
        IsRegistered = status.IsRegisteredInOs;
    }

    private bool TryBuild(out ScheduleSettings settings, out string? error)
    {
        settings = BuildSettings();
        if (SelectedFrequency.Value == ScheduleFrequency.Hourly && !IsWholeHour(IntervalHours))
        {
            error = "O intervalo horário precisa ser um número inteiro entre 1 e 23.";
            return false;
        }

        error = null;
        return true;
    }

    private ScheduleSettings BuildSettings()
    {
        var hours = IsWholeHour(IntervalHours) ? (int)IntervalHours!.Value : 0;

        return new ScheduleSettings
        {
            Enabled = ScheduleEnabled,
            Frequency = SelectedFrequency.Value,
            TimeOfDay = TimeOfDay?.Trim() ?? string.Empty,
            DaysOfWeek = WeekDays.Where(day => day.IsSelected).Select(day => day.Day).ToList(),
            IntervalHours = hours,
            CustomCronExpression = CustomCronExpression?.Trim() ?? string.Empty
        };
    }

    private static bool IsWholeHour(decimal? value)
    {
        return value is decimal hours && hours is >= 1 and <= 23 && hours == decimal.Truncate(hours);
    }

    private static ScheduleSettingsDto ToDto(ScheduleSettings schedule)
    {
        return new ScheduleSettingsDto
        {
            Enabled = schedule.Enabled,
            Frequency = schedule.Frequency,
            TimeOfDay = schedule.TimeOfDay,
            DaysOfWeek = schedule.DaysOfWeek.ToList(),
            IntervalHours = schedule.IntervalHours,
            CustomCronExpression = schedule.CustomCronExpression,
            CronOrTimeExpression = schedule.Frequency == ScheduleFrequency.CustomCron
                ? schedule.CustomCronExpression
                : schedule.TimeOfDay
        };
    }

    private void OnActivityChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(UiActivity.IsRunning))
            return;

        ConfigureCommand.NotifyCanExecuteChanged();
        UpdatePathCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
    }
}
