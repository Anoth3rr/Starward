using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Starward.Core.Gacha.Wuwa;
using System;
using System.Collections.Generic;

namespace Starward.Features.Gacha.Wuwa;

[INotifyPropertyChanged]
public partial class WuwaGachaItemEx : WuwaGachaItem
{
    public int Index { get; set; }

    public int Pity { get; set; }

    public int SoftPity { get; set; } = 66;

    public int HardPity { get; set; } = 80;

    public string Icon { get; set; } = string.Empty;

    public bool IsPointerIn { get; set => SetProperty(ref field, value); }

    public int ItemCount { get; set; }

    public bool HasUpItem { get; set; }

    public bool IsUp { get; set; }

    public bool IsPityPlaceholder { get; set; }

    public double UpTextOpacity => IsUp ? 1 : 0;

    public bool HasIcon => !string.IsNullOrWhiteSpace(Icon);

    public Visibility FallbackIconVisibility => HasIcon ? Visibility.Collapsed : Visibility.Visible;

    public string FallbackInitial => string.IsNullOrWhiteSpace(Name) ? "?" : Name.Substring(0, 1);

    public string TooltipText
    {
        get
        {
            if (IsPityPlaceholder)
            {
                return $"最后更新：{Time:yyyy-MM-dd HH:mm:ss}";
            }
            string upText = HasUpItem ? (IsUp ? "（UP）" : "（歪）") : "";
            return $"{Name}{upText}\n类型：{ResourceType}\n时间：{Time:yyyy-MM-dd HH:mm:ss}";
        }
    }
}

public class WuwaPityMeter
{
    public string Label { get; set; } = string.Empty;

    public string ValueText { get; set; } = string.Empty;

    public double Progress { get; set; }

    public bool IsWarning { get; set; }

    public bool IsGuaranteed { get; set; }
}

public class WuwaGachaCardStats
{
    public int CardPoolType { get; set; }

    public string CardPoolTypeText { get; set; } = string.Empty;

    public int Count { get; set; }

    public int Pity_5 { get; set; }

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

    public List<WuwaGachaItemEx> List_5 { get; set; } = [];

    public List<WuwaGachaItemEx> List_4 { get; set; } = [];

    public List<WuwaPityMeter> PityMeters { get; set; } = [];

    public string GuaranteeBadgeText { get; set; } = string.Empty;

    public Visibility GuaranteeBadgeVisibility => string.IsNullOrWhiteSpace(GuaranteeBadgeText) ? Visibility.Collapsed : Visibility.Visible;

    public string Average_5_Desc_Text => Count_5_Up == 0 ? "" : " / UP";

    public string Average_5_Text => Count_5 > 0 ? Average_5.ToString("F2") : "-";

    public string Average_5_Up_Text => Count_5_Up == 0 ? "" : $" / {Average_5_Up:F2} ({Count_5_Up})";
}

public class WuwaBannerOption
{
    public int CardPoolType { get; set; }

    public string Name { get; set; }

    public WuwaBannerOption(int cardPoolType)
    {
        CardPoolType = cardPoolType;
        Name = WuwaGachaPoolType.GetDisplayName(cardPoolType);
    }

    public override string ToString() => Name;
}
