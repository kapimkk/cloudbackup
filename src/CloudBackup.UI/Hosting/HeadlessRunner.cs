using CloudBackup.Application.Cli;
using CloudBackup.Domain.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace CloudBackup.UI.Hosting;

/// <summary>
/// Executa --run sem inicializar o Avalonia.
/// </summary>
internal static class HeadlessRunner
{
    /// <summary>
    /// Anexa o console, resolve o orquestrador e devolve 0 ou 1.
    /// </summary>
    public static int Run(CliRunRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        WindowsConsoleAttacher.TryAttach();
        return RunAsync(request).GetAwaiter().GetResult();
    }

    private static async Task<int> RunAsync(CliRunRequest request)
    {
        AppHost.Configure(includeConsoleLogger: true);
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler? cancelHandler = null;

        try
        {
            cancelHandler = (_, args) =>
            {
                args.Cancel = true;
                cancellation.Cancel();
            };
            Console.CancelKeyPress += cancelHandler;
        }
        catch (InvalidOperationException)
        {
            cancelHandler = null;
        }

        try
        {
            var logger = AppHost.Services.GetRequiredService<ILoggerService>();
            try
            {
                await AppHost.EnsurePortableFilesAsync(cancellation.Token);
                var scope = request.JobId is null
                    ? "tarefas habilitadas"
                    : "tarefa " + request.JobId;
                await logger.LogInformationAsync(
                    "Aplicação iniciada. Modo: linha de comando (" + scope + ").",
                    cancellation.Token);

                var orchestrator = AppHost.Services.GetRequiredService<IBackupOrchestrator>();
                var result = await orchestrator.RunAsync(request.JobId, cancellation.Token);
                await logger.LogInformationAsync("Log do dia: " + logger.DailyLogFilePath, cancellation.Token);
                return result.Succeeded ? 0 : 1;
            }
            catch (OperationCanceledException)
            {
                await TryLogAsync(logger, warning: true, "Execução cancelada.");
                return 1;
            }
            catch (Exception exception)
            {
                await TryLogAsync(logger, warning: false, "Falha na execução headless.", exception);
                TryWriteError(exception.Message);
                return 1;
            }
        }
        finally
        {
            if (cancelHandler is not null)
                Console.CancelKeyPress -= cancelHandler;

            await AppHost.DisposeAsync();
        }
    }

    private static async Task TryLogAsync(ILoggerService logger, bool warning, string message, Exception? exception = null)
    {
        try
        {
            if (warning)
                await logger.LogWarningAsync(message);
            else
                await logger.LogErrorAsync(message, exception);
        }
        catch (Exception)
        {
            TryWriteError(message);
        }
    }

    private static void TryWriteError(string message)
    {
        try
        {
            Console.Error.WriteLine(message);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
        }
    }
}
