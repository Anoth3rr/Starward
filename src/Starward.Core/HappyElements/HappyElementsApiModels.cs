using System.Text.Json.Serialization;

namespace Starward.Core.HappyElements;

public class SilverPalaceManifest
{
    [JsonPropertyName("version")]
    public string? Version { get; set; }

    [JsonPropertyName("modules")]
    public SilverPalaceModules? Modules { get; set; }
}

public class SilverPalaceModules
{
    [JsonPropertyName("mainThumbnail")]
    public List<SilverPalaceThumbnailSlot>? MainThumbnail { get; set; }

    [JsonPropertyName("carousel")]
    public List<SilverPalaceCarouselSlot>? Carousel { get; set; }

    [JsonPropertyName("active")]
    public List<SilverPalacePostSlot>? Active { get; set; }

    [JsonPropertyName("announcements")]
    public List<SilverPalacePostSlot>? Announcements { get; set; }

    [JsonPropertyName("info")]
    public List<SilverPalacePostSlot>? Info { get; set; }

    [JsonPropertyName("socialMedia")]
    public Dictionary<string, List<SilverPalaceSocialMediaItem>>? SocialMedia { get; set; }
}

public class SilverPalaceThumbnailSlot
{
    [JsonPropertyName("slotId")]
    public int SlotId { get; set; }

    [JsonPropertyName("sort")]
    public int Sort { get; set; }

    [JsonPropertyName("langs")]
    public Dictionary<string, SilverPalaceAssetRef>? Langs { get; set; }
}

public class SilverPalaceCarouselSlot
{
    [JsonPropertyName("slotId")]
    public int SlotId { get; set; }

    [JsonPropertyName("sort")]
    public int Sort { get; set; }

    [JsonPropertyName("langs")]
    public Dictionary<string, SilverPalaceCarouselLang>? Langs { get; set; }
}

public class SilverPalaceCarouselLang
{
    [JsonPropertyName("image")]
    public SilverPalaceAssetRef? Image { get; set; }
}

public class SilverPalaceAssetRef
{
    [JsonPropertyName("cdn")]
    public string? Cdn { get; set; }

    [JsonPropertyName("link")]
    public string? Link { get; set; }

    [JsonPropertyName("local")]
    public string? Local { get; set; }

    [JsonPropertyName("md5")]
    public string? Md5 { get; set; }
}

public class SilverPalacePostSlot
{
    [JsonPropertyName("slotId")]
    public int SlotId { get; set; }

    [JsonPropertyName("sort")]
    public int Sort { get; set; }

    [JsonPropertyName("startTime")]
    public long StartTime { get; set; }

    [JsonPropertyName("langs")]
    public Dictionary<string, SilverPalacePostLang>? Langs { get; set; }
}

public class SilverPalacePostLang
{
    [JsonPropertyName("content")]
    public string? Content { get; set; }

    [JsonPropertyName("date")]
    public string? Date { get; set; }

    [JsonPropertyName("link")]
    public string? Link { get; set; }
}

public class SilverPalaceSocialMediaItem
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("jumpLink")]
    public string? JumpLink { get; set; }

    [JsonPropertyName("shareUrl")]
    public string? ShareUrl { get; set; }

    [JsonPropertyName("icon")]
    public SilverPalaceAssetRef? Icon { get; set; }

    [JsonPropertyName("qrcode")]
    public SilverPalaceAssetRef? QrCode { get; set; }
}
