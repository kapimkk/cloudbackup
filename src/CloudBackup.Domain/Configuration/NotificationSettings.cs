namespace CloudBackup.Domain.Configuration;

/// <summary>
/// Avisos do sistema ao fim das execuções automáticas.
/// </summary>
public sealed class NotificationSettings
{
    /// <summary>Mostra uma notificação quando um backup ou limpeza falha.</summary>
    public bool NotifyOnFailure { get; set; } = true;

    /// <summary>Mostra uma notificação também quando tudo dá certo.</summary>
    public bool NotifyOnSuccess { get; set; }

    /// <summary>Depois do backup agendado, confere as outras máquinas da pasta e avisa se alguma parou.</summary>
    public bool NotifyOnLateMachine { get; set; } = true;

    /// <summary>Dias sem backup para considerar uma máquina atrasada. Zero desliga.</summary>
    public int LateAfterDays { get; set; } = 2;

    /// <summary>Máquinas que não geram mais aviso (aposentadas).</summary>
    public List<string> IgnoredMachines { get; set; } = [];
}
