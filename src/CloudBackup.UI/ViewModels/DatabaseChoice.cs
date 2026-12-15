using CommunityToolkit.Mvvm.ComponentModel;

namespace CloudBackup.UI.ViewModels;

/// <summary>Banco marcado ou não na tarefa.</summary>
public partial class DatabaseChoice : ObservableObject
{
    private readonly Action? _changed;

    /// <summary>Cria o item da lista.</summary>
    public DatabaseChoice(string name, bool isSelected, bool isEnabled, Action? changed)
    {
        Name = name;
        _isSelected = isSelected;
        _isEnabled = isEnabled;
        _changed = changed;
    }

    /// <summary>Nome do banco.</summary>
    public string Name { get; }

    /// <summary>Entra no backup quando a descoberta automática está desligada.</summary>
    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Fica desligado enquanto o backup de todos os bancos está ativo.</summary>
    [ObservableProperty]
    private bool _isEnabled = true;

    partial void OnIsSelectedChanged(bool value) => _changed?.Invoke();
}
