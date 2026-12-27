using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;

namespace Starward.Features.Gacha.Endfield;

public sealed partial class EndfieldGachaStatsCard : UserControl
{
    public EndfieldGachaStatsCard()
    {
        this.InitializeComponent();
    }

    public EndfieldGachaCardStats CardStats
    {
        get => (EndfieldGachaCardStats)GetValue(CardStatsProperty);
        set => SetValue(CardStatsProperty, value);
    }

    public static readonly DependencyProperty CardStatsProperty =
        DependencyProperty.Register(nameof(CardStats), typeof(EndfieldGachaCardStats), typeof(EndfieldGachaStatsCard), new PropertyMetadata(null));

    private void Grid_Rarity6Item_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        try
        {
            if (sender is FrameworkElement ele && ele.Tag is EndfieldGachaItemEx item && CardStats?.Current?.List_6 is { Count: > 0 } list)
            {
                foreach (var x in list)
                {
                    x.IsPointerIn = x.ItemName == item.ItemName;
                }
            }
        }
        catch { }
    }

    private void Grid_Rarity6Item_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        try
        {
            if (CardStats?.Current?.List_6 is { Count: > 0 } list)
            {
                foreach (var x in list)
                {
                    x.IsPointerIn = false;
                }
            }
        }
        catch { }
    }

    private void Grid_Rarity5Item_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        try
        {
            if (sender is FrameworkElement ele && ele.Tag is EndfieldGachaItemEx item && CardStats?.Current?.List_5 is { Count: > 0 } list)
            {
                foreach (var x in list)
                {
                    x.IsPointerIn = x.ItemName == item.ItemName;
                }
            }
        }
        catch { }
    }

    private void Grid_Rarity5Item_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        try
        {
            if (CardStats?.Current?.List_5 is { Count: > 0 } list)
            {
                foreach (var x in list)
                {
                    x.IsPointerIn = false;
                }
            }
        }
        catch { }
    }

    private void GachaItemList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is Pivot pivot)
        {
            Segmented_GachaItemList.SelectedIndex = Math.Clamp(pivot.SelectedIndex, 0, Segmented_GachaItemList.Items.Count - 1);
        }
        if (sender is Segmented segmented)
        {
            Pivot_GachaItemList.SelectedIndex = Math.Clamp(segmented.SelectedIndex, 0, Pivot_GachaItemList.Items.Count - 1);
        }
    }
}
