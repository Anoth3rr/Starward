using System.Text.Json.Serialization;

namespace Starward.Core.Gacha.Wuwa;

public class WuwaApiException : Exception
{
    public int Code { get; }

    public WuwaApiException(int code, string? message)
        : base(string.IsNullOrWhiteSpace(message) ? $"鸣潮唤取接口返回异常 (code={code})" : $"{message} (code={code})")
    {
        Code = code;
    }
}

public class WuwaApiWrapper<T>
{
    [JsonPropertyName("code")]
    public int Code { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("data")]
    public T? Data { get; set; }
}

public class WuwaGachaQueryRequest
{
    [JsonPropertyName("playerId")]
    public string PlayerId { get; set; } = string.Empty;

    [JsonPropertyName("cardPoolId")]
    public string CardPoolId { get; set; } = string.Empty;

    [JsonPropertyName("cardPoolType")]
    public int CardPoolType { get; set; }

    [JsonPropertyName("serverId")]
    public string ServerId { get; set; } = string.Empty;

    [JsonPropertyName("languageCode")]
    public string LanguageCode { get; set; } = "zh-Hans";

    [JsonPropertyName("recordId")]
    public string RecordId { get; set; } = string.Empty;
}

public class WuwaGachaRecordDto
{
    [JsonPropertyName("cardPoolType")]
    public string? CardPoolType { get; set; }

    [JsonPropertyName("resourceId")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int ResourceId { get; set; }

    [JsonPropertyName("qualityLevel")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int QualityLevel { get; set; }

    [JsonPropertyName("resourceType")]
    public string ResourceType { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("count")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int Count { get; set; } = 1;

    [JsonPropertyName("time")]
    public string Time { get; set; } = string.Empty;
}

public class WuwaGachaUrlParams
{
    public string PlayerId { get; set; } = string.Empty;

    public string ServerId { get; set; } = string.Empty;

    public string CardPoolId { get; set; } = string.Empty;

    public string RecordId { get; set; } = string.Empty;

    public string LanguageCode { get; set; } = "zh-Hans";

    public string RawUrl { get; set; } = string.Empty;
}

public class WuwaGachaItem
{
    public string Uid { get; set; } = string.Empty;

    public int CardPoolType { get; set; }

    public long Id { get; set; }

    public int ResourceId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string ResourceType { get; set; } = string.Empty;

    public int QualityLevel { get; set; }

    public int Count { get; set; } = 1;

    public DateTime Time { get; set; }

    public string Lang { get; set; } = "zh-Hans";
}

public class WuwaGachaInfo
{
    public string Name { get; set; } = string.Empty;

    public string ItemType { get; set; } = string.Empty;

    public int Rarity { get; set; }

    public string Icon { get; set; } = string.Empty;
}

public class WuwaGachaAccount
{
    public string Uid { get; set; } = string.Empty;

    public string ServerId { get; set; } = string.Empty;

    public string CardPoolId { get; set; } = string.Empty;

    public string CachedUrl { get; set; } = string.Empty;

    public DateTime UpdateTime { get; set; }
}
