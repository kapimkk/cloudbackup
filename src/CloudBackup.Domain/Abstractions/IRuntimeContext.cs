namespace CloudBackup.Domain.Abstractions;

/// <summary>
/// Diz se a execução atual pode abrir um navegador para autorizar o Google.
/// No modo <c>--run</c> isso fica desligado.
/// </summary>
public interface IRuntimeContext
{
    /// <summary>Verdadeiro na interface gráfica. Falso na linha de comando.</summary>
    bool AllowInteractiveAuthorization { get; }
}
