namespace Starward.Core.Gacha.SilverPalace;

/// <summary>
/// 白银之城（Silver Palace）国服破幕卡池类型与保底规则定义。
/// </summary>
public static class SilverPalaceGachaPoolType
{
    /// <summary>
    /// 限时剧目（限定角色 UP，100 抽硬保底当期限定 5★，歪常驻不重置，66 抽起概率递增）
    /// </summary>
    public const string LimitedCharacter = "2001";

    /// <summary>
    /// 限时独白（限定动机 UP，80 抽硬保底当期限定 5★，歪常驻不重置，66 抽起概率递增）
    /// </summary>
    public const string LimitedMotive = "3001";

    /// <summary>
    /// 固定剧目（常驻角色，80 抽硬保底任意常驻 5★，66 抽起概率递增）
    /// </summary>
    public const string StandardCharacter = "1001";

    /// <summary>
    /// 固定独白（常驻动机，80 抽硬保底任意常驻 5★）
    /// </summary>
    public const string StandardMotive = "1002";

    /// <summary>
    /// 首演剧目（一次性新手角色池，50 抽必出常驻 5★ — 本实现按约定跳过不展示）
    /// </summary>
    public const string DebutCharacter = "4001";

    /// <summary>
    /// 单抽消耗反应结晶数量（1.0 版本）
    /// </summary>
    public const int CrystalsPerPull = 160;

    /// <summary>
    /// 纳入同步与展示的卡池顺序（已跳过一次性新手池 4001）
    /// </summary>
    public static readonly IReadOnlyList<string> SupportedPoolIds =
    [
        LimitedCharacter,
        LimitedMotive,
        StandardCharacter,
        StandardMotive,
    ];

    public static bool IsSkippedNovicePool(string? poolId)
    {
        return string.Equals(poolId?.Trim(), DebutCharacter, StringComparison.Ordinal);
    }

    public static bool IsLimitedPool(string? poolId)
    {
        return poolId?.Trim() is LimitedCharacter or LimitedMotive;
    }

    public static bool IsMotivePool(string? poolId)
    {
        return poolId?.Trim() is LimitedMotive or StandardMotive;
    }

    public static int GetHardPity(string? poolId) => poolId?.Trim() switch
    {
        LimitedCharacter => 100,
        LimitedMotive => 80,
        StandardCharacter => 80,
        StandardMotive => 80,
        DebutCharacter => 50,
        _ => 80,
    };

    public static int GetSoftPity(string? poolId) => poolId?.Trim() switch
    {
        LimitedCharacter => 66,
        LimitedMotive => 66,
        StandardCharacter => 66,
        StandardMotive => 66,
        DebutCharacter => 40,
        _ => 66,
    };

    public static string GetDisplayName(string? poolId) => poolId?.Trim() switch
    {
        LimitedCharacter => "限时剧目",
        LimitedMotive => "限时独白",
        StandardCharacter => "固定剧目",
        StandardMotive => "固定独白",
        DebutCharacter => "首演剧目",
        _ => string.IsNullOrWhiteSpace(poolId) ? "未知卡池" : $"卡池 {poolId}",
    };

    /// <summary>
    /// 官方 level 代码映射为星级：0->3★, 1/2->4★, 3/4->5★
    /// </summary>
    public static int LevelToRarity(int level) => level switch
    {
        1 or 2 => 4,
        3 or 4 => 5,
        _ => 3,
    };

    /// <summary>
    /// 官方 level 代码是否为当期 UP（2=4★ UP, 4=5★ 限定 UP）
    /// </summary>
    public static bool LevelIsUp(int level) => level is 2 or 4;
}
