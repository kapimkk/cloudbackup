using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
#if DEBUG
using Avalonia.Diagnostics;
#endif
using Avalonia.Markup.Xaml;
using CloudBackup.UI.Hosting;
using CloudBackup.UI.ViewModels;
using CloudBackup.UI.Views;
using Microsoft.Extensions.DependencyInjection;

namespace CloudBackup.UI;

/// <summary>
/// Aplicação Avalonia. O modo --run nunca chega aqui.
/// </summary>
public partial class App : Avalonia.Application
{
    /// <inheritdoc />
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow
            {
                DataContext = ResolveViewModel()
            };
#if DEBUG
            desktop.MainWindow.AttachDevTools();
#endif
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static MainWindowViewModel? ResolveViewModel()
    {
        try
        {
            return AppHost.Services.GetRequiredService<MainWindowViewModel>();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
