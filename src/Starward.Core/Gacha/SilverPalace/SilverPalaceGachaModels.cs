using System.Text.Json;
using System.Text.Json.Serialization;

namespace Starward.Core.Gacha.SilverPalace;

public class SilverPalaceApiException : Exception
{
    public int Code { get; }

    public SilverPalaceApiException(int code, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
    }
}

/// <summary>
/// 本地只读解密出的 HeSDK 登录会话（令牌仅驻留内存，绝不序列化或打印）。
/// </summary>
public sealed class SilverPalaceLocalSession
{
    public string ServerId { get; init; } = string.Empty;

    public string RoleId { get; init; } = string.Empty;

    public string UserId { get; init; } = string.Empty;

    public string ChannelName { get; init; } = "mobile";

    public string ChannelToken { get; init; } = string.Empty;

    public string HeiToken { get; init; } = string.Empty;

    public string DeviceUdid { get; init; } = string.Empty;

    public string GameVersion { get; init; } = "1.0.0.0";

    public string HotfixVersion { get; init; } = string.Empty;

    public string Nickname { get; init; } = string.Empty;

    public override string ToString() => $"SilverPalaceLocalSession(RoleId={RoleId}, ServerId={ServerId})";
}

public sealed class SilverPalaceGachaListResponse
{
    [JsonPropertyName("code")]
    public int Code { get; set; }

    [JsonPropertyName("desc")]
    public string? Desc { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("data")]
    public SilverPalaceGachaListData? Data { get; set; }
}

public sealed class SilverPalaceGachaListData
{
    [JsonPropertyName("log_data")]
    public List<SilverPalaceGachaRecordDto>? LogData { get; set; }

    [JsonPropertyName("total_page")]
    public int TotalPage { get; set; }

    [JsonPropertyName("next_cursor")]
    public JsonElement? NextCursor { get; set; }
}

public sealed class SilverPalaceGachaRecordDto
{
    [JsonPropertyName("date")]
    public string Date { get; set; } = string.Empty;

    [JsonPropertyName("item_type_name")]
    public string ItemTypeName { get; set; } = string.Empty;

    [JsonPropertyName("item_name")]
    public string ItemName { get; set; } = string.Empty;

    [JsonPropertyName("level")]
    public int Level { get; set; }

    [JsonPropertyName("pool_type_name")]
    public string PoolTypeName { get; set; } = string.Empty;
}

/// <summary>
/// 持久化至 SQLite 表 SilverPalaceGachaItem 的破幕记录。
/// </summary>
public class SilverPalaceGachaItem
{
    public string Uid { get; set; } = string.Empty;

    public string PoolId { get; set; } = string.Empty;

    /// <summary>
    /// 按卡池正序自增的本地主键序号（从 1 开始）。
    /// </summary>
    public long Id { get; set; }

    public string ServerId { get; set; } = string.Empty;

    public string PoolName { get; set; } = string.Empty;

    public string ItemName { get; set; } = string.Empty;

    public string ItemType { get; set; } = string.Empty;

    /// <summary>
    /// 官方稀有度与 UP 代码：0=3★, 1=4★, 2=4★ UP, 3=5★, 4=5★ UP
    /// </summary>
    public int Level { get; set; }

    public int Rarity { get; set; }

    public bool IsUp { get; set; }

    public DateTime Time { get; set; }

    /// <summary>
    /// 同卡池同秒批次内的顺位索引，辅助无唯一 ID 记录去重与稳定排序。
    /// </summary>
    public int PullOrder { get; set; }
}

/// <summary>
/// 持久化至 SQLite 表 SilverPalaceGachaInfo 的角色/动机图标缓存。
/// </summary>
public class SilverPalaceGachaInfo
{
    public string ItemName { get; set; } = string.Empty;

    public string ItemType { get; set; } = string.Empty;

    public int Rarity { get; set; }

    public string IconUrl { get; set; } = string.Empty;
}

/// <summary>
/// 持久化至 SQLite 表 SilverPalaceGachaAccount 的账号记录。
/// </summary>
public class SilverPalaceGachaAccount
{
    public string Uid { get; set; } = string.Empty;

    public string ServerId { get; set; } = string.Empty;

    public string Nickname { get; set; } = string.Empty;

    public DateTime LastSyncTime { get; set; }

    public override string ToString() => string.IsNullOrWhiteSpace(Nickname) ? Uid : $"{Uid} ({Nickname})";
}

internal sealed class SilverPalaceAuthorizeRequest
{
    [JsonPropertyName("channelToken")]
    public string ChannelToken { get; set; } = string.Empty;

    [JsonPropertyName("heiToken")]
    public string HeiToken { get; set; } = string.Empty;

    [JsonPropertyName("udid")]
    public string Udid { get; set; } = string.Empty;

    [JsonPropertyName("channelName")]
    public string ChannelName { get; set; } = string.Empty;
}

[JsonSerializable(typeof(SilverPalaceAuthorizeRequest))]
[JsonSerializable(typeof(SilverPalaceGachaListResponse))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal partial class SilverPalaceJsonContext : JsonSerializerContext
{
}
