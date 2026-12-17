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

    /// <summary>A tarefa registrada está ligada no sistema.</summary>
    [ObservableProperty]
    private bool _isEnabledInOs = true;

    /// <summary>Aviso sobre as Opções de energia, ou vazio.</summary>
    [ObservableProperty]
    private string _powerWarning = string.Empty;

    /// <summary>Há aviso de energia para mostrar.</summary>
    public bool HasPowerWarning => PowerWarning.Length > 0;

    /// <summary>Último reparo automático feito ao abrir o programa, ou vazio.</summary>
    [ObservableProperty]
    private string _repairMessage = string.Empty;

    /// <summary>Há reparo para contar.</summary>
    public bool HasRepairMessage => RepairMessage.Length > 0;

    partial void OnPowerWarningChanged(string value) => OnPropertyChanged(nameof(HasPowerWarning));

    partial void OnRepairMessageChanged(string value) => OnPropertyChanged(nameof(HasRepairMessage));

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
        var status = await RefreshStatusAsync();
        if (status is not null && await RepairAsync(config.Schedule, status))
            await RefreshStatusAsync();
    }

    /// <summary>
    /// Deixa a tarefa do sistema igual ao que está salvo, sem pedir nada ao usuário:
    /// regrava a tarefa de uma versão antiga (que não acordava o computador ou ficou desativada),
    /// recria a que sumiu com o agendamento ligado e reaponta a que ficou presa num executável que não existe mais.
    /// Uma tarefa antiga desativada com o agendamento desligado veio do botão Ativar agendamento antigo,
    /// que gravava a tarefa desligada quando a caixa "Rodar automaticamente" estava desmarcada: o pedido era ativar.
    /// </summary>
    private async Task<bool> RepairAsync(ScheduleSettingsDto saved, ScheduleStatusInfo status)
    {
        if (status.PlatformName == ScheduleStatusInfo.UnsupportedPlatform)
            return false;

        var legacyDisabled = !saved.Enabled && status.IsRegisteredInOs && status.IsOutdated && !status.PathMismatchWarning;
        if (!saved.Enabled && !legacyDisabled)
            return false;

        var registeredGone = status.PathMismatchWarning
            && !string.IsNullOrWhiteSpace(status.RegisteredExecutablePath)
            && !File.Exists(status.RegisteredExecutablePath.Trim('"'));
        string? reason = null;
        if (legacyDisabled)
            reason = "a tarefa criada pela versão anterior estava desativada no Windows e foi ligada";
        else if (!status.IsRegisteredInOs)
            reason = "o agendamento estava ligado, mas a tarefa não existia no Windows deste computador";
        else if (registeredGone)
            reason = "a tarefa apontava para um executável que não existe mais";
        else if (!status.PathMismatchWarning && !status.IsEnabledInOs)
            reason = "a tarefa estava desativada no Windows";
        else if (!status.PathMismatchWarning && status.IsOutdated)
            reason = "a tarefa foi criada por uma versão antiga, que não acordava o computador";

        if (reason is null)
            return false;

        try
        {
            if (!TryBuild(out var schedule, out _))
                return false;

            schedule.Enabled = true;
            if (!saved.Enabled)
            {
                var (config, _) = await _store.LoadAsync();
                if (config is null)
                    return false;

                config.Schedule = ToDto(schedule);
                var written = await _store.SaveAsync(config);
                if (!written.Success)
                    return false;

                Apply(config.Schedule);
                _saved = Snapshot();
            }

            await _scheduler.RegisterOrUpdateScheduleAsync(schedule);
            RepairMessage = "Agendamento reparado automaticamente: " + reason + ". Seus backups e horário foram mantidos.";
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception exception)
        {
            RepairMessage = "Não foi possível reparar o agendamento sozinho (" + exception.Message + "). Clique em Ativar agendamento.";
            return false;
        }
    }

    /// <summary>Consulta o agendador sem marcar a janela como ocupada.</summary>
    public async Task<ScheduleStatusInfo?> RefreshStatusAsync()
    {
        try
        {
            var status = await _scheduler.GetStatusAsync();
            ApplyStatus(status);
            return status;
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

        return null;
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
            var (config, _) = await _store.LoadAsync();
            if (config is not null && config.Schedule.Enabled)
            {
                // Desligado no config.json também, senão o reparo automático recriaria a tarefa ao abrir o programa.
                config.Schedule.Enabled = false;
                await _store.SaveAsync(config);
            }

            ScheduleEnabled = false;
            _saved = Snapshot();
            RepairMessage = string.Empty;
            _activity.Success("Agendamento automático desativado.");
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
        // Ativar agendamento sempre ativa: antes, com a caixa desmarcada, a tarefa era gravada desligada e nunca rodava.
        ScheduleEnabled = true;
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
            RepairMessage = string.Empty;
            _activity.Success("Agendamento ativado: " + ScheduleExpression.Describe(domain) + ". O Windows acorda o computador no horário.");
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
        IsEnabledInOs = status.IsEnabledInOs;
        PowerWarning = status.PowerWarning ?? string.Empty;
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
