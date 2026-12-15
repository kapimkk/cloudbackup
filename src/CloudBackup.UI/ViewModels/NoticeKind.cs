namespace CloudBackup.UI.ViewModels;

/// <summary>Tom do aviso mostrado na barra superior.</summary>
public enum NoticeKind
{
    /// <summary>Estado neutro.</summary>
    Info = 0,

    /// <summary>Operação concluída.</summary>
    Success = 1,

    /// <summary>Operação recusada ou falha.</summary>
    Error = 2
}
