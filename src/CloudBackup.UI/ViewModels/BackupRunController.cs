using CloudBackup.Domain.Abstractions;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Dispara o orquestrador sem travar a janela e acompanha a última linha do log.
/// </summary>
public sealed class BackupRunController
{
    private const int MaxLogChars = 200_000;

    private readonly IBackupOrchestrator _orchestrator;
    private readonly ILoggerService _logger;
    private readonly UiActivity _activity;
    private readonly LogsViewModel _logs;

    /// <summary>Cria o controlador com o orquestrador e o leitor de log.</summary>
    public BackupRunController(
        IBackupOrchestrator orchestrator,
        ILoggerService logger,
        UiActivity activity,
        LogsViewModel logs)
    {
        _orchestrator = orchestrator;
        _logger = logger;
        _activity = activity;
        _logs = logs;
    }

    /// <summary>
    /// Executa as tarefas habilitadas quando <paramref name="jobId"/> é nulo,
    /// ou uma tarefa mesmo desligada quando o id é informado.
    /// </summary>
    public async Task RunAsync(string? jobId)
    {
        if (_activity.IsRunning)
        {
            _activity.Info("Já existe uma execução em andamento.");
            return;
        }

        try
        {
            _activity.IsRunning = true;
            _activity.Info(jobId is null
                ? "Executando os backups habilitados de config.json..."
                : "Executando a tarefa selecionada...");

            var run = _orchestrator.RunAsync(jobId);
            while (!run.IsCompleted)
            {
                await Task.WhenAny(run, Task.Delay(600));
                await _logs.RefreshLogsAsync();
                var line = LastNonEmptyLine(_logs.LogContent);
                if (!string.IsNullOrWhiteSpace(line))
                    _activity.Progress(line);
            }

            var result = await run;
            await _logs.RefreshLogsAsync();
            if (result.Succeeded)
                _activity.Success(result.Message);
            else
                _activity.Error(result.Message);
        }
        catch (OperationCanceledException)
        {
            _activity.Error("Execução cancelada.");
        }
        catch (Exception exception)
        {
            _activity.Error(exception.Message);
        }
        finally
        {
            _activity.IsRunning = false;
        }
    }

    private static string? LastNonEmptyLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.Length == 0 ? null : lines[^1];
    }
}
