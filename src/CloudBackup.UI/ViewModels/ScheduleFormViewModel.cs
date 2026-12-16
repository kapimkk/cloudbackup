using CloudBackup.Application.Dtos;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
using CloudBackup.Domain.Scheduling;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Formulário de horário reutilizável: frequência, hora, dias, intervalo e cron.
/// </summary>
public partial class ScheduleFormViewModel : ObservableObject
{
    /// <summary>Cria o formulário.</summary>
    public ScheduleFormViewModel()
    {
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
            day.PropertyChanged += (_, _) => OnPropertyChanged(nameof(Summary));
    }

    /// <summary>Opções de frequência.</summary>
    public IReadOnlyList<EnumOption<ScheduleFrequency>> Frequencies => FieldOptions.Frequencies;

    /// <summary>Dias da semana.</summary>
    public IReadOnlyList<WeekDayOption> WeekDays { get; }

    /// <summary>Roda sozinho.</summary>
    [ObservableProperty]
    private bool _enabled;

    /// <summary>Frequência.</summary>
    [ObservableProperty]
    private EnumOption<ScheduleFrequency> _selectedFrequency = FieldOptions.Frequencies[0];

    /// <summary>Horário HH:mm.</summary>
    [ObservableProperty]
    private string _timeOfDay = "03:00";

    /// <summary>Intervalo em horas.</summary>
    [ObservableProperty]
    private decimal? _intervalHours = 6;

    /// <summary>Cron de cinco campos.</summary>
    [ObservableProperty]
    private string _customCronExpression = string.Empty;

    /// <summary>Hora visível.</summary>
    public bool IsTimeSelected => SelectedFrequency.Value is ScheduleFrequency.Daily or ScheduleFrequency.Weekly;

    /// <summary>Dias visíveis.</summary>
    public bool IsWeeklySelected => SelectedFrequency.Value == ScheduleFrequency.Weekly;

    /// <summary>Intervalo visível.</summary>
    public bool IsHourlySelected => SelectedFrequency.Value == ScheduleFrequency.Hourly;

    /// <summary>Cron visível.</summary>
    public bool IsCustomCronSelected => SelectedFrequency.Value == ScheduleFrequency.CustomCron;

    /// <summary>Resumo legível.</summary>
    public string Summary
    {
        get
        {
            if (!Enabled)
                return "Desligado";

            var settings = Build();
            settings.Normalize();
            return settings.Validate().Count == 0 ? ScheduleExpression.Describe(settings) : "Horário incompleto";
        }
    }

    /// <summary>Preenche a partir do config.json.</summary>
    public void Apply(ScheduleSettingsDto schedule)
    {
        Enabled = schedule.Enabled;
        TimeOfDay = string.IsNullOrWhiteSpace(schedule.TimeOfDay) ? "03:00" : schedule.TimeOfDay;
        IntervalHours = schedule.IntervalHours <= 0 ? 6 : schedule.IntervalHours;
        CustomCronExpression = schedule.CustomCronExpression ?? string.Empty;
        SelectedFrequency = FieldOptions.ForFrequency(schedule.Frequency);
        var selected = schedule.DaysOfWeek?.ToHashSet() ?? [];
        foreach (var day in WeekDays)
            day.IsSelected = selected.Contains(day.Day);
    }

    /// <summary>Monta a preferência.</summary>
    public ScheduleSettings Build()
    {
        var hours = IntervalHours is decimal value && value == decimal.Truncate(value) ? (int)value : 0;
        return new ScheduleSettings
        {
            Enabled = Enabled,
            Frequency = SelectedFrequency.Value,
            TimeOfDay = TimeOfDay?.Trim() ?? string.Empty,
            DaysOfWeek = WeekDays.Where(day => day.IsSelected).Select(day => day.Day).ToList(),
            IntervalHours = hours,
            CustomCronExpression = CustomCronExpression?.Trim() ?? string.Empty
        };
    }

    /// <summary>DTO pronto para o config.json.</summary>
    public ScheduleSettingsDto ToDto()
    {
        var schedule = Build();
        schedule.Normalize();
        return new ScheduleSettingsDto
        {
            Enabled = schedule.Enabled,
            Frequency = schedule.Frequency,
            TimeOfDay = schedule.TimeOfDay,
            DaysOfWeek = schedule.DaysOfWeek.ToList(),
            IntervalHours = schedule.IntervalHours,
            CustomCronExpression = schedule.CustomCronExpression,
            CronOrTimeExpression = schedule.CronOrTimeExpression
        };
    }

    /// <summary>Texto para detectar alterações.</summary>
    public string Snapshot()
    {
        var settings = Build();
        return string.Join("|", settings.Enabled, settings.Frequency, settings.TimeOfDay, string.Join(",", settings.DaysOfWeek), settings.IntervalHours, settings.CustomCronExpression);
    }

    partial void OnEnabledChanged(bool value) => OnPropertyChanged(nameof(Summary));

    partial void OnTimeOfDayChanged(string value) => OnPropertyChanged(nameof(Summary));

    partial void OnIntervalHoursChanged(decimal? value) => OnPropertyChanged(nameof(Summary));

    partial void OnCustomCronExpressionChanged(string value) => OnPropertyChanged(nameof(Summary));

    partial void OnSelectedFrequencyChanged(EnumOption<ScheduleFrequency> value)
    {
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(IsTimeSelected));
        OnPropertyChanged(nameof(IsWeeklySelected));
        OnPropertyChanged(nameof(IsHourlySelected));
        OnPropertyChanged(nameof(IsCustomCronSelected));
    }
}
