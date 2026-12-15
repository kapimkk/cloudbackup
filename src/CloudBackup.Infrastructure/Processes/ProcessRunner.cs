using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Domain.Processes;

namespace CloudBackup.Infrastructure.Processes;

/// <summary>
/// Executa um processo sem shell, lendo stdout e stderr em paralelo.
/// </summary>
public sealed class ProcessRunner(ILoggerService logger) : IProcessRunner
{
    /// <inheritdoc />
    public async Task<ProcessResult> RunAsync(ProcessExecution execution, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(execution);
        if (string.IsNullOrWhiteSpace(execution.FileName))
            throw new BackupExecutionException("O executável do processo não foi informado.");

        var startInfo = new ProcessStartInfo
        {
            FileName = execution.FileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true
        };

        if (execution.ArgumentList is { Count: > 0 })
        {
            foreach (var argument in execution.ArgumentList)
                startInfo.ArgumentList.Add(argument);
        }
        else
        {
            startInfo.Arguments = execution.Arguments ?? string.Empty;
        }

        if (!string.IsNullOrWhiteSpace(execution.WorkingDirectory))
            startInfo.WorkingDirectory = execution.WorkingDirectory;

        startInfo.StandardOutputEncoding = execution.StandardOutputEncoding ?? Encoding.UTF8;
        startInfo.StandardErrorEncoding = execution.StandardErrorEncoding ?? Encoding.UTF8;

        foreach (var pair in execution.EnvironmentVariables)
        {
            if (string.IsNullOrWhiteSpace(pair.Key))
                continue;

            startInfo.Environment[pair.Key] = pair.Value ?? string.Empty;
        }

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        try
        {
            if (!process.Start())
                throw new BackupExecutionException($"Não foi possível iniciar '{execution.FileName}'.");
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            throw new BackupExecutionException(
                $"Não foi possível iniciar '{execution.FileName}'. Verifique se o programa está instalado e visível no PATH.",
                exception);
        }

        try
        {
            process.StandardInput.Close();
        }
        catch (IOException)
        {
        }

        await logger.LogInformationAsync($"Processo iniciado: {execution.FileName}.", cancellationToken).ConfigureAwait(false);

        using var timeout = execution.Timeout is { } limit && limit > TimeSpan.Zero
            ? new CancellationTokenSource(limit)
            : new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

        var output = PumpAsync(process.StandardOutput, error: false, execution.FileName, execution.LogCapturedOutput, linked.Token);
        var error = PumpAsync(process.StandardError, error: true, execution.FileName, execution.LogCapturedOutput, linked.Token);

        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            var standardOutput = await output.ConfigureAwait(false);
            var standardError = await error.ConfigureAwait(false);
            return ProcessResult.Completed(process.ExitCode, standardOutput, standardError);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            Kill(process);
            var standardOutput = await output.ConfigureAwait(false);
            var standardError = await error.ConfigureAwait(false);
            await logger.LogErrorAsync($"Processo {execution.FileName} excedeu o tempo limite.", cancellationToken: CancellationToken.None)
                .ConfigureAwait(false);
            return ProcessResult.Timeout(standardOutput, standardError);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            await DrainAsync(output, error).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<string> PumpAsync(
        StreamReader reader,
        bool error,
        string fileName,
        bool logLines,
        CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        try
        {
            while (true)
            {
                var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                    break;

                builder.AppendLine(line);
                if (!logLines || line.Length == 0)
                    continue;

                var message = fileName + ": " + line;
                if (error)
                    await logger.LogWarningAsync(message, cancellationToken).ConfigureAwait(false);
                else
                    await logger.LogInformationAsync(message, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException)
        {
        }

        return builder.ToString();
    }

    private static async Task DrainAsync(Task output, Task error)
    {
        try
        {
            await Task.WhenAll(output, error).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException)
        {
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException)
        {
        }
    }
}
