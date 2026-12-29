using Avalonia.Data.Converters;
using Drizzle.Models.Enums;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Drizzle.UI.Avalonia.Converters;

/// <summary>
/// Single binding: time in system format.<para>
/// MultiBinding: [0] time, [1] <see cref="TimeFormats"/> (same as UWP DateTimeToShortTimeConverter.)</para>
/// </summary>
public class DateTimeToShortTimeConverter : IValueConverter, IMultiValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        try
        {
            return value is DateTime time ? FormatTime(time, TimeFormats.system) : "---";
        }
        catch
        {
            return "Error";
        }
    }

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        try
        {
            var format = values.Count > 1 && values[1] is TimeFormats f ? f : TimeFormats.system;
            return values.Count > 0 && values[0] is DateTime time ? FormatTime(time, format) : "---";
        }
        catch
        {
            return "Error";
        }
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }

    public static string FormatTime(DateTime time, TimeFormats? format) =>
        time.ToString(GetTimeFormatString(format ?? TimeFormats.system));

    public static string GraphFormatTime(DateTime time, TimeFormats? format)
    {
        // AM/PM is removed for space reasons.
        string formatString = format switch
        {
            TimeFormats.twelveHour => "h:mm",
            TimeFormats.twentyFourHour => "HH:mm",
            _ => Is24HourClock() ? "HH:mm" : "h:mm"
        };
        return time.ToString(formatString);
    }

    private static string GetTimeFormatString(TimeFormats timeFormat)
    {
        return timeFormat switch
        {
            TimeFormats.twelveHour => "h:mm tt",
            TimeFormats.twentyFourHour => "HH:mm",
            _ => "t"
        };
    }

    // System setting via the current culture's short time pattern ("H" = 24-hour.)
    private static bool Is24HourClock() =>
        CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H');
}
