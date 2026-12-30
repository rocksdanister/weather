using Avalonia.Data.Converters;
using FluentAvalonia.UI.Controls;
using System;
using System.Globalization;

namespace Drizzle.UI.Avalonia.Converters;

/// <summary>
/// Volume (0 - 100) to speaker icon, returns <see cref="FASymbol"/> or <see cref="FASymbolIconSource"/> depending on target.
/// </summary>
public class AudioVolumeToSymbolConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var volume = value switch
        {
            int i => i,
            double d => d,
            float f => f,
            _ => 0d
        };
        var symbol = volume switch
        {
            <= 0 => FASymbol.SpeakerMute,
            <= 33 => FASymbol.Speaker0,
            <= 66 => FASymbol.Speaker1,
            _ => FASymbol.Speaker2
        };
        return targetType == typeof(FASymbol) ? symbol : new FASymbolIconSource { Symbol = symbol };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}
