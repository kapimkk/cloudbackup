using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Threading;
using CloudBackup.UI.ViewModels;

namespace CloudBackup.UI.Views;

/// <summary>Log do dia e os modelos de banco.</summary>
public partial class LogsView : UserControl
{
    private LogsViewModel? _logs;

    /// <summary>Inicializa a view e acompanha o texto do log para rolar até o fim.</summary>
    public LogsView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_logs is not null)
            _logs.PropertyChanged -= OnLogsChanged;

        _logs = DataContext as LogsViewModel;
        if (_logs is not null)
            _logs.PropertyChanged += OnLogsChanged;
    }

    private void OnLogsChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LogsViewModel.LogRevision))
            Dispatcher.UIThread.Post(ScrollToEnd, DispatcherPriority.Background);
    }

    private void ScrollToEnd()
    {
        if (LogBox.Text is { Length: > 0 })
            LogBox.CaretIndex = LogBox.Text.Length;
    }
}
