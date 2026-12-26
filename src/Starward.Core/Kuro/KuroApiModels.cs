using System.Text.Json.Serialization;

namespace Starward.Core.Kuro;

public class KuroGameIndexResponse
{
    [JsonPropertyName("cdnList")]
    public List<KuroCdnNode>? CdnList { get; set; }

    [JsonPropertyName("resourcePacks")]
    public Dictionary<string, KuroResourcePack>? ResourcePacks { get; set; }

    [JsonPropertyName("config")]
    public KuroGameIndexConfig? Config { get; set; }

    [JsonPropertyName("predownload")]
    public KuroPreDownloadInfo? PreDownload { get; set; }
}

public class KuroCdnNode
{
    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("P")]
    public int Priority { get; set; }
}

public class KuroResourcePack
{
    [JsonPropertyName("version")]
    public string? Version { get; set; }

    [JsonPropertyName("indexFile")]
    public string? IndexFile { get; set; }

    [JsonPropertyName("indexFileMd5")]
    public string? IndexFileMd5 { get; set; }

    [JsonPropertyName("baseUrl")]
    public string? BaseUrl { get; set; }

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("unCompressSize")]
    public long UnCompressSize { get; set; }
}

public class KuroGameIndexConfig
{
    [JsonPropertyName("keyFileCheckList")]
    public List<string>? KeyFileCheckList { get; set; }

    [JsonPropertyName("functionCode")]
    public KuroFunctionCode? FunctionCode { get; set; }
}

public class KuroFunctionCode
{
    [JsonPropertyName("background")]
    public string? Background { get; set; }
}

public class KuroPreDownloadInfo
{
    [JsonPropertyName("version")]
    public string? Version { get; set; }

    [JsonPropertyName("resourcePacks")]
    public Dictionary<string, KuroResourcePack>? ResourcePacks { get; set; }
}

public class KuroBackgroundResponse
{
    [JsonPropertyName("functionSwitch")]
    public int FunctionSwitch { get; set; }

    [JsonPropertyName("backgroundFile")]
    public string? BackgroundFile { get; set; }

    [JsonPropertyName("backgroundFileType")]
    public int BackgroundFileType { get; set; }

    [JsonPropertyName("firstFrameImage")]
    public string? FirstFrameImage { get; set; }

    [JsonPropertyName("slogan")]
    public string? Slogan { get; set; }
}

public class KuroInformationResponse
{
    [JsonPropertyName("guidance")]
    public KuroGuidance? Guidance { get; set; }

    [JsonPropertyName("slideshow")]
    public List<KuroSlideshowItem>? Slideshow { get; set; }
}

public class KuroGuidance
{
    [JsonPropertyName("activity")]
    public KuroGuidanceSection? Activity { get; set; }

    [JsonPropertyName("notice")]
    public KuroGuidanceSection? Notice { get; set; }

    [JsonPropertyName("news")]
    public KuroGuidanceSection? News { get; set; }
}

public class KuroGuidanceSection
{
    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("contents")]
    public List<KuroGuidanceContent>? Contents { get; set; }
}

public class KuroGuidanceContent
{
    [JsonPropertyName("content")]
    public string? Content { get; set; }

    [JsonPropertyName("jumpUrl")]
    public string? JumpUrl { get; set; }

    [JsonPropertyName("time")]
    public string? Time { get; set; }
}

public class KuroSlideshowItem
{
    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("jumpUrl")]
    public string? JumpUrl { get; set; }

    [JsonPropertyName("md5")]
    public string? Md5 { get; set; }

    [JsonPropertyName("carouselNotes")]
    public string? CarouselNotes { get; set; }
}
