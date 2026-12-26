using Starward.Core.HoYoPlay;
using Starward.Core.Passport;
using System.Net;
using System.Net.Http.Json;
using System.Text;

namespace Starward.Core.Hypergryph;

/// <summary>
/// 鹰角网络（Hypergryph）官方启动器 API 客户端，适配 <see cref="IHoYoPlayClient"/> 以复用启动器与缓存管线。
/// </summary>
public class HypergryphClient : IHoYoPlayClient
{
    private readonly HttpClient _httpClient;

    public required LauncherConfig LauncherConfig { get; set; }

    public string Language { get; set => field = LanguageUtil.FilterLanguage(value); } = "zh-cn";

    public PassportUserInfo? PassportUserInfo { get; set; }

    public HypergryphClient(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher
        };
    }

    private string GetApiBaseUrl()
    {
        return LauncherConfig.Region switch
        {
            ServerRegion.Hypergryph => "https://launcher.hypergryph.com",
            _ => throw new NotSupportedException($"Server region '{LauncherConfig.Region}' is not supported by {nameof(HypergryphClient)}."),
        };
    }

    private string BuildWebBatchProxyUrl() => $"{GetApiBaseUrl()}/api/proxy/web/batch_proxy";

    private string BuildBatchProxyUrl() => $"{GetApiBaseUrl()}/api/proxy/batch_proxy";

    private HypergryphCommonReq CreateCommonReq(string appCode) => new()
    {
        AppCode = appCode,
        Language = ResolveHypergryphLanguage(Language),
        Channel = LauncherConfig.Channel.ToString(),
        SubChannel = LauncherConfig.SubChannel.ToString(),
        Platform = "Windows",
        Source = "launcher",
    };

    private static string ResolveHypergryphLanguage(string language)
    {
        return language.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-cn" : "en-us";
    }

    private async Task<HypergryphBatchProxyResponse> PostBatchProxyAsync(string url, HypergryphBatchProxyRequest payload, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            VersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
            Content = JsonContent.Create(payload, HypergryphJsonContext.Default.HypergryphBatchProxyRequest),
        };
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var data = await response.Content.ReadFromJsonAsync(HypergryphJsonContext.Default.HypergryphBatchProxyResponse, cancellationToken).ConfigureAwait(false);
        return data ?? new HypergryphBatchProxyResponse();
    }

    private IEnumerable<HypergryphGameDefinition> ResolveTargetGames(IEnumerable<GameId>? gameIds)
    {
        var catalog = HypergryphGameDefinition.GetGames(LauncherConfig);
        if (gameIds is null)
        {
            return catalog;
        }
        HashSet<string> ids = gameIds.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        return catalog.Where(x => ids.Contains(x.AppCode));
    }

    private async Task<HypergryphMainBgImage?> GetMainBgImageAsync(string appCode, CancellationToken cancellationToken)
    {
        var payload = new HypergryphBatchProxyRequest
        {
            Seq = "1",
            ProxyReqs =
            [
                new HypergryphProxyRequest
                {
                    Kind = "get_main_bg_image",
                    GetMainBgImageReq = CreateCommonReq(appCode),
                }
            ]
        };
        var rsp = await PostBatchProxyAsync(BuildWebBatchProxyUrl(), payload, cancellationToken).ConfigureAwait(false);
        return rsp.ProxyRsps?.FirstOrDefault(x => x.Kind == "get_main_bg_image")?.GetMainBgImageRsp?.MainBgImage;
    }

    public async Task<List<GameInfo>> GetGameInfoAsync(CancellationToken cancellationToken = default)
    {
        var games = HypergryphGameDefinition.GetGames(LauncherConfig);
        var tasks = games.Select(async def =>
        {
            HypergryphMainBgImage? bg = null;
            try
            {
                bg = await GetMainBgImageAsync(def.AppCode, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
            }

            string name = def.GetLocalizedName(Language);
            string intro = def.GetLocalizedIntroduction(Language);
            string bgUrl = bg?.Url ?? string.Empty;
            string bgMd5 = bg?.Md5 ?? string.Empty;

            return new GameInfo
            {
                Id = def.AppCode,
                GameBiz = def.GameBiz,
                DisplayStatus = GameInfoDisplayStatus.LAUNCHER_GAME_DISPLAY_STATUS_AVAILABLE,
                GameServerConfigs = [],
                Display = new GameInfoDisplay
                {
                    Language = Language,
                    Name = name,
                    Title = name,
                    Subtitle = string.Empty,
                    Introduction = intro,
                    Icon = new GameImage { Url = def.IconUrl },
                    Background = new GameImage { Url = bgUrl, MD5 = bgMd5 },
                    Thumbnail = new GameImage { Url = bgUrl, MD5 = bgMd5 },
                    Logo = new GameImage { Url = null! },
                    Shortcut = new GameImage { Url = def.IconUrl },
                    WpfIcon = new GameImage { Url = def.IconUrl },
                    TopLeftLogo = null,
                }
            };
        });

        GameInfo[] results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return [.. results];
    }

    public async Task<List<GameBackgroundInfo>> GetGameBackgroundAsync(CancellationToken cancellationToken = default)
    {
        var games = HypergryphGameDefinition.GetGames(LauncherConfig);
        var tasks = games.Select(async def =>
        {
            HypergryphMainBgImage? bg = null;
            try
            {
                bg = await GetMainBgImageAsync(def.AppCode, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
            }

            List<GameBackground> backgrounds = [];
            if (bg is not null && (!string.IsNullOrWhiteSpace(bg.Url) || !string.IsNullOrWhiteSpace(bg.VideoUrl)))
            {
                bool hasVideo = !string.IsNullOrWhiteSpace(bg.VideoUrl);
                backgrounds.Add(new GameBackground
                {
                    Id = SanitizeBackgroundId(bg.Md5, def.AppCode),
                    Background = new GameImage { Url = bg.Url ?? string.Empty, MD5 = bg.Md5 ?? string.Empty },
                    Icon = new GameImage(),
                    Video = new GameImage { Url = bg.VideoUrl ?? string.Empty },
                    Theme = new GameImage(),
                    Type = hasVideo ? GameBackground.BACKGROUND_TYPE_VIDEO : GameBackground.BACKGROUND_TYPE_UNSPECIFIED,
                });
            }

            return new GameBackgroundInfo
            {
                GameId = def.ToGameId(),
                Backgrounds = backgrounds,
            };
        });

        GameBackgroundInfo[] results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return [.. results];
    }

    public async Task<GameContent> GetGameContentAsync(GameId gameId, CancellationToken cancellationToken = default)
    {
        var common = CreateCommonReq(gameId.Id);
        var payload = new HypergryphBatchProxyRequest
        {
            Seq = "1",
            ProxyReqs =
            [
                new HypergryphProxyRequest { Kind = "get_banner", GetBannerReq = common },
                new HypergryphProxyRequest { Kind = "get_announcement", GetAnnouncementReq = common },
                new HypergryphProxyRequest { Kind = "get_sidebar", GetSidebarReq = common },
            ]
        };

        var rsp = await PostBatchProxyAsync(BuildWebBatchProxyUrl(), payload, cancellationToken).ConfigureAwait(false);

        var bannerRsp = rsp.ProxyRsps?.FirstOrDefault(x => x.Kind == "get_banner")?.GetBannerRsp;
        var announcementRsp = rsp.ProxyRsps?.FirstOrDefault(x => x.Kind == "get_announcement")?.GetAnnouncementRsp;
        var sidebarRsp = rsp.ProxyRsps?.FirstOrDefault(x => x.Kind == "get_sidebar")?.GetSidebarRsp;

        List<GameBanner> banners = [];
        if (bannerRsp?.Banners is not null)
        {
            foreach (var item in bannerRsp.Banners)
            {
                if (string.IsNullOrWhiteSpace(item.Url))
                {
                    continue;
                }
                banners.Add(new GameBanner
                {
                    Id = item.Id ?? item.BaseId ?? string.Empty,
                    Image = new GameImage
                    {
                        Url = item.Url,
                        Link = item.JumpUrl ?? string.Empty,
                        MD5 = item.Md5 ?? string.Empty,
                        LoginStateInLink = item.NeedToken,
                    }
                });
            }
        }

        List<GamePost> posts = [];
        if (announcementRsp?.Tabs is not null)
        {
            foreach (var tab in announcementRsp.Tabs)
            {
                if (tab.Announcements is null)
                {
                    continue;
                }
                string postType = MapAnnouncementTabType(tab.TabName);
                foreach (var item in tab.Announcements)
                {
                    if (string.IsNullOrWhiteSpace(item.Content))
                    {
                        continue;
                    }
                    posts.Add(new GamePost
                    {
                        Id = item.Id ?? item.BaseId ?? string.Empty,
                        Type = postType,
                        Title = item.Content,
                        Link = item.JumpUrl ?? string.Empty,
                        Date = FormatAnnouncementDate(item.StartTs),
                        LoginStateInLink = item.NeedToken,
                    });
                }
            }
        }

        List<GameSocialMedia> socialMedias = [];
        if (sidebarRsp?.Sidebars is not null)
        {
            int index = 0;
            foreach (var item in sidebarRsp.Sidebars)
            {
                index++;
                List<GameSocialMediaLink> links = [];
                if (!string.IsNullOrWhiteSpace(item.JumpUrl))
                {
                    links.Add(new GameSocialMediaLink
                    {
                        Title = item.Media ?? string.Empty,
                        Link = item.JumpUrl,
                    });
                }
                if (item.SidebarLabels is not null)
                {
                    foreach (var label in item.SidebarLabels)
                    {
                        if (!string.IsNullOrWhiteSpace(label.JumpUrl))
                        {
                            links.Add(new GameSocialMediaLink
                            {
                                Title = label.Content ?? item.Media ?? string.Empty,
                                Link = label.JumpUrl,
                            });
                        }
                    }
                }
                socialMedias.Add(new GameSocialMedia
                {
                    Id = index.ToString(),
                    Icon = new GameImage { Url = item.Pic?.Url ?? string.Empty, Link = item.JumpUrl ?? string.Empty },
                    QrImage = new GameImage { Url = item.Pic?.Url ?? string.Empty, MD5 = item.Pic?.Md5 ?? string.Empty },
                    QrDesc = item.Pic?.Description ?? item.Media ?? string.Empty,
                    Links = links,
                });
            }
        }

        return new GameContent
        {
            GameId = gameId,
            Language = Language,
            Banners = banners,
            Posts = posts,
            SocialMediaList = socialMedias,
        };
    }

    public async Task<List<GamePackage>> GetGamePackageAsync(IEnumerable<GameId>? gameIds = null, CancellationToken cancellationToken = default)
    {
        var targets = ResolveTargetGames(gameIds);
        var tasks = targets.Select(async def =>
        {
            var payload = new HypergryphBatchProxyRequest
            {
                Seq = "1",
                ProxyReqs =
                [
                    new HypergryphProxyRequest
                    {
                        Kind = "get_latest_game",
                        GetLatestGameReq = new HypergryphGetLatestGameReq
                        {
                            AppCode = def.AppCode,
                            Channel = LauncherConfig.Channel.ToString(),
                            SubChannel = LauncherConfig.SubChannel.ToString(),
                            Version = string.Empty,
                            LauncherAppCode = LauncherConfig.Id,
                        }
                    }
                ]
            };

            var batchRsp = await PostBatchProxyAsync(BuildBatchProxyUrl(), payload, cancellationToken).ConfigureAwait(false);
            var latest = batchRsp.ProxyRsps?.FirstOrDefault(x => x.Kind == "get_latest_game")?.GetLatestGameRsp;

            GamePackageResource? major = null;
            if (!string.IsNullOrWhiteSpace(latest?.Version))
            {
                major = new GamePackageResource
                {
                    Version = latest.Version,
                    ResListUrl = latest.Pkg?.FilePath ?? string.Empty,
                    AudioPackages = [],
                    GamePackages = latest.Pkg?.Packs?.Select(p => new GamePackageFile
                    {
                        Url = p.Url ?? string.Empty,
                        MD5 = p.Md5 ?? string.Empty,
                        Size = p.PackageSize,
                        DecompressedSize = latest.Pkg.TotalSize,
                    }).ToList() ?? [],
                };
            }

            GamePackageResource? preMajor = null;
            if (!string.IsNullOrWhiteSpace(latest?.PrePatch?.Version))
            {
                preMajor = new GamePackageResource
                {
                    Version = latest.PrePatch.Version,
                    ResListUrl = string.Empty,
                    AudioPackages = [],
                    GamePackages = latest.PrePatch.Patches?.Select(p => new GamePackageFile
                    {
                        Url = p.Url ?? string.Empty,
                        MD5 = p.Md5 ?? string.Empty,
                        Size = p.PackageSize,
                        DecompressedSize = latest.PrePatch.TotalSize,
                    }).ToList() ?? [],
                };
            }

            return new GamePackage
            {
                GameId = def.ToGameId(),
                Main = new GamePackageVersion
                {
                    Major = major,
                    Patches = [],
                },
                PreDownload = new GamePackageVersion
                {
                    Major = preMajor,
                    Patches = [],
                },
            };
        });

        GamePackage[] results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return [.. results];
    }

    public Task<List<GameConfig>> GetGameConfigAsync(IEnumerable<GameId>? gameIds = null, CancellationToken cancellationToken = default)
    {
        var list = ResolveTargetGames(gameIds).Select(def => new GameConfig
        {
            GameId = def.ToGameId(),
            ExeFileName = def.ExeFileName,
            InstallationDir = def.InstallationDir,
            GameScreenshotDir = def.GameScreenshotDir,
            DefaultDownloadMode = DownloadMode.DOWNLOAD_MODE_FILE,
            RelatedProcesses = [],
            RedundantFileCleanupPaths = [],
        }).ToList();
        return Task.FromResult(list);
    }

    public Task<List<GameChannelSDK>> GetGameChannelSDKAsync(IEnumerable<GameId>? gameIds = null, CancellationToken cancellationToken = default)
        => Task.FromResult<List<GameChannelSDK>>([]);

    public Task<List<GameDeprecatedFileConfig>> GetGameDeprecatedFileConfigAsync(IEnumerable<GameId>? gameIds = null, CancellationToken cancellationToken = default)
        => Task.FromResult<List<GameDeprecatedFileConfig>>([]);

    public Task<List<GameScanInfo>> GetGameScanInfosAsync(IEnumerable<GameId>? gameIds = null, CancellationToken cancellationToken = default)
        => Task.FromResult<List<GameScanInfo>>([]);

    public Task<List<GameBranch>> GetGameBranchAsync(IEnumerable<GameId>? gameIds = null, CancellationToken cancellationToken = default)
        => Task.FromResult<List<GameBranch>>([]);

    public Task<GameSophonChunkBuild> GetGameSophonChunkBuildAsync(GameBranchPackage gameBranchPackage, string? version = null, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Hypergryph does not support Sophon chunk builds.");

    public Task<GameSophonPatchBuild> GetGameSophonPatchBuildAsync(GameBranchPackage gameBranchPackage, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Hypergryph does not support Sophon patch builds.");

    public Task<List<WPFPackageInfo>> GetWPFPackagesAsync(IEnumerable<GameId>? gameIds = null, CancellationToken cancellationToken = default)
        => Task.FromResult<List<WPFPackageInfo>>([]);

    public Task<List<GameDXConfig>> GetDXConfigsAsync(IEnumerable<GPUInfo> gpuInfos, IEnumerable<GameId>? gameIds = null, CancellationToken cancellationToken = default)
        => Task.FromResult<List<GameDXConfig>>([]);

    public Task<List<GamePluginRelease>> GetGamePluginsAsync(IEnumerable<GameId>? gameIds = null, CancellationToken cancellationToken = default)
        => Task.FromResult<List<GamePluginRelease>>([]);

    public Task<GameReservationContent> GetGameReservationContentAsync(GameId gameId, CancellationToken cancellation = default)
        => throw new NotSupportedException("Hypergryph does not support HoYoPlay reservation content.");

    private static string SanitizeBackgroundId(string? md5, string fallback)
    {
        string source = string.IsNullOrWhiteSpace(md5) ? fallback : md5;
        var sb = new StringBuilder(source.Length);
        foreach (char c in source)
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                sb.Append(c);
            }
        }
        return sb.Length > 0 ? sb.ToString() : "hypergryph";
    }

    private static string MapAnnouncementTabType(string? tabName)
    {
        if (string.IsNullOrWhiteSpace(tabName))
        {
            return GamePostType.POST_TYPE_INFO;
        }
        if (tabName.Contains("活动", StringComparison.OrdinalIgnoreCase)
            || tabName.Contains("event", StringComparison.OrdinalIgnoreCase)
            || tabName.Contains("activity", StringComparison.OrdinalIgnoreCase))
        {
            return GamePostType.POST_TYPE_ACTIVITY;
        }
        if (tabName.Contains("公告", StringComparison.OrdinalIgnoreCase)
            || tabName.Contains("notice", StringComparison.OrdinalIgnoreCase)
            || tabName.Contains("announce", StringComparison.OrdinalIgnoreCase))
        {
            return GamePostType.POST_TYPE_ANNOUNCE;
        }
        return GamePostType.POST_TYPE_INFO;
    }

    private static string FormatAnnouncementDate(string? startTs)
    {
        if (long.TryParse(startTs, out long ms) && ms > 0)
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("MM/dd");
        }
        return string.Empty;
    }
}
