using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace POSAI.App.Converters;

public class CurrencyConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null) return "Rs. 0.00";
        decimal.TryParse(value.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var d);
        return "Rs. " + d.ToString("N2", CultureInfo.InvariantCulture);
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public class CurrencySymbolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null) return "Rs. 0.00";
        decimal.TryParse(value.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var d);
        return "Rs. " + d.ToString("N2", CultureInfo.InvariantCulture);
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var v = value is bool b && b;
        if (parameter is string s && s.Equals("invert", StringComparison.OrdinalIgnoreCase)) v = !v;
        return v ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Visibility vis && vis == Visibility.Visible;
}

public class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null || value == DependencyProperty.UnsetValue) return Visibility.Collapsed;
        if (value is string s && string.IsNullOrWhiteSpace(s)) return Visibility.Collapsed;
        return Visibility.Visible;
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public class DateConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null) return string.Empty;
        if (value is DateTime dt) return dt.ToString(parameter as string ?? "yyyy-MM-dd", CultureInfo.InvariantCulture);
        return value.ToString() ?? string.Empty;
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => DateTime.TryParse(value?.ToString(), out var d) ? d : (object)DateTime.MinValue;
}

public class StockLevelToColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is int total)
        {
            if (total <= 0) return Application.Current.Resources["Brush.Danger"];
            if (total <= 5) return Application.Current.Resources["Brush.Warning"];
        }
        return Application.Current.Resources["Brush.TextMuted"];
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public class ExpiryWarningConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is DateTime expiry)
        {
            var days = (expiry.Date - DateTime.Today).TotalDays;
            if (days < 0)   return Application.Current.Resources["Brush.Danger"];
            if (days <= 30) return Application.Current.Resources["Brush.Warning"];
        }
        return Application.Current.Resources["Brush.TextMuted"];
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public class ExpiredToColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is int expired && expired > 0)
        {
            return Application.Current.Resources["Brush.Danger"];
        }
        return Application.Current.Resources["Brush.TextMuted"];
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
