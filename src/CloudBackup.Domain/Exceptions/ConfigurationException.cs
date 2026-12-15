namespace CloudBackup.Domain.Exceptions;

/// <summary>
/// Falha ao ler, validar ou gravar um arquivo de configuração portátil.
/// O arquivo original não é substituído quando o JSON está inválido.
/// </summary>
public sealed class ConfigurationException : Exception
{
    /// <summary>
    /// Cria uma exceção com a mensagem apresentada ao operador.
    /// </summary>
    public ConfigurationException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Cria uma exceção preservando a causa original.
    /// </summary>
    public ConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
