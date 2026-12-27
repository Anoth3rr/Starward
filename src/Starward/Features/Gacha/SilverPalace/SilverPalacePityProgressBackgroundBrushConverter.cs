using Microsoft.UI;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using System;
using Windows.Foundation;
using Windows.UI;

namespace Starward.Features.Gacha.SilverPalace;

internal partial class SilverPalacePityProgressBackgroundBrushConverter : IValueConverter
{
    private static readonly Color Red = Color.FromArgb(0xFF, 0xC8, 0x3C, 0x23);
    private static readonly Color Green = Color.FromArgb(0xFF, 0x00, 0xE0, 0x79);

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is SilverPalaceGachaItemEx item)
        {
            double guarantee = item.HardPity > 0 ? item.HardPity : 80;
            int point = item.SoftPity > 0 ? item.SoftPity : 66;
            double offset = Math.Clamp(item.Pity / guarantee, 0, 1);
            Color color = item.Pity < point ? Green : Red;

            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0), Opacity = 0.4 };
            brush.GradientStops.Add(new GradientStop { Color = color, Offset = 0 });
            brush.GradientStops.Add(new GradientStop { Color = color, Offset = offset });
            brush.GradientStops.Add(new GradientStop { Color = Colors.Transparent, Offset = offset });
            return brush;
        }
        return null!;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotImplementedException();
    }
}

internal partial class SilverPalaceRarityToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush Rarity5Brush = new(Color.FromArgb(0xFF, 0xE8, 0x9B, 0x1E));
    private static readonly SolidColorBrush Rarity4Brush = new(Color.FromArgb(0xFF, 0xA8, 0x5A, 0xD6));
    private static readonly SolidColorBrush Rarity3Brush = new(Color.FromArgb(0xFF, 0x4A, 0x90, 0xD9));

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is int rarity)
        {
            return rarity switch
            {
                5 => Rarity5Brush,
                4 => Rarity4Brush,
                _ => Rarity3Brush,
            };
        }
        return Rarity3Brush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotImplementedException();
    }
}

internal partial class SilverPalacePityMeterBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush HighlightBrush = new(Color.FromArgb(0xFF, 0x3B, 0xA2, 0x72));
    private static readonly SolidColorBrush WarningBrush = new(Color.FromArgb(0xFF, 0xE8, 0x5A, 0x2C));
    private static readonly SolidColorBrush NormalBrush = new(Color.FromArgb(0xFF, 0xE8, 0x9B, 0x1E));

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is SilverPalacePityMeter meter)
        {
            if (meter.IsHighlight) return HighlightBrush;
            if (meter.IsWarning) return WarningBrush;
            return NormalBrush;
        }
        return NormalBrush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotImplementedException();
    }
}
