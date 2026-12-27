namespace Starward.Core.Gacha.Endfield;

public static class EndfieldGachaPoolType
{
    public const string Special = "E_CharacterGachaPoolType_Special";
    public const string Rerun = "E_CharacterGachaPoolType_Rerun";
    public const string Joint = "E_CharacterGachaPoolType_Joint";
    public const string Standard = "E_CharacterGachaPoolType_Standard";
    public const string Beginner = "E_CharacterGachaPoolType_Beginner";
    public const string Weapon = "Endfield_Weapon";

    public const string CategoryChar = "char";
    public const string CategoryWeapon = "weapon";

    public const string WeaponTypeSpecial = "special";
    public const string WeaponTypeConstant = "constant";
    public const string WeaponTypeRerun = "rerun";

    public static readonly IReadOnlyList<string> DefaultQueryCharPoolTypes =
    [
        Special,
        Rerun,
        Joint,
        Standard,
    ];

    public static readonly IReadOnlyList<string> DisplayPoolOrder =
    [
        Special,
        Weapon,
        Standard,
        Rerun,
        Joint,
    ];

    public static bool IsBeginnerPool(string? poolType, string? poolId = null)
    {
        if (string.Equals(poolType, Beginner, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (!string.IsNullOrWhiteSpace(poolId) && poolId.Contains("beginner", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return false;
    }

    public static bool IsGiftKind(string? kind)
    {
        return !string.IsNullOrWhiteSpace(kind)
            && kind.StartsWith("gift", StringComparison.OrdinalIgnoreCase);
    }

    public static string ResolveWeaponPoolType(string? poolId, string? apiPoolType = null)
    {
        if (string.Equals(apiPoolType, WeaponTypeRerun, StringComparison.OrdinalIgnoreCase))
        {
            return WeaponTypeRerun;
        }
        if (string.Equals(apiPoolType, WeaponTypeConstant, StringComparison.OrdinalIgnoreCase))
        {
            return WeaponTypeConstant;
        }
        string id = poolId?.Trim().ToLowerInvariant() ?? string.Empty;
        if (id.Contains("constant"))
        {
            return WeaponTypeConstant;
        }
        if (id.StartsWith("rerun") || id.Contains("rerun_"))
        {
            return WeaponTypeRerun;
        }
        return WeaponTypeSpecial;
    }

    public static string GetDisplayName(string poolType) => poolType switch
    {
        Special => "特许寻访",
        Weapon => "武库申领",
        Standard => "基础寻访",
        Rerun => "重构寻访",
        Joint => "辉光庆典",
        Beginner => "启程寻访",
        _ => poolType,
    };

    public static bool SupportsUpPoolInfo(string poolType) => poolType is Special or Rerun or Joint;
}
