using System.Text;
using System.Xml;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Domain.Processes;
using CloudBackup.Domain.Scheduling;
using CloudBackup.Infrastructure.Portability;

namespace CloudBackup.Infrastructure.Scheduling;

/// <summary>
/// Registra a tarefa no Agendador do Windows com schtasks e um XML, sem pedir elevação.
/// </summary>
/// <remarks><paramref name="elevated"/> só é passado nos testes; o padrão é o processo atual estar como administrador.</remarks>
public sealed class WindowsTaskSchedulerService(IProcessRunner processRunner, PortablePaths paths, ILoggerService logger, ScheduleProfile? profile = null, bool? elevated = null, Func<bool>? hasBattery = null) : ITaskSchedulerService
{
    private readonly Func<bool> _hasBattery = hasBattery ?? WindowsPowerPolicy.HasBattery;
    private readonly ScheduleProfile _profile = profile ?? ScheduleProfile.Backup;
    private readonly bool _elevated = elevated ?? Security.Elevation.IsElevated;

    /// <summary>Nome fixo da tarefa, dentro da pasta CloudBackupPortable.</summary>
    public const string TaskName = @"\CloudBackupPortable\AutoBackup";

    private static readonly Encoding SchtasksXmlEncoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: true);

    /// <inheritdoc />
    public async Task<ScheduleStatusInfo> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var probe = await RunSchtasksAsync(["/Query", "/TN", _profile.WindowsTaskName], Encoding.Default, cancellationToken)
            .ConfigureAwait(false);
        EnsureResponded(probe, "consultar");
        if (IsAccessDenied(probe))
            throw AccessDenied();

        if (probe.ExitCode != 0)
        {
            return ScheduleStatusInfo.NotRegistered(
                ScheduleStatusInfo.WindowsPlatform,
                "Nenhum agendamento de " + _profile.Title + " do CloudBackup está registrado para este usuário.");
        }

        var result = await RunSchtasksAsync(
                ["/Query", "/TN", _profile.WindowsTaskName, "/XML"],
                SchtasksXmlEncoding,
                cancellationToken,
                Encoding.Default)
            .ConfigureAwait(false);
        EnsureResponded(result, "consultar");
        if (IsAccessDenied(result))
            throw AccessDenied();

        WindowsScheduledTaskXml.ScheduledCommand registered;
        WindowsScheduledTaskXml.ScheduledState state;
        try
        {
            registered = WindowsScheduledTaskXml.ReadExecution(result.StandardOutput);
            state = WindowsScheduledTaskXml.ReadState(result.StandardOutput);
        }
        catch (System.Xml.XmlException)
        {
            registered = new WindowsScheduledTaskXml.ScheduledCommand(null, null);
            state = new WindowsScheduledTaskXml.ScheduledState(true, false);
        }

        if (registered.FileName is null)
        {
            return new ScheduleStatusInfo(
                true,
                ScheduleStatusInfo.WindowsPlatform,
                null,
                false,
                "A tarefa existe, mas o executável registrado não pôde ser lido.");
        }

        var launch = PortableLaunchCommand.Resolve(_profile.LaunchArgument);
        var mismatch = !launch.Matches(registered.FileName, registered.Arguments);
        var outdated = !state.WakesComputer;
        string summary;
        if (mismatch)
            summary = "O agendador aponta para outro executável. A pasta portátil foi movida. Configure o agendamento de novo.";
        else if (!state.Enabled)
            summary = "A tarefa está registrada, mas desativada no Agendador do Windows: ela não roda no horário.";
        else if (outdated)
            summary = "A tarefa foi criada por uma versão antiga e não acorda o computador. Clique em Ativar agendamento para regravá-la.";
        else
            summary = "Agendamento registrado no Agendador de Tarefas do Windows. O Windows acorda o computador no horário.";

        var power = await PowerWarningAsync(cancellationToken).ConfigureAwait(false);
        return new ScheduleStatusInfo(true, ScheduleStatusInfo.WindowsPlatform, registered.FileName, mismatch, summary, state.Enabled, outdated, power);
    }

    private async Task<string> PowerWarningAsync(CancellationToken cancellationToken)
    {
        try
        {
            var query = await processRunner.RunAsync(new ProcessExecution
            {
                FileName = "powercfg.exe",
                ArgumentList = ["/query", "SCHEME_CURRENT", "SUB_SLEEP", "RTCWAKE"],
                StandardOutputEncoding = Encoding.Default,
                StandardErrorEncoding = Encoding.Default,
                LogCapturedOutput = false,
                Timeout = TimeSpan.FromSeconds(15)
            }, cancellationToken).ConfigureAwait(false);
            if (query.TimedOut || query.ExitCode != 0)
                return string.Empty;

            return WindowsPowerPolicy.Describe(WindowsPowerPolicy.ParseWakeTimers(query.StandardOutput), _hasBattery());
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return string.Empty;
        }
    }

    /// <inheritdoc />
    public async Task RegisterOrUpdateScheduleAsync(ScheduleSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Normalize();
        var errors = settings.Validate();
        if (errors.Count > 0)
            throw new BackupExecutionException(string.Join(Environment.NewLine, errors));

        var launch = PortableLaunchCommand.Resolve(_profile.LaunchArgument);
        Directory.CreateDirectory(paths.LogsDirectory);
        var xmlPath = Path.Combine(paths.TempDirectory, "schedule-task-" + Guid.NewGuid().ToString("N") + ".xml");
        Directory.CreateDirectory(paths.TempDirectory);
        var document = WindowsScheduledTaskXml.Create(
            settings,
            launch,
            CurrentUser(),
            _profile.Description,
            highestPrivileges: _elevated);
        var writerSettings = new XmlWriterSettings
        {
            Encoding = SchtasksXmlEncoding,
            Indent = true,
            OmitXmlDeclaration = false,
            Async = true
        };

        await using (var stream = new FileStream(xmlPath, FileMode.Create, FileAccess.Write, FileShare.None))
        await using (var writer = XmlWriter.Create(stream, writerSettings))
        {
            document.Save(writer);
        }

        try
        {
            var result = await RunSchtasksAsync(
                    ["/Create", "/TN", _profile.WindowsTaskName, "/XML", xmlPath, "/F"],
                    Encoding.Default,
                    cancellationToken)
                .ConfigureAwait(false);
            EnsureResponded(result, "registrar");
            if (IsAccessDenied(result))
                throw AccessDenied();

            if (result.ExitCode != 0)
            {
                throw new BackupExecutionException(
                    "O schtasks não registrou o agendamento. " + FirstLine(result.StandardError, result.StandardOutput));
            }
        }
        finally
        {
            TryDelete(xmlPath);
        }

        await logger.LogInformationAsync(
                "Agendamento de " + _profile.Title + " do Windows atualizado para " + launch.FileName + " " + _profile.LaunchArgument + ".",
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task UnregisterScheduleAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunSchtasksAsync(["/Delete", "/TN", _profile.WindowsTaskName, "/F"], Encoding.Default, cancellationToken)
            .ConfigureAwait(false);
        EnsureResponded(result, "remover");
        if (IsAccessDenied(result))
            throw AccessDenied();

        if (result.ExitCode != 0 && !LooksMissing(result))
        {
            throw new BackupExecutionException(
                "O schtasks não removeu o agendamento. " + FirstLine(result.StandardError, result.StandardOutput));
        }

        await logger.LogInformationAsync("Agendamento de " + _profile.Title + " do Windows removido.", cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task RunNowAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunSchtasksAsync(["/Run", "/TN", _profile.WindowsTaskName], Encoding.Default, cancellationToken)
            .ConfigureAwait(false);
        EnsureResponded(result, "executar");
        if (IsAccessDenied(result))
            throw AccessDenied();

        if (result.ExitCode == 0)
            return;

        var text = result.StandardError + "\n" + result.StandardOutput;
        if (text.Contains("desabilitad", StringComparison.OrdinalIgnoreCase)
            || text.Contains("desativad", StringComparison.OrdinalIgnoreCase)
            || text.Contains("disabled", StringComparison.OrdinalIgnoreCase))
        {
            throw new BackupExecutionException(
                "A tarefa está desativada no Agendador do Windows, por isso o Executar não faz nada. Clique em Ativar agendamento para ligá-la.");
        }

        if (LooksMissing(result))
            throw new BackupExecutionException("A tarefa não existe no Agendador do Windows. Clique em Ativar agendamento.");

        throw new BackupExecutionException("O Agendador do Windows não iniciou a tarefa. " + FirstLine(result.StandardError, result.StandardOutput));
    }

    private Task<ProcessResult> RunSchtasksAsync(
        IReadOnlyList<string> arguments,
        Encoding standardOutputEncoding,
        CancellationToken cancellationToken,
        Encoding? standardErrorEncoding = null)
    {
        return processRunner.RunAsync(new ProcessExecution
        {
            FileName = "schtasks.exe",
            ArgumentList = arguments,
            StandardOutputEncoding = standardOutputEncoding,
            StandardErrorEncoding = standardErrorEncoding ?? standardOutputEncoding,
            LogCapturedOutput = false,
            Timeout = TimeSpan.FromSeconds(30)
        }, cancellationToken);
    }

    private static string CurrentUser()
    {
        var domain = Environment.UserDomainName;
        var name = Environment.UserName;
        if (string.IsNullOrWhiteSpace(name))
            throw new BackupExecutionException("Não foi possível identificar o usuário atual para o agendamento.");

        if (string.IsNullOrWhiteSpace(domain) || domain.Equals(name, StringComparison.OrdinalIgnoreCase))
            return name;

        return domain + "\\" + name;
    }

    private static void EnsureResponded(ProcessResult result, string action)
    {
        if (result.TimedOut)
            throw new BackupExecutionException($"O schtasks não respondeu a tempo ao {action} o agendamento.");
    }

    private static bool IsAccessDenied(ProcessResult result)
    {
        var text = result.StandardError + "\n" + result.StandardOutput;
        return text.Contains("Access is denied", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Acesso negado", StringComparison.OrdinalIgnoreCase)
            || text.Contains("0x80070005", StringComparison.OrdinalIgnoreCase);
    }

    private static bool LooksMissing(ProcessResult result)
    {
        var text = result.StandardError + "\n" + result.StandardOutput;
        return text.Contains("cannot find", StringComparison.OrdinalIgnoreCase)
            || text.Contains("não pode encontrar", StringComparison.OrdinalIgnoreCase)
            || text.Contains("não existe", StringComparison.OrdinalIgnoreCase);
    }

    private BackupExecutionException AccessDenied()
    {
        return new BackupExecutionException(
            _elevated
                ? "O Agendador de Tarefas recusou o pedido mesmo como administrador. A política do computador pode estar bloqueando o schtasks."
                : "O Agendador de Tarefas recusou o pedido. Se a tarefa foi criada antes com o CloudBackup aberto como administrador, use 'Reabrir como administrador' para alterá-la ou removê-la. A política do computador também pode bloquear o schtasks.");
    }

    private static string FirstLine(string error, string output)
    {
        var text = string.IsNullOrWhiteSpace(error) ? output : error;
        var line = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return string.IsNullOrWhiteSpace(line) ? "Sem detalhe do schtasks." : line.Trim();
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
