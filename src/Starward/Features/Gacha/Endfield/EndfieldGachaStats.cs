using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Starward.Core.Gacha.Endfield;
using System;
using System.Collections.Generic;

namespace Starward.Features.Gacha.Endfield;

[INotifyPropertyChanged]
public partial class EndfieldGachaItemEx : EndfieldGachaItem
{
    public int Index { get; set; }

    public int Pity { get; set; }

    public int SoftPity { get; set; } = 65;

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

    public string FallbackInitial => string.IsNullOrWhiteSpace(ItemName) ? "?" : ItemName.Substring(0, 1);

    public string PityDisplayText => IsFree ? "免费" : Pity.ToString();

    public string TooltipText
    {
        get
        {
            if (IsPityPlaceholder)
            {
                return $"{PoolName}\n最后更新：{Time:yyyy-MM-dd HH:mm:ss}";
            }
            string tag = IsFree ? "（加急/免费，不计保底）" : (IsNew ? "（NEW）" : "");
            return $"{ItemName}{tag}\n卡池：{PoolName}\n时间：{Time:yyyy-MM-dd HH:mm:ss}";
        }
    }
}

public class EndfieldPityMeter
{
    public string Label { get; set; } = string.Empty;

    public string ValueText { get; set; } = string.Empty;

    public double Progress { get; set; }

    public bool IsWarning { get; set; }

    public bool IsCompleted { get; set; }
}

public class EndfieldSubPoolOption
{
    public string PoolId { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public EndfieldGachaCardSnapshot Snapshot { get; set; } = new();
}

public class EndfieldGachaCardSnapshot
{
    public int Count { get; set; }

    public int PaidCount { get; set; }

    public int FreeCount { get; set; }

    public int Pity_6 { get; set; }

    public int Pity_5 { get; set; }

    public DateTime StartTime { get; set; }

    public DateTime EndTime { get; set; }

    public int Count_6 { get; set; }

    public int Count_6_Paid { get; set; }

    public int Count_6_Up { get; set; }

    public int Count_5 { get; set; }

    public int Count_4 { get; set; }

    public double Ratio_6 { get; set; }

    public double Ratio_5 { get; set; }

    public double Ratio_4 { get; set; }

    public double Average_6 { get; set; }

    public double Average_6_Up { get; set; }

    public List<EndfieldGachaItemEx> List_6 { get; set; } = [];

    public List<EndfieldGachaItemEx> List_5 { get; set; } = [];

    public List<EndfieldPityMeter> PityMeters { get; set; } = [];

    public string MilestoneHint { get; set; } = string.Empty;

    public string CountText => FreeCount > 0 ? $"{PaidCount} (+{FreeCount}免费)" : Count.ToString();

    public string Average_6_Desc_Text => Count_6_Up == 0 ? "" : " / UP";

    public string Average_6_Text => Count_6_Paid > 0 ? Average_6.ToString("F2") : "-";

    public string Average_6_Up_Text => Count_6_Up == 0 ? "" : $" / {Average_6_Up:F2} ({Count_6_Up})";

    public Visibility MilestoneHintVisibility => string.IsNullOrWhiteSpace(MilestoneHint) ? Visibility.Collapsed : Visibility.Visible;
}

public partial class EndfieldGachaCardStats : ObservableObject
{
    public string PoolType { get; set; } = string.Empty;

    public string PoolTypeText { get; set; } = string.Empty;

    public List<EndfieldSubPoolOption> SubPools { get; set; } = [];

    public bool HasSubPools => SubPools.Count > 1;

    public Visibility SubPoolSelectorVisibility => HasSubPools ? Visibility.Visible : Visibility.Collapsed;

    [ObservableProperty]
    public partial EndfieldSubPoolOption? SelectedSubPool { get; set; }

    partial void OnSelectedSubPoolChanged(EndfieldSubPoolOption? value)
    {
        if (value is not null)
        {
            Current = value.Snapshot;
        }
    }

    [ObservableProperty]
    public partial EndfieldGachaCardSnapshot Current { get; set; } = new();
}

public class EndfieldBannerOption
{
    public string PoolType { get; set; }

    public string Name { get; set; }

    public EndfieldBannerOption(string poolType)
    {
        PoolType = poolType;
        Name = EndfieldGachaPoolType.GetDisplayName(poolType);
    }

    public override string ToString() => Name;
}
