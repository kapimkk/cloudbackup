using Avalonia.Controls;
using Avalonia.Interactivity;
using CloudBackup.UI.ViewModels;

namespace CloudBackup.UI.Views;

/// <summary>Tela da aba.</summary>
public partial class LogCleanupView : UserControl
{
    /// <summary>Cria a tela.</summary>
    public LogCleanupView()
    {
        InitializeComponent();
    }

    private void OnRescan(object? sender, RoutedEventArgs e) => (DataContext as LogCleanupViewModel)?.LoadSuggestions();
}
