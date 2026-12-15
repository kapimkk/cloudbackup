namespace CloudBackup.UI.Hosting;

/// <summary>
/// Estado criado antes da janela, usado para mostrar falha ao preparar os JSON.
/// </summary>
public sealed class StartupState
{
    /// <summary>
    /// Mensagem da falha ao criar os arquivos portáteis, ou nulo.
    /// </summary>
    public string? PortableStorageError { get; set; }
}
