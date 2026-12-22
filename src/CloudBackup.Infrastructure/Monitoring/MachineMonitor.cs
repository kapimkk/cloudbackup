using System.Globalization;
using System.Text.Json;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Monitoring;
using CloudBackup.Infrastructure.Portability;

namespace CloudBackup.Infrastructure.Monitoring;

/// <summary>
/// Lê a pasta do Drive e diz a situação de cada máquina. Como a leitura é do Drive, uma máquina desligada
/// ou com o agendamento parado é percebida pelas outras.
/// </summary>
public sealed class MachineMonitor(
    IDriveRestoreService drive,
    IConfigService configService,
    IInstallationIdentity identity,
    PortablePaths paths)
{
    /// <summary>Controle dos avisos já mostrados, dentro de <c>logs/</c>.</summary>
    public const string NoticesFileName = "avisos-maquinas.json";

    /// <summary>Consulta o Drive e analisa.</summary>
    public async Task<MachineOverview> CheckAsync(CancellationToken cancellationToken = default)
    {
        var config = await configService.LoadAsync(cancellationToken).ConfigureAwait(false);
        var files = await drive.ListBackupsAsync(cancellationToken).ConfigureAwait(false);
        var overview = MachineAnalyzer.Analyze(
            files,
            DateTimeOffset.Now,
            new MachineRules(config.Notifications.LateAfterDays, config.Notifications.IgnoredMachines),
            identity);

        DriveQuota? quota = null;
        try
        {
            quota = await drive.GetQuotaAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // O espaço da conta é um extra: sem ele a situação das máquinas continua valendo.
        }

        return overview with { Quota = quota };
    }

    /// <summary>Avisos que ainda não apareceram hoje; marca-os como mostrados.</summary>
    public IReadOnlyList<MachineAlert> TakeNewAlerts(MachineOverview overview, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(overview);
        var today = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var path = Path.Combine(paths.LogsDirectory, NoticesFileName);
        var shown = ReadShown(path);
        var fresh = overview.Alerts.Where(alert => !shown.TryGetValue(alert.Key, out var day) || day != today).ToList();

        // Só os avisos que continuam valendo ficam no controle: se a máquina voltar e parar de novo, avisa de novo.
        var next = overview.Alerts.ToDictionary(alert => alert.Key, _ => today, StringComparer.Ordinal);
        try
        {
            Directory.CreateDirectory(paths.LogsDirectory);
            File.WriteAllText(path, JsonSerializer.Serialize(next));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Sem o controle, o pior caso é repetir o aviso.
        }

        return fresh;
    }

    private static Dictionary<string, string> ReadShown(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? [] : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }
}
