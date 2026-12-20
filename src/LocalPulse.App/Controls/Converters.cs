using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace LocalPulse.App.Controls;

/// <summary>True → Collapsed, False → Visible. Used for empty states.</summary>
public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is Visibility v && v != Visibility.Visible;
}
