using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>Um caminho de origem na lista da tarefa de arquivos.</summary>
public partial class SourcePathItem : ObservableObject
{
    private readonly BackupJobItemViewModel _owner;

    /// <summary>Cria o item ligado à tarefa que pode removê-lo.</summary>
    public SourcePathItem(string path, BackupJobItemViewModel owner)
    {
        Path = path;
        _owner = owner;
    }

    /// <summary>Caminho absoluto escolhido pelo operador.</summary>
    [ObservableProperty]
    private string _path = string.Empty;

    /// <summary>Tira este caminho da tarefa.</summary>
    [RelayCommand]
    private void Remove()
    {
        _owner.SourcePaths.Remove(this);
    }
}
