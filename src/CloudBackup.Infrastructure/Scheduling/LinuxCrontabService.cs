using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Domain.Processes;
using CloudBackup.Domain.Scheduling;
using CloudBackup.Infrastructure.Portability;

namespace CloudBackup.Infrastructure.Scheduling;

/// <summary>
/// Mantém uma única linha no crontab do usuário e preserva as demais.
/// </summary>
public sealed class LinuxCrontabService(IProcessRunner processRunner, PortablePaths paths, ILoggerService logger, ScheduleProfile? profile = null) : ITaskSchedulerService
{
    private readonly ScheduleProfile _profile = profile ?? ScheduleProfile.Backup;

    /// <inheritdoc />
    public async Task<ScheduleStatusInfo> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var lines = await ReadAsync(cancellationToken).ConfigureAwait(false);
        var managed = CrontabDocument.FindManaged(lines, _profile.CronMarker);
        if (managed is null)
        {
            return ScheduleStatusInfo.NotRegistered(
                ScheduleStatusInfo.LinuxPlatform,
                "Nenhuma linha do CloudBackup está no crontab deste usuário.");
        }

        var executable = CrontabDocument.ReadExecutable(managed);
        var launch = PortableLaunchCommand.Resolve(_profile.LaunchArgument);
        var mismatch = !string.IsNullOrWhiteSpace(executable)
            && !launch.Matches(executable, CrontabDocument.ReadArguments(managed));
        var disabled = managed.TrimStart().StartsWith('#');
        var summary = mismatch
            ? "O crontab aponta para outro executável. A pasta portátil foi movida. Configure o agendamento de novo."
            : disabled
                ? "A linha do CloudBackup está no crontab, comentada, e não dispara."
                : "Agendamento registrado no crontab deste usuário.";

        return new ScheduleStatusInfo(true, ScheduleStatusInfo.LinuxPlatform, executable, mismatch, summary);
    }

    /// <inheritdoc />
    public async Task RegisterOrUpdateScheduleAsync(ScheduleSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Normalize();
        var errors = settings.Validate();
        if (errors.Count > 0)
            throw new BackupExecutionException(string.Join(Environment.NewLine, errors));

        Directory.CreateDirectory(paths.LogsDirectory);
        var launch = PortableLaunchCommand.Resolve(_profile.LaunchArgument);
        var line = CrontabDocument.BuildLine(
            ScheduleExpression.ToCron(settings),
            launch,
            Path.Combine(paths.LogsDirectory, "cron-bootstrap.log"),
            _profile.CronMarker);
        if (!settings.Enabled)
            line = "# " + line;

        var updated = CrontabDocument.Upsert(await ReadAsync(cancellationToken).ConfigureAwait(false), line, _profile.CronMarker);
        await WriteAsync(updated, cancellationToken).ConfigureAwait(false);
        await logger.LogInformationAsync(
                "Crontab atualizado para executar " + launch.FileName + " " + _profile.LaunchArgument + ".",
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task UnregisterScheduleAsync(CancellationToken cancellationToken = default)
    {
        var updated = CrontabDocument.Remove(await ReadAsync(cancellationToken).ConfigureAwait(false), _profile.CronMarker);
        await WriteAsync(updated, cancellationToken).ConfigureAwait(false);
        await logger.LogInformationAsync("Linha do CloudBackup removida do crontab.", cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<string>> ReadAsync(CancellationToken cancellationToken)
    {
        var result = await processRunner.RunAsync(new ProcessExecution
        {
            FileName = "crontab",
            ArgumentList = ["-l"],
            Timeout = TimeSpan.FromSeconds(30)
        }, cancellationToken).ConfigureAwait(false);

        if (result.TimedOut)
            throw new BackupExecutionException("O crontab não respondeu a tempo ao ler o agendamento.");

        return CrontabDocument.Read(result.ExitCode, result.StandardOutput, result.StandardError);
    }

    private async Task WriteAsync(IReadOnlyList<string> lines, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(paths.TempDirectory);
        var file = Path.Combine(paths.TempDirectory, "crontab-cloudbackup-" + Guid.NewGuid().ToString("N") + ".txt");
        await File.WriteAllTextAsync(file, CrontabDocument.ToFileContent(lines), cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await processRunner.RunAsync(new ProcessExecution
            {
                FileName = "crontab",
                ArgumentList = [file],
                Timeout = TimeSpan.FromSeconds(30)
            }, cancellationToken).ConfigureAwait(false);

            if (result.TimedOut)
                throw new BackupExecutionException("O crontab não respondeu a tempo ao gravar o agendamento.");

            if (result.ExitCode != 0 && CrontabDocument.IsNotAllowed(result.StandardError + result.StandardOutput))
                throw new BackupExecutionException(CrontabDocument.NotAllowedMessage);

            if (result.ExitCode != 0)
            {
                throw new BackupExecutionException(
                    "O crontab não aceitou o agendamento. " + FirstLine(result.StandardError, result.StandardOutput));
            }
        }
        finally
        {
            TryDelete(file);
        }
    }

    private static string FirstLine(string error, string output)
    {
        var text = string.IsNullOrWhiteSpace(error) ? output : error;
        var line = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return string.IsNullOrWhiteSpace(line) ? "Sem detalhe do crontab." : line.Trim();
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
