using Avalonia.Controls;
using CloudBackup.UI.ViewModels;

namespace CloudBackup.UI.Views;

/// <summary>Janela da senha mestra.</summary>
public partial class VaultWindow : Window
{
    private bool _result;

    /// <summary>Usada pelo designer.</summary>
    public VaultWindow()
    {
        InitializeComponent();
    }

    /// <summary>Cria a janela para um modo do cofre.</summary>
    public VaultWindow(VaultViewModel viewModel)
        : this()
    {
        DataContext = viewModel;
        viewModel.Finished += (_, success) =>
        {
            _result = success;
            Close();
        };
        Opened += (_, _) => this.FindControl<TextBox>("PasswordBox")?.Focus();
    }

    /// <summary>Mostra a janela sobre a principal e devolve se terminou com sucesso.</summary>
    public async Task<bool> ShowForAsync(Window owner)
    {
        await ShowDialog(owner);
        return _result;
    }
}
