using System.Text.Json.Serialization;

namespace Starward.Core.Gacha.Endfield;

public class EndfieldApiException : Exception
{
    public int Code { get; }

    public EndfieldApiException(int code, string? message) : base(string.IsNullOrWhiteSpace(message) ? $"Endfield API error (code={code})" : $"{message} (code={code})")
    {
        Code = code;
    }
}

public class EndfieldApiWrapper<T>
{
    [JsonPropertyName("code")]
    public int Code { get; set; }

    [JsonPropertyName("msg")]
    public string? Msg { get; set; }

    [JsonPropertyName("data")]
    public T? Data { get; set; }
}

public class EndfieldStatusWrapper<T>
{
    [JsonPropertyName("status")]
    public int Status { get; set; }

    [JsonPropertyName("msg")]
    public string? Msg { get; set; }

    [JsonPropertyName("data")]
    public T? Data { get; set; }
}

public class EndfieldGachaPageData<T>
{
    [JsonPropertyName("list")]
    public List<T> List { get; set; } = [];

    [JsonPropertyName("hasMore")]
    public bool HasMore { get; set; }
}

public class EndfieldCharMetaData
{
    [JsonPropertyName("tabs")]
    public List<EndfieldCharMetaTab> Tabs { get; set; } = [];
}

public class EndfieldCharMetaTab
{
    [JsonPropertyName("poolType")]
    public string? PoolType { get; set; }
}

public class EndfieldCharRecordDto
{
    [JsonPropertyName("seqId")]
    public string SeqId { get; set; } = string.Empty;

    [JsonPropertyName("gachaTs")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public long GachaTs { get; set; }

    [JsonPropertyName("rarity")]
    public int Rarity { get; set; }

    [JsonPropertyName("isNew")]
    public bool IsNew { get; set; }

    [JsonPropertyName("isFree")]
    public bool IsFree { get; set; }

    [JsonPropertyName("kind")]
    public string? Kind { get; set; }

    [JsonPropertyName("poolId")]
    public string PoolId { get; set; } = string.Empty;

    [JsonPropertyName("poolName")]
    public string PoolName { get; set; } = string.Empty;

    [JsonPropertyName("poolType")]
    public string? PoolType { get; set; }

    [JsonPropertyName("poolVersion")]
    public int? PoolVersion { get; set; }

    [JsonPropertyName("charId")]
    public string CharId { get; set; } = string.Empty;

    [JsonPropertyName("charName")]
    public string CharName { get; set; } = string.Empty;

    [JsonPropertyName("nameText")]
    public string? NameText { get; set; }
}

public class EndfieldWeaponPoolDto
{
    [JsonPropertyName("poolId")]
    public string PoolId { get; set; } = string.Empty;

    [JsonPropertyName("poolName")]
    public string? PoolName { get; set; }

    [JsonPropertyName("poolType")]
    public string? PoolType { get; set; }

    [JsonPropertyName("online")]
    public bool? Online { get; set; }
}

public class EndfieldWeaponRecordDto
{
    [JsonPropertyName("seqId")]
    public string SeqId { get; set; } = string.Empty;

    [JsonPropertyName("gachaTs")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public long GachaTs { get; set; }

    [JsonPropertyName("rarity")]
    public int Rarity { get; set; }

    [JsonPropertyName("isNew")]
    public bool IsNew { get; set; }

    [JsonPropertyName("isFree")]
    public bool IsFree { get; set; }

    [JsonPropertyName("kind")]
    public string? Kind { get; set; }

    [JsonPropertyName("poolId")]
    public string PoolId { get; set; } = string.Empty;

    [JsonPropertyName("poolName")]
    public string PoolName { get; set; } = string.Empty;

    [JsonPropertyName("poolType")]
    public string? PoolType { get; set; }

    [JsonPropertyName("poolVersion")]
    public int? PoolVersion { get; set; }

    [JsonPropertyName("weaponId")]
    public string WeaponId { get; set; } = string.Empty;

    [JsonPropertyName("weaponName")]
    public string WeaponName { get; set; } = string.Empty;

    [JsonPropertyName("weaponType")]
    public string? WeaponType { get; set; }

    [JsonPropertyName("nameText")]
    public string? NameText { get; set; }
}

public class EndfieldRerunCountDto
{
    [JsonPropertyName("poolId")]
    public string PoolId { get; set; } = string.Empty;

    [JsonPropertyName("poolName")]
    public string PoolName { get; set; } = string.Empty;

    [JsonPropertyName("totalPullCount")]
    public int TotalPullCount { get; set; }

    [JsonPropertyName("online")]
    public bool? Online { get; set; }
}

public class EndfieldPoolContentData
{
    [JsonPropertyName("pool")]
    public EndfieldPoolContentDetail? Pool { get; set; }
}

public class EndfieldPoolContentDetail
{
    [JsonPropertyName("pool_gacha_type")]
    public string? PoolGachaType { get; set; }

    [JsonPropertyName("pool_name")]
    public string? PoolName { get; set; }

    [JsonPropertyName("pool_type")]
    public string? PoolType { get; set; }

    [JsonPropertyName("up6_name")]
    public string? Up6Name { get; set; }

    [JsonPropertyName("version_num")]
    public object? VersionNum { get; set; }

    [JsonPropertyName("rotate_reward_item_list")]
    public List<string>? RotateRewardItemList { get; set; }

    [JsonPropertyName("all")]
    public List<EndfieldPoolContentItem>? All { get; set; }
}

public class EndfieldPoolContentItem
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("rarity")]
    public int Rarity { get; set; }
}

public class EndfieldGachaItem
{
    public string Uid { get; set; } = string.Empty;

    public string RecordCategory { get; set; } = EndfieldGachaPoolType.CategoryChar;

    public string SeqId { get; set; } = string.Empty;

    public string PoolType { get; set; } = string.Empty;

    public string PoolId { get; set; } = string.Empty;

    public string PoolName { get; set; } = string.Empty;

    public string ItemId { get; set; } = string.Empty;

    public string ItemName { get; set; } = string.Empty;

    public string ItemType { get; set; } = string.Empty;

    public int Rarity { get; set; }

    public bool IsNew { get; set; }

    public bool IsFree { get; set; }

    public string Kind { get; set; } = string.Empty;

    public int? PoolVersion { get; set; }

    public long GachaTs { get; set; }

    public DateTime Time { get; set; }

    public string Lang { get; set; } = "zh-cn";
}

public class EndfieldGachaInfo
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string ItemType { get; set; } = string.Empty;

    public int Rarity { get; set; }

    public string Icon { get; set; } = string.Empty;

    public string Source { get; set; } = string.Empty;
}

public class EndfieldPoolInfo
{
    public string PoolId { get; set; } = string.Empty;

    public string PoolGachaType { get; set; } = string.Empty;

    public string PoolName { get; set; } = string.Empty;

    public string PoolType { get; set; } = string.Empty;

    public string Up6Ids { get; set; } = string.Empty;

    public string VersionNum { get; set; } = string.Empty;

    [JsonIgnore]
    public List<string> Up6IdList => string.IsNullOrWhiteSpace(Up6Ids)
        ? []
        : Up6Ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}

public class EndfieldGachaAccount
{
    public string Uid { get; set; } = string.Empty;

    public string HgUid { get; set; } = string.Empty;

    public string Nickname { get; set; } = string.Empty;

    public string ServerId { get; set; } = "1";

    public string ServerName { get; set; } = "官服";

    public string CachedUrl { get; set; } = string.Empty;

    public DateTime UpdateTime { get; set; }

    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Nickname) ? Uid : $"{Nickname} ({Uid})";
}

public class EndfieldBoundRole
{
    public string HgUid { get; set; } = string.Empty;

    public string RoleId { get; set; } = string.Empty;

    public string Nickname { get; set; } = string.Empty;

    public string ServerId { get; set; } = "1";

    public string ServerName { get; set; } = "官服";

    public bool IsDefault { get; set; }
}

public class EndfieldSklandCredential
{
    public string Cred { get; set; } = string.Empty;

    public string Token { get; set; } = string.Empty;

    public string UserId { get; set; } = string.Empty;
}

public class EndfieldAuthSession
{
    public string U8Token { get; set; } = string.Empty;

    public string ServerId { get; set; } = "1";

    public string HgUid { get; set; } = string.Empty;

    public string RoleId { get; set; } = string.Empty;

    public string Nickname { get; set; } = string.Empty;

    public string ServerName { get; set; } = "官服";

    public string SourceUrlOrToken { get; set; } = string.Empty;

    public EndfieldSklandCredential? SklandCredential { get; set; }
}
