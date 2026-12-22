using System.Collections.ObjectModel;
using System.ComponentModel;
using CloudBackup.Domain.Backups;
using CloudBackup.Domain.Dispatch;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>Linha das listas de pendente e atualizado.</summary>
public sealed class DeskRow
{
    /// <summary>Nome mostrado.</summary>
    public required string Title { get; init; }

    /// <summary>Detalhe curto.</summary>
    public required string Detail { get; init; }
}

/// <summary>
/// Seleção simples de pastas e arquivos, dump do PostgreSQL e envio ao Drive.
/// </summary>
public partial class SendDeskViewModel : ObservableObject
{
    private readonly IDesktopInteraction _desktop;
    private readonly IDriveDeskService _desk;
    private readonly PortablePaths _paths;
    private readonly UiActivity _activity;

    /// <summary>Cria o módulo de envio.</summary>
    public SendDeskViewModel(IDesktopInteraction desktop, IDriveDeskService desk, PortablePaths paths, UiActivity activity)
    {
        _desktop = desktop;
        _desk = desk;
        _paths = paths;
        _activity = activity;
        _activity.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(UiActivity.IsRunning))
                Notify();
        };
        SelectedPaths.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasSelection));
            SendSelectionCommand.NotifyCanExecuteChanged();
        };
    }

    /// <summary>Pastas e arquivos escolhidos agora.</summary>
    public ObservableCollection<string> SelectedPaths { get; } = [];

    /// <summary>Ainda não confirmados no Drive.</summary>
    public ObservableCollection<DeskRow> Pending { get; } = [];

    /// <summary>Já enviados e sem mudança.</summary>
    public ObservableCollection<DeskRow> Updated { get; } = [];

    /// <summary>Há pastas ou arquivos escolhidos.</summary>
    public bool HasSelection => SelectedPaths.Count > 0;

    /// <summary>Há algo pendente.</summary>
    public bool HasPending => Pending.Count > 0;

    /// <summary>Há algo atualizado.</summary>
    public bool HasUpdated => Updated.Count > 0;

    /// <summary>Pasta backup na raiz do executável.</summary>
    public string BackupDirectory => _paths.BackupDirectory;

    /// <summary>Recarrega as duas listas.</summary>
    public async Task LoadAsync()
    {
        var board = await _desk.LoadBoardAsync();
        Replace(Pending, board.Pending);
        Replace(Updated, board.Updated);
        OnPropertyChanged(nameof(HasPending));
        OnPropertyChanged(nameof(HasUpdated));
    }

    /// <summary>Adiciona pastas.</summary>
    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task AddFoldersAsync()
    {
        foreach (var path in await _desktop.PickFoldersAsync())
            AddPath(path);
    }

    /// <summary>Adiciona arquivos.</summary>
    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task AddFilesAsync()
    {
        foreach (var path in await _desktop.PickFilesAsync())
            AddPath(path);
    }

    /// <summary>Tira o caminho da seleção atual.</summary>
    [RelayCommand]
    private void RemovePath(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
            SelectedPaths.Remove(path);
    }

    /// <summary>Colocar senha no ZIP deste envio.</summary>
    [ObservableProperty]
    private bool _usePassword;

    /// <summary>Senha do ZIP (não é salva).</summary>
    [ObservableProperty]
    private string _zipPassword = string.Empty;

    /// <summary>Repetição da senha.</summary>
    [ObservableProperty]
    private string _zipPasswordConfirm = string.Empty;

    /// <summary>Senha a usar; falso quando ela tem problema, já avisado na tela.</summary>
    private bool TryGetPassword(out string? password)
    {
        password = null;
        if (!UsePassword)
            return true;

        var problem = ZipPasswordRules.Validate(ZipPassword);
        if (problem.Length == 0 && !string.Equals(ZipPassword, ZipPasswordConfirm, StringComparison.Ordinal))
            problem = "As duas senhas do ZIP estão diferentes.";
        if (problem.Length > 0)
        {
            _activity.Error(problem);
            return false;
        }

        password = ZipPassword;
        return true;
    }

    /// <summary>Compacta a seleção e envia ao Drive.</summary>
    [RelayCommand(CanExecute = nameof(CanSendSelection))]
    private async Task SendSelectionAsync()
    {
        if (TryGetPassword(out var password))
            await RunAsync(() => _desk.SendPathsAsync(SelectedPaths.ToList(), password));
    }

    private bool CanSendSelection() => CanSend() && SelectedPaths.Count > 0;

    /// <summary>Gera o dump do PostgreSQL local e envia.</summary>
    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendPostgresAsync()
    {
        if (TryGetPassword(out var password))
            await RunAsync(() => _desk.SendLocalPostgresAsync(password));
    }

    /// <summary>Envia o que ficou em backup/pendentes.</summary>
    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendPendingAsync()
    {
        await RunAsync(() => _desk.SendPendingAsync());
    }

    /// <summary>Atualiza as listas.</summary>
    [RelayCommand(CanExecute = nameof(CanSend))]
    private Task RefreshAsync() => LoadAsync();

    private async Task RunAsync(Func<Task<DriveDeskResult>> action)
    {
        try
        {
            _activity.IsRunning = true;
            _activity.Info("Preparando o envio...");
            var result = await action();
            if (result.Uploaded)
                _activity.Success(result.Message);
            else
                _activity.Info(result.Message);
            await LoadAsync();
        }
        catch (OperationCanceledException)
        {
            _activity.Error("Envio cancelado.");
        }
        catch (Exception exception)
        {
            _activity.Error(exception.Message);
            await LoadAsync();
        }
        finally
        {
            _activity.IsRunning = false;
        }
    }

    private void AddPath(string path)
    {
        if (SelectedPaths.Any(item => string.Equals(item, path, StringComparison.OrdinalIgnoreCase)))
            return;

        SelectedPaths.Add(path);
    }

    private static void Replace(ObservableCollection<DeskRow> target, IReadOnlyList<DriveDeskEntry> source)
    {
        target.Clear();
        foreach (var entry in source)
            target.Add(new DeskRow { Title = entry.Title, Detail = entry.Detail });
    }

    private bool CanSend() => _activity.IsIdle;

    private void Notify()
    {
        AddFoldersCommand.NotifyCanExecuteChanged();
        AddFilesCommand.NotifyCanExecuteChanged();
        SendSelectionCommand.NotifyCanExecuteChanged();
        SendPostgresCommand.NotifyCanExecuteChanged();
        SendPendingCommand.NotifyCanExecuteChanged();
        RefreshCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(HasPending));
        OnPropertyChanged(nameof(HasUpdated));
    }
}
