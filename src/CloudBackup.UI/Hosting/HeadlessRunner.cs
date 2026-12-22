using CloudBackup.Application.Cli;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Infrastructure.Cleanup;
using CloudBackup.Infrastructure.Monitoring;
using CloudBackup.Infrastructure.Notifications;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.Infrastructure.Security;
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
        // Só usa o console de quem chamou (um terminal). Pelo Agendador não há console: criar um abriria
        // uma janela preta no meio da noite e, se alguém a fechasse, o backup seria interrompido.
        WindowsConsoleAttacher.TryAttach(allowNewConsole: false);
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

        IScheduledRunJournal? journalStarted = null;
        try
        {
            var logger = AppHost.Services.GetRequiredService<ILoggerService>();
            try
            {
                await AppHost.EnsurePortableFilesAsync(cancellation.Token);
                if (request.IsCleanLogs)
                    return await RunCleanupAsync(logger, cancellation.Token);

                var scope = request.JobId is null
                    ? "tarefas habilitadas"
                    : "tarefa " + request.JobId;
                await logger.LogInformationAsync(
                    "Aplicação iniciada. Modo: linha de comando (" + scope + ").",
                    cancellation.Token);

                var journal = AppHost.Services.GetRequiredService<IScheduledRunJournal>();
                await journal.StartAsync(CancellationToken.None);
                journalStarted = journal;

                // Com senha mestra, o backup só roda num computador já desbloqueado (chave guardada pelo Windows).
                var vault = AppHost.Services.GetRequiredService<SecretVault>();
                if (vault.Exists && !vault.TryUnlockFromMachine())
                {
                    const string locked = "Este computador ainda não foi desbloqueado: abra o CloudBackup aqui uma vez e digite a senha mestra. Nada foi enviado.";
                    await logger.LogErrorAsync(locked, cancellationToken: cancellation.Token);
                    await journal.FinishAsync(false, locked, CancellationToken.None);
                    TryWriteError(locked);
                    await NotifyAsync(false, "Backup não rodou", locked, CancellationToken.None);
                    return 1;
                }

                VaultMigration.EncryptPortableSecrets(AppHost.Services.GetRequiredService<PortablePaths>(), vault);
                await NetworkReadiness.WaitAsync(logger, TimeSpan.FromMinutes(3), TimeSpan.FromSeconds(10), cancellationToken: cancellation.Token);
                var orchestrator = AppHost.Services.GetRequiredService<IBackupOrchestrator>();
                var result = await orchestrator.RunAsync(request.JobId, cancellation.Token);
                var nothingRan = result.JobsConsidered == 0 && result.Artifacts.Count == 0;
                // Sem backup ligado nada vai para o Drive: a tela mostra em vermelho para não parecer que deu certo.
                await journal.FinishAsync(
                    result.Succeeded && !nothingRan,
                    nothingRan ? "Nenhum backup ligado em 2. Backups: nada foi enviado ao Drive." : result.Message,
                    CancellationToken.None);
                await logger.LogInformationAsync("Log do dia: " + logger.DailyLogFilePath, cancellation.Token);
                var noJobs = result.JobsConsidered == 0 && result.Artifacts.Count == 0;
                if (!noJobs)
                {
                    await NotifyAsync(
                        result.Succeeded,
                        result.Succeeded ? "Backup concluído" : "Backup com falha",
                        result.Succeeded ? result.Message : result.Message + " Abra o CloudBackup e veja Registros.",
                        cancellation.Token);
                }

                await CheckMachinesAsync(logger, cancellation.Token);
                return result.Succeeded ? 0 : 1;
            }
            catch (OperationCanceledException)
            {
                await TryLogAsync(logger, warning: true, "Execução cancelada.");
                if (journalStarted is not null)
                    await journalStarted.FinishAsync(false, "Execução cancelada.", CancellationToken.None);
                return 1;
            }
            catch (Exception exception)
            {
                if (journalStarted is not null)
                    await journalStarted.FinishAsync(false, exception.Message, CancellationToken.None);
                await TryLogAsync(logger, warning: false, "Falha na execução headless.", exception);
                TryWriteError(exception.Message);
                await NotifyAsync(false, "CloudBackup falhou", exception.Message, CancellationToken.None);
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

    private static async Task<int> RunCleanupAsync(ILoggerService logger, CancellationToken cancellationToken)
    {
        await logger.LogInformationAsync("Aplicação iniciada. Modo: linha de comando (limpeza de logs).", cancellationToken);
        var cleanup = AppHost.Services.GetRequiredService<LogCleanupService>();
        var result = await cleanup.RunConfiguredAsync(cancellationToken);
        await NotifyAsync(
            result.Succeeded,
            result.Succeeded ? "Limpeza de logs concluída" : "Limpeza de logs com problema",
            result.Summary(simulation: false),
            cancellationToken);
        return result.Succeeded ? 0 : 1;
    }

    /// <summary>
    /// Depois do backup, olha a pasta do Drive: uma máquina desligada não avisa sozinha, então as outras avisam por ela.
    /// O resultado deste backup não muda se a consulta falhar.
    /// </summary>
    private static async Task CheckMachinesAsync(ILoggerService logger, CancellationToken cancellationToken)
    {
        try
        {
            var config = await AppHost.Services.GetRequiredService<IConfigService>().LoadAsync(cancellationToken);
            if (!config.Notifications.NotifyOnLateMachine)
                return;

            var monitor = AppHost.Services.GetRequiredService<MachineMonitor>();
            var overview = await monitor.CheckAsync(cancellationToken);
            foreach (var alert in overview.Alerts)
                await logger.LogWarningAsync("Situação das máquinas: " + alert.Message, cancellationToken);

            var fresh = monitor.TakeNewAlerts(overview, DateTimeOffset.Now);
            if (fresh.Count == 0)
                return;

            var text = fresh.Count == 1 ? fresh[0].Message : $"{fresh.Count} avisos. {fresh[0].Message} Abra Situação das máquinas para ver todos.";
            await AppHost.Services.GetRequiredService<SystemNotifier>()
                .NotifyAsync("CloudBackup: Situação das máquinas", text, true, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await TryLogAsync(logger, warning: true, "Situação das máquinas não conferida: " + exception.Message);
        }
    }

    /// <summary>Respeita as preferências de aviso do config.json.</summary>
    private static async Task NotifyAsync(bool succeeded, string title, string message, CancellationToken cancellationToken)
    {
        try
        {
            var config = await AppHost.Services.GetRequiredService<IConfigService>().LoadAsync(cancellationToken);
            var wanted = succeeded ? config.Notifications.NotifyOnSuccess : config.Notifications.NotifyOnFailure;
            if (!wanted)
                return;

            await AppHost.Services.GetRequiredService<SystemNotifier>().NotifyAsync("CloudBackup: " + title, message, !succeeded, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            TryWriteError("Aviso do sistema não exibido: " + exception.Message);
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
