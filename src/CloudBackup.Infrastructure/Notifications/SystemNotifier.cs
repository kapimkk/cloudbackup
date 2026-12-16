using System.Security;
using System.Text;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Processes;

namespace CloudBackup.Infrastructure.Notifications;

/// <summary>
/// Mostra uma notificação do sistema: toast no Windows e <c>notify-send</c> no Linux.
/// Uma falha aqui só vai para o log; nunca derruba o backup.
/// </summary>
public sealed class SystemNotifier(IProcessRunner processRunner, ILoggerService logger)
{
    private const string PowerShellAppId = @"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe";

    /// <summary>Envia a notificação e espera no máximo alguns segundos.</summary>
    public async Task NotifyAsync(string title, string message, bool isError, CancellationToken cancellationToken = default)
    {
        try
        {
            ProcessExecution? execution = null;
            if (OperatingSystem.IsWindows())
            {
                execution = new ProcessExecution
                {
                    FileName = "powershell.exe",
                    ArgumentList = ["-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-EncodedCommand", Encode(BuildToastScript(title, message))],
                    LogCapturedOutput = false,
                    Timeout = TimeSpan.FromSeconds(20)
                };
            }
            else if (OperatingSystem.IsLinux())
            {
                execution = new ProcessExecution
                {
                    FileName = "notify-send",
                    ArgumentList = ["--app-name=CloudBackup", isError ? "--urgency=critical" : "--urgency=normal", title, message],
                    LogCapturedOutput = false,
                    Timeout = TimeSpan.FromSeconds(10)
                };
            }

            if (execution is null)
                return;

            var result = await processRunner.RunAsync(execution, cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
                await logger.LogWarningAsync("A notificação do sistema não pôde ser exibida.", cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await logger.LogWarningAsync("A notificação do sistema não pôde ser exibida: " + exception.Message, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Script do toast, com título e texto escapados para XML e para aspas simples do PowerShell.</summary>
    public static string BuildToastScript(string title, string message)
    {
        var xml = "<toast><visual><binding template='ToastGeneric'><text>" + Escape(title) + "</text><text>" + Escape(message) + "</text></binding></visual></toast>";
        return string.Join("\n",
            "[Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] | Out-Null",
            "[Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime] | Out-Null",
            "$xml = New-Object Windows.Data.Xml.Dom.XmlDocument",
            "$xml.LoadXml('" + xml.Replace("'", "''", StringComparison.Ordinal) + "')",
            "$toast = [Windows.UI.Notifications.ToastNotification]::new($xml)",
            "[Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier('" + PowerShellAppId + "').Show($toast)");
    }

    private static string Escape(string text)
    {
        var trimmed = text.Length > 300 ? text[..300] + "..." : text;
        return SecurityElement.Escape(trimmed) ?? string.Empty;
    }

    private static string Encode(string script) => Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
}
