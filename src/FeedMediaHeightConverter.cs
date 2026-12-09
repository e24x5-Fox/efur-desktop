using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Efur.Desktop;

internal sealed class FeedMediaHeightConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => PreviewLimit(value);
    internal static double PreviewLimit(object value)
        => value is double height && double.IsFinite(height) && height > 0 ? Math.Clamp(height - 260, 160, 600) : 420d;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => DependencyProperty.UnsetValue;
}


internal sealed class FeedPreviewHeightConverter(double heightPerWidth) : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        double limit = FeedMediaHeightConverter.PreviewLimit(values[1]);
        return values[0] is double width && double.IsFinite(width) && width > 0
            ? Math.Min(width * heightPerWidth, limit)
            : Math.Min(150, limit);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
