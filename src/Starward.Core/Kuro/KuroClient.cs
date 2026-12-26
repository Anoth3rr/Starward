using Starward.Core.HoYoPlay;
using Starward.Core.Passport;
using System.Net;
using System.Net.Http.Json;
using System.Text;

namespace Starward.Core.Kuro;

/// <summary>
/// 库洛游戏（Kuro Games）官方启动器 v3 CDN 客户端，适配 <see cref="IHoYoPlayClient"/> 以复用启动器与缓存管线。
/// </summary>
public class KuroClient : IHoYoPlayClient
{
    private readonly HttpClient _httpClient;

    public required LauncherConfig LauncherConfig { get; set; }

    public string Language { get; set => field = LanguageUtil.FilterLanguage(value); } = "zh-cn";

    public PassportUserInfo? PassportUserInfo { get; set; }

    public KuroClient(HttpClient? httpClient = null)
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
            ServerRegion.Kuro => "https://prod-cn-alicdn-gamestarter.kurogame.com",
            _ => throw new NotSupportedException($"Server region '{LauncherConfig.Region}' is not supported by {nameof(KuroClient)}."),
        };
    }

    private string BuildGameIndexUrl(string gameCode)
    {
        return $"{GetApiBaseUrl()}/launcher/game/{LauncherConfig.Id}/{gameCode}/official/index.json";
    }

    private string BuildBackgroundUrl(string gameCode, string bgCode)
    {
        return $"{GetApiBaseUrl()}/launcher/game/{LauncherConfig.Id}/{gameCode}/official/background/{bgCode}/zh-Hans.json";
    }

    private async Task<KuroGameIndexResponse?> GetGameIndexAsync(string gameCode, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, BuildGameIndexUrl(gameCode))
        {
            VersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
        };
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(KuroJsonContext.Default.KuroGameIndexResponse, cancellationToken).ConfigureAwait(false);
    }

    private async Task<KuroBackgroundResponse?> GetBackgroundAsync(string gameCode, string? bgCode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(bgCode))
        {
            return null;
        }
        using var request = new HttpRequestMessage(HttpMethod.Get, BuildBackgroundUrl(gameCode, bgCode))
        {
            VersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
        };
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(KuroJsonContext.Default.KuroBackgroundResponse, cancellationToken).ConfigureAwait(false);
    }

    private IEnumerable<KuroGameDefinition> ResolveTargetGames(IEnumerable<GameId>? gameIds)
    {
        var catalog = KuroGameDefinition.GetGames(LauncherConfig);
        if (gameIds is null)
        {
            return catalog;
        }
        HashSet<string> ids = gameIds.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return catalog.Where(x => ids.Contains(x.GameCode));
    }

    public async Task<List<GameInfo>> GetGameInfoAsync(CancellationToken cancellationToken = default)
    {
        var games = KuroGameDefinition.GetGames(LauncherConfig);
        var tasks = games.Select(async def =>
        {
            KuroBackgroundResponse? bg = null;
            try
            {
                var index = await GetGameIndexAsync(def.GameCode, cancellationToken).ConfigureAwait(false);
                bg = await GetBackgroundAsync(def.GameCode, index?.Config?.FunctionCode?.Background, cancellationToken).ConfigureAwait(false);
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
            string bgUrl = ResolveStaticBackgroundUrl(bg);

            return new GameInfo
            {
                Id = def.GameCode,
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
                    Background = new GameImage { Url = bgUrl },
                    Thumbnail = new GameImage { Url = bgUrl },
                    Logo = new GameImage { Url = null! },
                    Shortcut = new GameImage { Url = def.IconUrl },
                    WpfIcon = new GameImage { Url = def.IconUrl },
                    TopLeftLogo = string.IsNullOrWhiteSpace(bg?.Slogan) ? null : new GameImage { Url = bg.Slogan },
                }
            };
        });

        GameInfo[] results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return [.. results];
    }

    public async Task<List<GameBackgroundInfo>> GetGameBackgroundAsync(CancellationToken cancellationToken = default)
    {
        var games = KuroGameDefinition.GetGames(LauncherConfig);
        var tasks = games.Select(async def =>
        {
            string? bgCode = null;
            KuroBackgroundResponse? bg = null;
            try
            {
                var index = await GetGameIndexAsync(def.GameCode, cancellationToken).ConfigureAwait(false);
                bgCode = index?.Config?.FunctionCode?.Background;
                bg = await GetBackgroundAsync(def.GameCode, bgCode, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
            }

            List<GameBackground> backgrounds = [];
            if (bg is not null)
            {
                bool isVideo = bg.BackgroundFileType == 2 && !string.IsNullOrWhiteSpace(bg.BackgroundFile);
                string imageUrl = ResolveStaticBackgroundUrl(bg);
                string videoUrl = isVideo ? bg.BackgroundFile! : string.Empty;
                if (!string.IsNullOrWhiteSpace(imageUrl) || !string.IsNullOrWhiteSpace(videoUrl))
                {
                    backgrounds.Add(new GameBackground
                    {
                        Id = SanitizeBackgroundId(bgCode, def.GameCode),
                        Background = new GameImage { Url = imageUrl },
                        Icon = new GameImage(),
                        Video = new GameImage { Url = videoUrl },
                        Theme = new GameImage(),
                        Type = isVideo ? GameBackground.BACKGROUND_TYPE_VIDEO : GameBackground.BACKGROUND_TYPE_UNSPECIFIED,
                    });
                }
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
        var def = KuroGameDefinition.FindByGameCode(gameId.Id);
        List<GameBanner> banners = [];
        List<GamePost> posts = [];

        if (!string.IsNullOrWhiteSpace(def?.LegacyInformationAppKey))
        {
            try
            {
                string url = $"{GetApiBaseUrl()}/launcher/{def.LegacyInformationAppKey}/{def.GameCode}/information/zh-Hans.json";
                using var request = new HttpRequestMessage(HttpMethod.Get, url)
                {
                    VersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
                };
                using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    var info = await response.Content.ReadFromJsonAsync(KuroJsonContext.Default.KuroInformationResponse, cancellationToken).ConfigureAwait(false);
                    if (info?.Slideshow is not null)
                    {
                        int idx = 0;
                        foreach (var item in info.Slideshow)
                        {
                            idx++;
                            if (string.IsNullOrWhiteSpace(item.Url))
                            {
                                continue;
                            }
                            banners.Add(new GameBanner
                            {
                                Id = item.Md5 ?? idx.ToString(),
                                Image = new GameImage
                                {
                                    Url = item.Url,
                                    Link = item.JumpUrl ?? string.Empty,
                                    MD5 = item.Md5 ?? string.Empty,
                                }
                            });
                        }
                    }

                    AppendGuidancePosts(posts, info?.Guidance?.Activity?.Contents, GamePostType.POST_TYPE_ACTIVITY);
                    AppendGuidancePosts(posts, info?.Guidance?.Notice?.Contents, GamePostType.POST_TYPE_ANNOUNCE);
                    AppendGuidancePosts(posts, info?.Guidance?.News?.Contents, GamePostType.POST_TYPE_INFO);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
            }
        }

        return new GameContent
        {
            GameId = gameId,
            Language = Language,
            Banners = banners,
            Posts = posts,
            SocialMediaList = [],
        };
    }

    public async Task<List<GamePackage>> GetGamePackageAsync(IEnumerable<GameId>? gameIds = null, CancellationToken cancellationToken = default)
    {
        var targets = ResolveTargetGames(gameIds);
        var tasks = targets.Select(async def =>
        {
            KuroGameIndexResponse? index = null;
            try
            {
                index = await GetGameIndexAsync(def.GameCode, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
            }

            KuroResourcePack? mainPack = SelectPrimaryPack(index?.ResourcePacks);
            GamePackageResource? major = null;
            if (!string.IsNullOrWhiteSpace(mainPack?.Version))
            {
                major = new GamePackageResource
                {
                    Version = mainPack.Version,
                    ResListUrl = mainPack.IndexFile ?? string.Empty,
                    AudioPackages = [],
                    GamePackages = [],
                };
            }

            string? preVersion = index?.PreDownload?.Version ?? SelectPrimaryPack(index?.PreDownload?.ResourcePacks)?.Version;
            GamePackageResource? preMajor = null;
            if (!string.IsNullOrWhiteSpace(preVersion))
            {
                preMajor = new GamePackageResource
                {
                    Version = preVersion,
                    ResListUrl = string.Empty,
                    AudioPackages = [],
                    GamePackages = [],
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
        => throw new NotSupportedException("Kuro does not support Sophon chunk builds.");

    public Task<GameSophonPatchBuild> GetGameSophonPatchBuildAsync(GameBranchPackage gameBranchPackage, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Kuro does not support Sophon patch builds.");

    public Task<List<WPFPackageInfo>> GetWPFPackagesAsync(IEnumerable<GameId>? gameIds = null, CancellationToken cancellationToken = default)
        => Task.FromResult<List<WPFPackageInfo>>([]);

    public Task<List<GameDXConfig>> GetDXConfigsAsync(IEnumerable<GPUInfo> gpuInfos, IEnumerable<GameId>? gameIds = null, CancellationToken cancellationToken = default)
        => Task.FromResult<List<GameDXConfig>>([]);

    public Task<List<GamePluginRelease>> GetGamePluginsAsync(IEnumerable<GameId>? gameIds = null, CancellationToken cancellationToken = default)
        => Task.FromResult<List<GamePluginRelease>>([]);

    public Task<GameReservationContent> GetGameReservationContentAsync(GameId gameId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Kuro does not support HoYoPlay reservation content.");

    private static string ResolveStaticBackgroundUrl(KuroBackgroundResponse? bg)
    {
        if (bg is null)
        {
            return string.Empty;
        }
        if (!string.IsNullOrWhiteSpace(bg.FirstFrameImage))
        {
            return bg.FirstFrameImage;
        }
        if (bg.BackgroundFileType != 2 && !string.IsNullOrWhiteSpace(bg.BackgroundFile))
        {
            return bg.BackgroundFile;
        }
        return string.Empty;
    }

    private static KuroResourcePack? SelectPrimaryPack(Dictionary<string, KuroResourcePack>? packs)
    {
        if (packs is null || packs.Count == 0)
        {
            return null;
        }
        foreach (string key in new[] { "hd", "default", "uhd", "sd" })
        {
            if (packs.TryGetValue(key, out KuroResourcePack? pack) && !string.IsNullOrWhiteSpace(pack.Version))
            {
                return pack;
            }
        }
        return packs.Values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.Version));
    }

    private static void AppendGuidancePosts(List<GamePost> posts, List<KuroGuidanceContent>? contents, string postType)
    {
        if (contents is null)
        {
            return;
        }
        int idx = 0;
        foreach (var item in contents)
        {
            idx++;
            if (string.IsNullOrWhiteSpace(item.Content))
            {
                continue;
            }
            posts.Add(new GamePost
            {
                Id = $"{postType}_{idx}",
                Type = postType,
                Title = item.Content,
                Link = item.JumpUrl ?? string.Empty,
                Date = item.Time ?? string.Empty,
            });
        }
    }

    private static string SanitizeBackgroundId(string? bgCode, string fallback)
    {
        string source = string.IsNullOrWhiteSpace(bgCode) ? fallback : bgCode;
        var sb = new StringBuilder(source.Length);
        foreach (char c in source)
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                sb.Append(c);
            }
        }
        return sb.Length > 0 ? sb.ToString() : "kuro";
    }
}
