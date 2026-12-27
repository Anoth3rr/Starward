using Microsoft.UI;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using System;
using Windows.Foundation;
using Windows.UI;

namespace Starward.Features.Gacha.Endfield;

internal partial class EndfieldPityProgressBackgroundBrushConverter : IValueConverter
{
    private static readonly Color Red = Color.FromArgb(0xFF, 0xC8, 0x3C, 0x23);
    private static readonly Color Green = Color.FromArgb(0xFF, 0x00, 0xE0, 0x79);
    private static readonly Color Cyan = Color.FromArgb(0xFF, 0x3B, 0xA2, 0xED);

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is EndfieldGachaItemEx item)
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0), Opacity = 0.4 };
            if (item.IsFree)
            {
                brush.GradientStops.Add(new GradientStop { Color = Cyan, Offset = 0 });
                brush.GradientStops.Add(new GradientStop { Color = Cyan, Offset = 0.25 });
                brush.GradientStops.Add(new GradientStop { Color = Colors.Transparent, Offset = 0.25 });
                return brush;
            }

            double guarantee = item.HardPity > 0 ? item.HardPity : 80;
            int point = item.SoftPity > 0 ? item.SoftPity : 65;
            double offset = Math.Clamp(item.Pity / guarantee, 0, 1);
            Color color = item.Pity < point ? Green : Red;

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

internal partial class EndfieldRarityToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush Rarity6Brush = new(Color.FromArgb(0xFF, 0xE8, 0x7A, 0x1E));
    private static readonly SolidColorBrush Rarity5Brush = new(Color.FromArgb(0xFF, 0xD4, 0xA0, 0x24));
    private static readonly SolidColorBrush Rarity4Brush = new(Color.FromArgb(0xFF, 0x8F, 0x5B, 0xD6));
    private static readonly SolidColorBrush DefaultBrush = new(Color.FromArgb(0xFF, 0x4A, 0x7A, 0xB5));

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is int rarity)
        {
            return rarity switch
            {
                6 => Rarity6Brush,
                5 => Rarity5Brush,
                4 => Rarity4Brush,
                _ => DefaultBrush,
            };
        }
        return DefaultBrush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotImplementedException();
    }
}

internal partial class EndfieldPityMeterBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush CompletedBrush = new(Color.FromArgb(0xFF, 0x3B, 0xA2, 0x72));
    private static readonly SolidColorBrush WarningBrush = new(Color.FromArgb(0xFF, 0xE8, 0x5A, 0x2C));
    private static readonly SolidColorBrush NormalBrush = new(Color.FromArgb(0xFF, 0xE8, 0x9B, 0x1E));

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is EndfieldPityMeter meter)
        {
            if (meter.IsCompleted) return CompletedBrush;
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
