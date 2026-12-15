using Avalonia.Controls;
using CloudBackup.UI.ViewModels;

namespace CloudBackup.UI.Views;

/// <summary>
/// Janela principal. O código fica limitado a disparar a carga inicial.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>Inicializa os componentes gerados pelo Avalonia.</summary>
    public MainWindow()
    {
        InitializeComponent();
        Opened += OnOpened;
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        Opened -= OnOpened;
        if (DataContext is not MainWindowViewModel viewModel)
            return;

        await viewModel.InitializeCommand.ExecuteAsync(null);
    }
}
