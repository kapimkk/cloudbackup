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

    /// <inheritdoc />
    public async Task<string?> PickFolderAsync(string title)
    {
        var storage = RequireStorage();
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });

        return LocalPaths(folders).FirstOrDefault();
    }

    /// <inheritdoc />
    public async Task<int> ChooseAsync(string title, string message, IReadOnlyList<string> buttons)
    {
        var owner = MainWindow();
        var choice = -1;
        var dialog = new Window
        {
            Title = title,
            Width = 480,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#1A1A1A"))
        };

        // Muitas opções ou textos longos (ex.: perfis do Chrome com e-mail) ficam uma por linha.
        var stacked = buttons.Count > 3 || buttons.Sum(text => text.Length) > 48;
        var row = new StackPanel
        {
            Orientation = stacked ? Avalonia.Layout.Orientation.Vertical : Avalonia.Layout.Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = stacked ? Avalonia.Layout.HorizontalAlignment.Stretch : Avalonia.Layout.HorizontalAlignment.Right
        };
        for (var index = 0; index < buttons.Count; index++)
        {
            var captured = index;
            var button = new Button { Content = buttons[index] };
            if (stacked)
                button.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            if (index == 0)
                button.Classes.Add("primary");
            button.Click += (_, _) =>
            {
                choice = captured;
                dialog.Close();
            };
            row.Children.Add(button);
        }

        dialog.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = title, FontSize = 16, FontWeight = Avalonia.Media.FontWeight.SemiBold, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                row
            }
        };

        await dialog.ShowDialog(owner);
        return choice;
    }

    /// <inheritdoc />
    public void CloseMainWindow() => MainWindow().Close();

    private static Window MainWindow()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
            || desktop.MainWindow is null)
        {
            throw new BackupExecutionException("A janela principal ainda não está pronta.");
        }

        return desktop.MainWindow;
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
