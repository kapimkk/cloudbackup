using Avalonia.Controls;
using Avalonia.Platform.Storage;
using CloudBackup.Domain.Exceptions;

namespace CloudBackup.UI.Services;

/// <summary>
/// Usa o <see cref="IStorageProvider"/> da janela principal.
/// </summary>
public sealed class AvaloniaDesktopInteraction : IDesktopInteraction
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> PickFoldersAsync()
    {
        var storage = RequireStorage();
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Adicionar pasta",
            AllowMultiple = true
        });

        return LocalPaths(folders);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> PickFilesAsync()
    {
        var storage = RequireStorage();
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Adicionar arquivos",
            AllowMultiple = true
        });

        return LocalPaths(files);
    }

    /// <inheritdoc />
    public async Task<string?> PickJsonAsync()
    {
        var storage = RequireStorage();
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Arquivo de credenciais JSON",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("JSON") { Patterns = ["*.json"] }
            ]
        });

        return LocalPaths(files).FirstOrDefault();
    }

    /// <inheritdoc />
    public async Task<string?> PickProgramAsync()
    {
        var storage = RequireStorage();
        var filters = new List<FilePickerFileType>();
        if (OperatingSystem.IsWindows())
            filters.Add(new FilePickerFileType("Programa") { Patterns = ["*.exe"] });

        filters.Add(new FilePickerFileType("Todos os arquivos") { Patterns = ["*"] });
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Escolher programa",
            AllowMultiple = false,
            FileTypeFilter = filters
        });

        return LocalPaths(files).FirstOrDefault();
    }

    /// <inheritdoc />
    public void OpenFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new BackupExecutionException("A pasta portátil não está disponível.");

        Directory.CreateDirectory(path);
        if (OperatingSystem.IsWindows())
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                ArgumentList = { path },
                UseShellExecute = false
            });
            return;
        }

        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "xdg-open",
            ArgumentList = { path },
            UseShellExecute = false
        });
    }

    private static IStorageProvider RequireStorage()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
            || desktop.MainWindow is null)
        {
            throw new BackupExecutionException("A janela principal ainda não está pronta para abrir o seletor de arquivos.");
        }

        var topLevel = TopLevel.GetTopLevel(desktop.MainWindow);
        if (topLevel?.StorageProvider is not { } storage)
            throw new BackupExecutionException("Este sistema não ofereceu um seletor de arquivos.");

        return storage;
    }

    private static IReadOnlyList<string> LocalPaths(IEnumerable<IStorageItem> items)
    {
        var paths = new List<string>();
        foreach (var item in items)
        {
            var path = item.TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(path))
                paths.Add(path);
        }

        return paths;
    }
}
