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
}
