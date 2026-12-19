using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Goatload.App;

public sealed class VisibilityConverter : IValueConverter
{
    /// <summary>"bool": true = visible; "null": null = visible; "notnull": non-null = visible.</summary>
    public string Mode { get; set; } = "bool";

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var show = Mode switch
        {
            "null" => value == null,
            "notnull" => value != null,
            _ => value is true,
        };
        return show ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
