using Avalonia.Controls;
using CloudBackup.UI.Services;
using CloudBackup.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace CloudBackup.UI.Views;

/// <summary>
/// Janela principal: dispara a carga inicial e pergunta antes de fechar com alterações pendentes.
/// </summary>
public partial class MainWindow : Window
{
    private bool _closeConfirmed;

    /// <summary>Inicializa os componentes gerados pelo Avalonia.</summary>
    public MainWindow()
    {
        InitializeComponent();
        Opened += OnOpened;
        Closing += OnClosing;
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        Opened -= OnOpened;
        if (DataContext is not MainWindowViewModel viewModel)
            return;

        // Nada é carregado antes do cofre: com ele trancado, as senhas viriam vazias.
        var gate = Hosting.AppHost.Services.GetRequiredService<VaultDialogs>();
        if (!await gate.EnsureUnlockedAsync())
        {
            _closeConfirmed = true;
            Close();
            return;
        }

        await viewModel.InitializeCommand.ExecuteAsync(null);
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed || DataContext is not MainWindowViewModel viewModel || viewModel.SkipClosePrompt)
            return;

        var unsaved = viewModel.UnsavedEditors();
        if (unsaved.Count == 0)
            return;

        e.Cancel = true;
        var desktop = Hosting.AppHost.Services.GetRequiredService<IDesktopInteraction>();
        var names = string.Join(", ", unsaved.Select(editor => editor.SectionName));
        var choice = await desktop.ChooseAsync(
            "Alterações não salvas",
            "Há alterações não salvas em: " + names + ". O que fazer antes de sair?",
            ["Salvar e sair", "Sair sem salvar", "Voltar"]);

        if (choice == 0)
        {
            foreach (var editor in unsaved)
            {
                if (!await editor.SaveChangesAsync())
                    return;
            }
        }
        else if (choice != 1)
        {
            return;
        }

        _closeConfirmed = true;
        Close();
    }
}
