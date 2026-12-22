namespace CloudBackup.Domain.Backups;

/// <summary>Regras da senha do ZIP.</summary>
public static class ZipPasswordRules
{
    /// <summary>Tamanho mínimo.</summary>
    public const int MinimumLength = 10;

    /// <summary>
    /// Confere a senha; devolve o problema ou vazio. Só ASCII: com acento, cada programa de ZIP
    /// converte a senha de um jeito e o arquivo poderia não abrir em outro lugar.
    /// </summary>
    public static string Validate(string? password)
    {
        if (string.IsNullOrEmpty(password))
            return "Digite a senha do ZIP.";

        if (password.Length < MinimumLength)
            return $"A senha do ZIP precisa ter pelo menos {MinimumLength} caracteres. Uma frase longa é melhor.";

        if (password.Any(character => character is < ' ' or > '~'))
            return "Na senha do ZIP use só letras sem acento, números, espaço e símbolos comuns, para ela abrir em qualquer programa.";

        return string.Empty;
    }
}
