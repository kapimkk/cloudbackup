namespace CloudBackup.Application.Orchestration;

/// <summary>
/// Frase exigida pelo contrato da Fase 1 quando o modo headless dispara.
/// </summary>
public static class BackupLogMessages
{
    /// <summary>Linha fixa gravada no início de <c>RunAsync</c>.</summary>
    public const string HeadlessTriggered = "Headless backup triggered";
}
