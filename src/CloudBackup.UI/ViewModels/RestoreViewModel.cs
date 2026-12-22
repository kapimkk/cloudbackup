using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO.Compression;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Cleanup;
using CloudBackup.Infrastructure.Compression;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>Linha da lista de backups do Drive.</summary>
public sealed class RemoteBackupRow
{
    /// <summary>Arquivo remoto.</summary>
    public required RemoteBackupFile File { get; init; }

    /// <summary>Nome.</summary>
    public string Name => File.Name;

    /// <summary>Data e tamanho.</summary>
    public string Detail =>
        (File.Machine.Length > 0 ? File.Machine + " · " : string.Empty) +
        (File.CreatedTime?.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.GetCultureInfo("pt-BR")) ?? "data desconhecida")
        + " · " + (File.Size is long size ? LogCleanupService.FormatBytes(size) : "tamanho desconhecido")
        + " · " + (string.IsNullOrEmpty(File.Folder) ? "raiz da pasta do Drive" : File.Folder);
}

/// <summary>
/// Baixa um backup da pasta do Drive para este computador e, se for ZIP, descompacta.
/// </summary>
public partial class RestoreViewModel : ObservableObject
{
    private readonly IDriveRestoreService _restore;
    private readonly IDesktopInteraction _desktop;
    private readonly UiActivity _activity;
    private readonly ZipPasswordBook? _passwords;

    /// <summary>Cria a aba.</summary>
    public RestoreViewModel(IDriveRestoreService restore, IDesktopInteraction desktop, PortablePaths paths, UiActivity activity, ZipPasswordBook? passwords = null)
    {
        _passwords = passwords;
        _restore = restore;
        _desktop = desktop;
        _activity = activity;
        _destinationFolder = Path.Combine(paths.RootDirectory, "restaurados");
        _activity.PropertyChanged += OnActivityChanged;
    }

    /// <summary>Backups da pasta do Drive.</summary>
    public ObservableCollection<RemoteBackupRow> Files { get; } = [];

    /// <summary>Backup escolhido.</summary>
    [ObservableProperty]
    private RemoteBackupRow? _selected;

    /// <summary>Filtro por nome.</summary>
    [ObservableProperty]
    private string _filter = string.Empty;

    /// <summary>Onde salvar.</summary>
    [ObservableProperty]
    private string _destinationFolder;

    /// <summary>Descompactar ZIP depois de baixar.</summary>
    [ObservableProperty]
    private bool _extractZip = true;

    /// <summary>Senha do ZIP, quando as salvas nos backups não servem.</summary>
    [ObservableProperty]
    private string _zipPassword = string.Empty;

    /// <summary>Texto sobre a lista.</summary>
    [ObservableProperty]
    private string _listStatus = "Clique em Buscar backups no Drive.";

    private List<RemoteBackupRow> _all = [];

    /// <summary>Há um backup escolhido.</summary>
    public bool HasSelected => Selected is not null;

    /// <summary>Lê a pasta do Drive.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RefreshAsync()
    {
        try
        {
            _activity.IsRunning = true;
            _activity.Info("Buscando backups no Google Drive...");
            var files = await _restore.ListBackupsAsync();
            _all = files.Select(file => new RemoteBackupRow { File = file }).ToList();
            ApplyFilter();
            ListStatus = _all.Count == 0 ? "A pasta do Drive está vazia." : $"{_all.Count} arquivo(s) na pasta do Drive.";
            _activity.Info(ListStatus);
        }
        catch (Exception exception)
        {
            ListStatus = "Não foi possível listar: " + exception.Message;
            _activity.Error(ListStatus + " Confira a aba Google Drive.");
        }
        finally
        {
            _activity.IsRunning = false;
        }
    }

    /// <summary>Escolhe a pasta de destino.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task PickDestinationAsync()
    {
        var folder = await _desktop.PickFolderAsync("Onde salvar o backup restaurado");
        if (!string.IsNullOrWhiteSpace(folder))
            DestinationFolder = folder;
    }

    /// <summary>Abre a pasta de destino.</summary>
    [RelayCommand]
    private void OpenDestination()
    {
        try
        {
            _desktop.OpenFolder(DestinationFolder);
        }
        catch (Exception exception)
        {
            _activity.Error(exception.Message);
        }
    }

    /// <summary>Baixa o backup escolhido.</summary>
    [RelayCommand(CanExecute = nameof(CanDownload))]
    private async Task DownloadAsync()
    {
        if (Selected is null)
            return;

        if (string.IsNullOrWhiteSpace(DestinationFolder) || !Path.IsPathRooted(DestinationFolder))
        {
            _activity.Error("Escolha uma pasta de destino com caminho completo.");
            return;
        }

        var file = Selected.File;
        var target = Path.Combine(DestinationFolder, RemoteBackupDownloader.SafeName(file.Name));
        var alreadyThere = await RemoteBackupDownloader.IsSameAsync(file, target);
        if (File.Exists(target) && !alreadyThere)
        {
            var answer = await _desktop.ChooseAsync("Arquivo já existe", $"{target} já existe. Substituir?", ["Substituir", "Cancelar"]);
            if (answer != 0)
                return;
        }

        try
        {
            _activity.IsRunning = true;
            var cancellation = _activity.BeginCancellable();
            if (!alreadyThere)
            {
                _activity.Info("Baixando " + file.Name + "...");
                var progress = new Progress<double>(value => _activity.Progress($"Baixando {file.Name}: {value:P0}"));
                await _restore.DownloadAsync(file, target, progress, cancellation);
            }

            if (ExtractZip && target.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                var folder = Path.Combine(DestinationFolder, Path.GetFileNameWithoutExtension(target));
                var password = _passwords is null ? null : await _passwords.ResolveAsync(target, ZipPassword, cancellation);
                _activity.Progress("Descompactando em " + folder + "...");
                await Task.Run(() =>
                {
                    if (password is null)
                        ExtractSafely(target, folder);
                    else
                        EncryptedZip.ExtractAll(target, folder, password, cancellation);
                }, cancellation);
                _activity.Success("Backup restaurado em " + folder + ". Dumps de banco (.dump/.sql) podem ser importados com pg_restore ou mysql.");
            }
            else
            {
                _activity.Success("Backup baixado em " + target + ".");
            }
        }
        catch (OperationCanceledException)
        {
            _activity.Info("Operação cancelada.");
        }
        catch (ZipPasswordException exception)
        {
            _activity.Error($"O backup foi baixado em {target}, mas não foi descompactado. {exception.Message} Digite em Senha do ZIP e clique de novo em Baixar: o arquivo não é baixado outra vez.");
        }
        catch (Exception exception)
        {
            _activity.Error("O download falhou: " + exception.Message);
        }
        finally
        {
            _activity.EndCancellable();
            _activity.IsRunning = false;
        }
    }

    /// <summary>Descompacta sem deixar uma entrada sair da pasta de destino.</summary>
    public static void ExtractSafely(string zipPath, string destination)
    {
        var root = Path.GetFullPath(destination);
        Directory.CreateDirectory(root);
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            var target = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (!target.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                throw new IOException("O ZIP tem um caminho inválido: " + entry.FullName);

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(target);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    partial void OnSelectedChanged(RemoteBackupRow? value)
    {
        OnPropertyChanged(nameof(HasSelected));
        DownloadCommand.NotifyCanExecuteChanged();
    }

    partial void OnFilterChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        Files.Clear();
        foreach (var row in _all.Where(row => string.IsNullOrWhiteSpace(Filter) || (row.Name.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase) || row.File.Folder.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase) || row.File.Machine.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase))))
            Files.Add(row);
    }

    private bool CanRun() => _activity.IsIdle;

    private bool CanDownload() => CanRun() && Selected is not null;

    private void OnActivityChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(UiActivity.IsRunning))
            return;

        RefreshCommand.NotifyCanExecuteChanged();
        PickDestinationCommand.NotifyCanExecuteChanged();
        DownloadCommand.NotifyCanExecuteChanged();
    }
}
