namespace CloudBackup.UI.ViewModels;

/// <summary>Motor de banco carregado de db_commands.json.</summary>
public sealed class EngineOption
{
    /// <summary>Chave gravada em engineKey.</summary>
    public required string Key { get; init; }

    /// <summary>Nome mostrado no combo.</summary>
    public required string Label { get; init; }

    /// <summary>Modelo de comando, ainda com marcadores.</summary>
    public required string CommandTemplate { get; init; }

    /// <inheritdoc />
    public override string ToString()
    {
        if (string.IsNullOrWhiteSpace(Label) || Label.Equals(Key, StringComparison.OrdinalIgnoreCase))
            return Key;

        return Label + " (" + Key + ")";
    }
}
