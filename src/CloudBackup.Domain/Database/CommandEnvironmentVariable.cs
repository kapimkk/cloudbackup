namespace CloudBackup.Domain.Database;

/// <summary>
/// Variável de ambiente aplicada ao processo do dump numa fase posterior.
/// O valor é um modelo, como <c>{password}</c>, e não a senha real.
/// </summary>
public sealed class CommandEnvironmentVariable
{
    /// <summary>Nome da variável. Exemplo: PGPASSWORD.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Modelo do valor. Exemplo: {password}.</summary>
    public string ValueTemplate { get; set; } = string.Empty;

    /// <summary>Explicação curta para quem edita o JSON.</summary>
    public string Description { get; set; } = string.Empty;
}
