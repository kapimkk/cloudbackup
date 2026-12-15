using CommunityToolkit.Mvvm.ComponentModel;

namespace CloudBackup.UI.ViewModels;

/// <summary>Dia da semana marcado no agendamento semanal.</summary>
public sealed partial class WeekDayOption : ObservableObject
{
    /// <summary>Cria a opção com o dia desmarcado.</summary>
    public WeekDayOption(DayOfWeek day, string label)
    {
        Day = day;
        Label = label;
    }

    /// <summary>Dia persistido.</summary>
    public DayOfWeek Day { get; }

    /// <summary>Rótulo em português.</summary>
    public string Label { get; }

    /// <summary>Verdadeiro quando o dia entra no agendamento semanal.</summary>
    [ObservableProperty]
    private bool _isSelected;
}
