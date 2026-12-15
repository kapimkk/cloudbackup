namespace CloudBackup.Domain.Exceptions;

/// <summary>
/// Falha ao preparar, compactar ou concluir o artefato local de uma tarefa.
/// A mensagem é segura para log: não inclui senha nem a linha de comando.
/// </summary>
public sealed class BackupExecutionException : Exception
{
    /// <summary>Cria a exceção com a mensagem apresentada ao operador.</summary>
    public BackupExecutionException(string message)
        : base(message)
    {
    }

    /// <summary>Cria a exceção preservando a causa original.</summary>
    public BackupExecutionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
