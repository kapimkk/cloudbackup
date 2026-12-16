using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace CloudBackup.UI.Services;

/// <summary>Troca a chave de um ícone (IconHome, IconCloud...) pela geometria definida em App.axaml.</summary>
public sealed class IconConverter : IValueConverter
{
    /// <summary>Instância usada nos bindings.</summary>
    public static readonly IconConverter Instance = new();

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string key || Avalonia.Application.Current is not { } app)
            return null;

        return app.TryGetResource(key, app.ActualThemeVariant, out var resource) && resource is Geometry geometry ? geometry : null;
    }

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
