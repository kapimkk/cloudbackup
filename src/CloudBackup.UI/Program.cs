using Avalonia;
using CloudBackup.Application.Cli;
using CloudBackup.Domain.Abstractions;
using CloudBackup.UI.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace CloudBackup.UI;

/// <summary>
/// Entrada única. Sem argumentos abre a janela; --run não inicializa o Avalonia.
/// </summary>
public static class Program
{
    /// <summary>
    /// Ponto de entrada. O atributo STAThread é exigido pelo modo gráfico no Windows.
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        var parsed = CliRunRequest.Parse(args);
        if (parsed.ShowHelp)
        {
            WindowsConsoleAttacher.TryAttach();
            Console.WriteLine(CliRunRequest.Usage);
            return 0;
        }

        if (parsed.HasError)
        {
            WindowsConsoleAttacher.TryAttach();
            Console.Error.WriteLine(parsed.Error);
            Console.Error.WriteLine();
            Console.Error.WriteLine(CliRunRequest.Usage);
            return 1;
        }

        if (parsed.IsHeadless)
            return HeadlessRunner.Run(parsed);

        return RunGui(args);
    }

    /// <summary>
    /// Configuração do Avalonia. O designer também chama este método.
    /// Não é usado no modo --run.
    /// </summary>
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static int RunGui(string[] args)
    {
        AppHost.Configure(includeConsoleLogger: false);
        try
        {
            try
            {
                AppHost.EnsurePortableFilesAsync(CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (Exception exception)
            {
                AppHost.Startup.PortableStorageError = exception.Message;
            }

            try
            {
                var logger = AppHost.Services.GetRequiredService<ILoggerService>();
                logger.LogInformationAsync("Aplicação iniciada. Modo: interface gráfica.").GetAwaiter().GetResult();
            }
            catch (Exception exception)
            {
                AppHost.Startup.PortableStorageError ??= exception.Message;
            }

            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            return 0;
        }
        finally
        {
            AppHost.DisposeAsync().GetAwaiter().GetResult();
        }
    }
}
