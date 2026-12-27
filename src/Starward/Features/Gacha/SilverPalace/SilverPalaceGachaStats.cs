using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Starward.Core.Gacha.SilverPalace;
using System;
using System.Collections.Generic;

namespace Starward.Features.Gacha.SilverPalace;

[INotifyPropertyChanged]
public partial class SilverPalaceGachaItemEx : SilverPalaceGachaItem
{
    public int Index { get; set; }

    /// <summary>
    /// 距离上次任意 5★（或 4★ 列表中的上次 4★）的抽数；若为保底占位行，则显示当前卡池主保底抽数。
    /// </summary>
    public int Pity { get; set; }

    /// <summary>
    /// 限时池中距离上次限定 UP 5★ 的累计抽数（歪常驻不重置）。
    /// </summary>
    public int UpPity { get; set; }

    /// <summary>
    /// 占位行专用：距上次任意 5★ 抽数。
    /// </summary>
    public int AnyPity { get; set; }

    public int SoftPity { get; set; } = 66;

    public int HardPity { get; set; } = 80;

    public string Icon { get; set; } = string.Empty;

    public bool IsPointerIn { get; set => SetProperty(ref field, value); }

    public int ItemCount { get; set; }

    public bool HasUpItem { get; set; }

    public bool IsPityPlaceholder { get; set; }

    public string BadgeText => HasUpItem && !IsPityPlaceholder ? (IsUp ? "UP" : "歪") : string.Empty;

    public Visibility BadgeVisibility => string.IsNullOrEmpty(BadgeText) ? Visibility.Collapsed : Visibility.Visible;

    public double BadgeOpacity => IsUp ? 1.0 : 0.65;

    public bool HasIcon => !string.IsNullOrWhiteSpace(Icon);

    public Visibility FallbackIconVisibility => HasIcon ? Visibility.Collapsed : Visibility.Visible;

    public string FallbackInitial => string.IsNullOrWhiteSpace(ItemName) ? "?" : ItemName.Substring(0, 1);

    public string TooltipText
    {
        get
        {
            if (IsPityPlaceholder)
            {
                return HasUpItem
                    ? $"当前限定保底：{Pity} / {HardPity} 抽（歪常驻不重置）\n距上次任意 5★：{AnyPity} 抽\n最后更新：{Time:yyyy-MM-dd HH:mm:ss}"
                    : $"当前保底：{Pity} / {HardPity} 抽\n最后更新：{Time:yyyy-MM-dd HH:mm:ss}";
            }
            string upText = HasUpItem ? (IsUp ? "（限定 UP）" : "（常驻歪）") : "";
            string upLine = HasUpItem && Rarity == 5 ? $"\n本轮限定保底进度：{UpPity} / {HardPity} 抽" : "";
            return $"{ItemName}{upText}\n类型：{ItemType}（{Rarity}★）{upLine}\n时间：{Time:yyyy-MM-dd HH:mm:ss}";
        }
    }
}

public class SilverPalacePityMeter
{
    public string Label { get; set; } = string.Empty;

    public string ValueText { get; set; } = string.Empty;

    public double Progress { get; set; }

    public bool IsWarning { get; set; }

    public bool IsHighlight { get; set; }
}

public class SilverPalaceGachaCardStats : ObservableObject
{
    public string PoolId { get; set; } = string.Empty;

    public string PoolName { get; set; } = string.Empty;

    public int Count { get; set; }

    public int Pity_5_Up { get; set; }

    public int Pity_5_Any { get; set; }

    public int Pity_4 { get; set; }

    public DateTime StartTime { get; set; }

    public DateTime EndTime { get; set; }

    public int Count_5 { get; set; }

    public int Count_5_Up { get; set; }

    public int Count_4 { get; set; }

    public int Count_3 { get; set; }

    public double Ratio_5 { get; set; }

    public double Ratio_4 { get; set; }

    public double Ratio_3 { get; set; }

    public double Average_5 { get; set; }

    public double Average_5_Up { get; set; }

    public List<SilverPalaceGachaItemEx> List_5 { get; set; } = [];

    public List<SilverPalaceGachaItemEx> List_4 { get; set; } = [];

    public List<SilverPalacePityMeter> PityMeters { get; set; } = [];

    public string GuaranteeBadgeText { get; set; } = string.Empty;

    public Visibility GuaranteeBadgeVisibility => string.IsNullOrWhiteSpace(GuaranteeBadgeText) ? Visibility.Collapsed : Visibility.Visible;

    public string Average_5_Desc_Text => Count_5_Up == 0 ? "" : " / UP";

    public string Average_5_Text => Count_5 > 0 ? Average_5.ToString("F2") : "-";

    public string Average_5_Up_Text => Count_5_Up == 0 ? "" : $" / {Average_5_Up:F2} ({Count_5_Up})";
}

public class SilverPalaceBannerOption
{
    public string PoolId { get; }

    public string Name { get; }

    public SilverPalaceBannerOption(string poolId)
    {
        PoolId = poolId;
        Name = SilverPalaceGachaPoolType.GetDisplayName(poolId);
    }

    public override string ToString() => Name;
}
