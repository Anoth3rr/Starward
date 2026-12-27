namespace Starward.Core.Gacha.Wuwa;

public static class WuwaGachaPoolType
{
    public const int FeaturedResonator = 1;
    public const int FeaturedWeapon = 2;
    public const int StandardResonator = 3;
    public const int StandardWeapon = 4;

    // 一次性新手池（按需求全部跳过不查询不展示）
    public const int Novice = 5;
    public const int BeginnerChoice = 6;
    public const int ThanksgivingClaim = 7;
    public const int NewVoyageResonator = 8;
    public const int NewVoyageWeapon = 9;

    public const int CollabResonator = 10;
    public const int CollabWeapon = 11;
    public const int ReverbResonator = 12;
    public const int ReverbWeapon = 13;

    /// <summary>
    /// 支持查询与展示的卡池清单（跳过 5/6/7/8/9 一次性新手池）。
    /// </summary>
    public static readonly IReadOnlyList<int> SupportedPoolTypes =
    [
        FeaturedResonator,
        FeaturedWeapon,
        StandardResonator,
        StandardWeapon,
        CollabResonator,
        CollabWeapon,
        ReverbResonator,
        ReverbWeapon,
    ];

    public static bool IsSkippedNovicePool(int cardPoolType) => cardPoolType is Novice or BeginnerChoice or ThanksgivingClaim or NewVoyageResonator or NewVoyageWeapon;

    /// <summary>
    /// 具有 50/50 小保底 + 大保底机制的限定共鸣者卡池。
    /// </summary>
    public static bool HasFiftyFiftyPity(int cardPoolType) => cardPoolType is FeaturedResonator or CollabResonator or ReverbResonator;

    /// <summary>
    /// 100% 不歪的武器池。
    /// </summary>
    public static bool IsGuaranteedWeaponPool(int cardPoolType) => cardPoolType is FeaturedWeapon or StandardWeapon or CollabWeapon or ReverbWeapon;

    public static int GetHardPity(int cardPoolType) => cardPoolType == Novice ? 50 : 80;

    public static int GetSoftPity(int cardPoolType) => cardPoolType == Novice ? 40 : 66;

    public static string GetDisplayName(int cardPoolType) => cardPoolType switch
    {
        FeaturedResonator => "角色活动唤取",
        FeaturedWeapon => "武器活动唤取",
        StandardResonator => "角色常驻唤取",
        StandardWeapon => "武器常驻唤取",
        CollabResonator => "角色联动唤取",
        CollabWeapon => "武器联动唤取",
        ReverbResonator => "角色忆旅唤取",
        ReverbWeapon => "武器忆旅唤取",
        Novice => "新手唤取",
        BeginnerChoice => "新手自选唤取",
        NewVoyageResonator => "角色新旅唤取",
        NewVoyageWeapon => "武器新旅唤取",
        _ => $"卡池 {cardPoolType}",
    };

    /// <summary>
    /// 5 名常驻 5★ 共鸣者（用于判定限定角色池是否歪）。
    /// </summary>
    private static readonly HashSet<int> StandardFiveStarResonatorIds = [1104, 1203, 1301, 1405, 1503];
    private static readonly HashSet<string> StandardFiveStarResonatorNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "安可", "Encore",
        "卡卡罗", "Calcharo",
        "鉴心", "Jianxin",
        "凌阳", "Lingyang",
        "维里奈", "Verina",
    };

    public static bool IsStandardFiveStarResonator(int resourceId, string? name)
    {
        if (StandardFiveStarResonatorIds.Contains(resourceId))
        {
            return true;
        }
        return !string.IsNullOrWhiteSpace(name) && StandardFiveStarResonatorNames.Contains(name.Trim());
    }
}
