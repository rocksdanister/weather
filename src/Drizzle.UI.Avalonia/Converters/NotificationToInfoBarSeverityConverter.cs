using Avalonia.Data.Converters;
using Drizzle.Models.Enums;
using FluentAvalonia.UI.Controls;
using System;
using System.Globalization;

namespace Drizzle.UI.Avalonia.Converters;

public class NotificationToInfoBarSeverityConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null)
            return FAInfoBarSeverity.Informational;

        return (AppNotification)value switch
        {
            AppNotification.information => FAInfoBarSeverity.Informational,
            AppNotification.warning => FAInfoBarSeverity.Warning,
            AppNotification.success => FAInfoBarSeverity.Success,
            AppNotification.error => FAInfoBarSeverity.Error,
            _ => (object)FAInfoBarSeverity.Informational,
        };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}
