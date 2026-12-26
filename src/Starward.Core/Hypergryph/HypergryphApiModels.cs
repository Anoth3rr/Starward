using System.Text.Json.Serialization;

namespace Starward.Core.Hypergryph;

public class HypergryphBatchProxyRequest
{
    [JsonPropertyName("seq")]
    public string Seq { get; set; } = "1";

    [JsonPropertyName("proxy_reqs")]
    public List<HypergryphProxyRequest> ProxyReqs { get; set; } = [];
}

public class HypergryphProxyRequest
{
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;

    [JsonPropertyName("get_main_bg_image_req")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HypergryphCommonReq? GetMainBgImageReq { get; set; }

    [JsonPropertyName("get_banner_req")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HypergryphCommonReq? GetBannerReq { get; set; }

    [JsonPropertyName("get_announcement_req")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HypergryphCommonReq? GetAnnouncementReq { get; set; }

    [JsonPropertyName("get_sidebar_req")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HypergryphCommonReq? GetSidebarReq { get; set; }

    [JsonPropertyName("get_latest_game_req")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HypergryphGetLatestGameReq? GetLatestGameReq { get; set; }
}

public class HypergryphCommonReq
{
    [JsonPropertyName("appcode")]
    public string AppCode { get; set; } = string.Empty;

    [JsonPropertyName("language")]
    public string Language { get; set; } = "zh-cn";

    [JsonPropertyName("channel")]
    public string Channel { get; set; } = "1";

    [JsonPropertyName("sub_channel")]
    public string SubChannel { get; set; } = "1";

    [JsonPropertyName("platform")]
    public string Platform { get; set; } = "Windows";

    [JsonPropertyName("source")]
    public string Source { get; set; } = "launcher";
}

public class HypergryphGetLatestGameReq
{
    [JsonPropertyName("appcode")]
    public string AppCode { get; set; } = string.Empty;

    [JsonPropertyName("channel")]
    public string Channel { get; set; } = "1";

    [JsonPropertyName("sub_channel")]
    public string SubChannel { get; set; } = "1";

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("launcher_appcode")]
    public string LauncherAppCode { get; set; } = string.Empty;
}

public class HypergryphBatchProxyResponse
{
    [JsonPropertyName("proxy_rsps")]
    public List<HypergryphProxyResponse>? ProxyRsps { get; set; }
}

public class HypergryphProxyResponse
{
    [JsonPropertyName("kind")]
    public string? Kind { get; set; }

    [JsonPropertyName("get_main_bg_image_rsp")]
    public HypergryphGetMainBgImageRsp? GetMainBgImageRsp { get; set; }

    [JsonPropertyName("get_banner_rsp")]
    public HypergryphGetBannerRsp? GetBannerRsp { get; set; }

    [JsonPropertyName("get_announcement_rsp")]
    public HypergryphGetAnnouncementRsp? GetAnnouncementRsp { get; set; }

    [JsonPropertyName("get_sidebar_rsp")]
    public HypergryphGetSidebarRsp? GetSidebarRsp { get; set; }

    [JsonPropertyName("get_latest_game_rsp")]
    public HypergryphGetLatestGameRsp? GetLatestGameRsp { get; set; }
}

public class HypergryphGetMainBgImageRsp
{
    [JsonPropertyName("data_version")]
    public string? DataVersion { get; set; }

    [JsonPropertyName("main_bg_image")]
    public HypergryphMainBgImage? MainBgImage { get; set; }
}

public class HypergryphMainBgImage
{
    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("md5")]
    public string? Md5 { get; set; }

    [JsonPropertyName("video_url")]
    public string? VideoUrl { get; set; }
}

public class HypergryphGetBannerRsp
{
    [JsonPropertyName("data_version")]
    public string? DataVersion { get; set; }

    [JsonPropertyName("banners")]
    public List<HypergryphBanner>? Banners { get; set; }
}

public class HypergryphBanner
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("base_id")]
    public string? BaseId { get; set; }

    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("md5")]
    public string? Md5 { get; set; }

    [JsonPropertyName("jump_url")]
    public string? JumpUrl { get; set; }

    [JsonPropertyName("need_token")]
    public bool NeedToken { get; set; }
}

public class HypergryphGetAnnouncementRsp
{
    [JsonPropertyName("data_version")]
    public string? DataVersion { get; set; }

    [JsonPropertyName("tabs")]
    public List<HypergryphAnnouncementTab>? Tabs { get; set; }
}

public class HypergryphAnnouncementTab
{
    [JsonPropertyName("tab_id")]
    public string? TabId { get; set; }

    [JsonPropertyName("tabName")]
    public string? TabName { get; set; }

    [JsonPropertyName("announcements")]
    public List<HypergryphAnnouncement>? Announcements { get; set; }
}

public class HypergryphAnnouncement
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("base_id")]
    public string? BaseId { get; set; }

    [JsonPropertyName("content")]
    public string? Content { get; set; }

    [JsonPropertyName("jump_url")]
    public string? JumpUrl { get; set; }

    [JsonPropertyName("start_ts")]
    public string? StartTs { get; set; }

    [JsonPropertyName("need_token")]
    public bool NeedToken { get; set; }

    [JsonPropertyName("pin")]
    public int Pin { get; set; }
}

public class HypergryphGetSidebarRsp
{
    [JsonPropertyName("data_version")]
    public string? DataVersion { get; set; }

    [JsonPropertyName("sidebars")]
    public List<HypergryphSidebar>? Sidebars { get; set; }
}

public class HypergryphSidebar
{
    [JsonPropertyName("display_type")]
    public string? DisplayType { get; set; }

    [JsonPropertyName("media")]
    public string? Media { get; set; }

    [JsonPropertyName("pic")]
    public HypergryphSidebarPic? Pic { get; set; }

    [JsonPropertyName("sidebar_labels")]
    public List<HypergryphSidebarLabel>? SidebarLabels { get; set; }

    [JsonPropertyName("jump_url")]
    public string? JumpUrl { get; set; }

    [JsonPropertyName("need_token")]
    public bool NeedToken { get; set; }
}

public class HypergryphSidebarPic
{
    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("md5")]
    public string? Md5 { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }
}

public class HypergryphSidebarLabel
{
    [JsonPropertyName("content")]
    public string? Content { get; set; }

    [JsonPropertyName("jump_url")]
    public string? JumpUrl { get; set; }
}

public class HypergryphGetLatestGameRsp
{
    [JsonPropertyName("action")]
    public int Action { get; set; }

    [JsonPropertyName("version")]
    public string? Version { get; set; }

    [JsonPropertyName("client_version")]
    public string? ClientVersion { get; set; }

    [JsonPropertyName("state")]
    public int State { get; set; }

    [JsonPropertyName("pkg")]
    public HypergryphGamePkg? Pkg { get; set; }

    [JsonPropertyName("patch")]
    public HypergryphGamePatch? Patch { get; set; }

    [JsonPropertyName("pre_patch")]
    public HypergryphGamePatch? PrePatch { get; set; }
}

public class HypergryphGamePkg
{
    [JsonPropertyName("packs")]
    public List<HypergryphGamePack>? Packs { get; set; }

    [JsonPropertyName("total_size")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    public long TotalSize { get; set; }

    [JsonPropertyName("file_path")]
    public string? FilePath { get; set; }

    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("md5")]
    public string? Md5 { get; set; }

    [JsonPropertyName("package_size")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    public long PackageSize { get; set; }

    [JsonPropertyName("game_files_md5")]
    public string? GameFilesMd5 { get; set; }

    [JsonPropertyName("package_type")]
    public string? PackageType { get; set; }
}

public class HypergryphGamePack
{
    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("md5")]
    public string? Md5 { get; set; }

    [JsonPropertyName("package_size")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    public long PackageSize { get; set; }
}

public class HypergryphGamePatch
{
    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("md5")]
    public string? Md5 { get; set; }

    [JsonPropertyName("package_size")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    public long PackageSize { get; set; }

    [JsonPropertyName("total_size")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    public long TotalSize { get; set; }

    [JsonPropertyName("patches")]
    public List<HypergryphGamePack>? Patches { get; set; }

    [JsonPropertyName("version")]
    public string? Version { get; set; }
}
