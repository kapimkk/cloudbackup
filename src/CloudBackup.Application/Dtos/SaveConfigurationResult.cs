namespace CloudBackup.Application.Dtos;

/// <summary>Resultado da gravação da configuração.</summary>
public sealed class SaveConfigurationResult
{
    private SaveConfigurationResult(bool success, IReadOnlyList<string> errors)
    {
        Success = success;
        Errors = errors;
    }

    /// <summary>Verdadeiro quando o arquivo foi gravado.</summary>
    public bool Success { get; }

    /// <summary>Erros de validação ou de gravação.</summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>Erros reunidos numa única mensagem.</summary>
    public string Message => string.Join(Environment.NewLine, Errors);

    /// <summary>Cria um resultado bem-sucedido.</summary>
    public static SaveConfigurationResult Ok()
    {
        return new SaveConfigurationResult(true, []);
    }

    /// <summary>Cria um resultado com uma ou mais mensagens.</summary>
    public static SaveConfigurationResult Fail(IReadOnlyList<string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return new SaveConfigurationResult(false, errors);
    }
}
