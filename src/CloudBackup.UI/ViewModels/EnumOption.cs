using CloudBackup.Domain.Enums;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Opção de enum com rótulo em português para os combos da interface.
/// </summary>
public sealed class EnumOption<TEnum>
    where TEnum : struct, Enum
{
    /// <summary>Valor persistido.</summary>
    public required TEnum Value { get; init; }

    /// <summary>Texto mostrado ao operador.</summary>
    public required string Label { get; init; }

    /// <inheritdoc />
    public override string ToString() => Label;
}
