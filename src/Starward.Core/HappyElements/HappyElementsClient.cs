using Starward.Core.HoYoPlay;
using Starward.Core.Passport;
using System.Text;
using System.Text.Json;

namespace Starward.Core.HappyElements;

/// <summary>
/// 乐元素（Happy Elements）启动器客户端适配器（如《白银之城》），实现 <see cref="IHoYoPlayClient"/> 以复用启动器与缓存管线。
/// 优先读取本机官方启动器缓存的 manifest.json（获取最新背景、轮播图、公告与社媒链接），缺失时回退至官方静态资源。
/// </summary>
public class HappyElementsClient : IHoYoPlayClient
{
    public required LauncherConfig LauncherConfig { get; set; }

    public string Language { get; set => field = LanguageUtil.FilterLanguage(value); } = "zh-cn";

    public PassportUserInfo? PassportUserInfo { get; set; }

    private IEnumerable<HappyElementsGameDefinition> ResolveTargetGames(IEnumerable<GameId>? gameIds)
    {
        var catalog = HappyElementsGameDefinition.GetGames(LauncherConfig);
        if (gameIds is null)
        {
            return catalog;
        }
        HashSet<string> ids = gameIds.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return catalog.Where(x => ids.Contains(x.AppId));
    }

    private static async Task<SilverPalaceManifest?> TryReadLocalSilverPalaceManifestAsync(CancellationToken cancellationToken)
    {
        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(appData))
            {
                return null;
            }
            string manifestPath = Path.Combine(appData, "SilverPalaceLauncherCN", "template", "manifest.json");
            if (!File.Exists(manifestPath))
            {
                return null;
            }
            string json = await File.ReadAllTextAsync(manifestPath, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize(json, HappyElementsJsonContext.Default.SilverPalaceManifest);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static (string Url, string Md5) ResolveSilverPalaceBackground(SilverPalaceManifest? manifest, HappyElementsGameDefinition def)
    {
        var thumb = manifest?.Modules?.MainThumbnail?
            .OrderBy(x => x.Sort)
            .Select(x => GetLangValue(x.Langs))
            .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x?.Cdn));

        if (!string.IsNullOrWhiteSpace(thumb?.Cdn))
        {
            return (NormalizeUrl(thumb.Cdn), thumb.Md5 ?? string.Empty);
        }
        return (def.DefaultBackgroundUrl, string.Empty);
    }

    public async Task<List<GameInfo>> GetGameInfoAsync(CancellationToken cancellationToken = default)
    {
        var games = HappyElementsGameDefinition.GetGames(LauncherConfig);
        SilverPalaceManifest? manifest = await TryReadLocalSilverPalaceManifestAsync(cancellationToken).ConfigureAwait(false);
        var list = new List<GameInfo>(games.Count);

        foreach (var def in games)
        {
            string name = def.GetLocalizedName(Language);
            string intro = def.GetLocalizedIntroduction(Language);
            (string bgUrl, string bgMd5) = ResolveSilverPalaceBackground(manifest, def);

            list.Add(new GameInfo
            {
                Id = def.AppId,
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
            });
        }

        return list;
    }

    public async Task<List<GameBackgroundInfo>> GetGameBackgroundAsync(CancellationToken cancellationToken = default)
    {
        var games = HappyElementsGameDefinition.GetGames(LauncherConfig);
        SilverPalaceManifest? manifest = await TryReadLocalSilverPalaceManifestAsync(cancellationToken).ConfigureAwait(false);
        var list = new List<GameBackgroundInfo>(games.Count);

        foreach (var def in games)
        {
            (string bgUrl, string bgMd5) = ResolveSilverPalaceBackground(manifest, def);
            List<GameBackground> backgrounds = [];
            if (!string.IsNullOrWhiteSpace(bgUrl))
            {
                backgrounds.Add(new GameBackground
                {
                    Id = SanitizeId(bgMd5, def.AppId),
                    Background = new GameImage { Url = bgUrl, MD5 = bgMd5 },
                    Icon = new GameImage(),
                    Video = new GameImage(),
                    Theme = new GameImage(),
                    Type = GameBackground.BACKGROUND_TYPE_UNSPECIFIED,
                });
            }

            list.Add(new GameBackgroundInfo
            {
                GameId = def.ToGameId(),
                Backgrounds = backgrounds,
            });
        }

        return list;
    }

    public async Task<GameContent> GetGameContentAsync(GameId gameId, CancellationToken cancellationToken = default)
    {
        SilverPalaceManifest? manifest = await TryReadLocalSilverPalaceManifestAsync(cancellationToken).ConfigureAwait(false);
        List<GameBanner> banners = [];
        List<GamePost> posts = [];
        List<GameSocialMedia> socialMedias = [];

        if (manifest?.Modules is not null)
        {
            if (manifest.Modules.Carousel is not null)
            {
                foreach (var slot in manifest.Modules.Carousel.OrderBy(x => x.Sort))
                {
                    var img = GetLangValue(slot.Langs)?.Image;
                    if (string.IsNullOrWhiteSpace(img?.Cdn))
                    {
                        continue;
                    }
                    banners.Add(new GameBanner
                    {
                        Id = slot.SlotId.ToString(),
                        Image = new GameImage
                        {
                            Url = NormalizeUrl(img.Cdn),
                            Link = img.Link ?? string.Empty,
                            MD5 = img.Md5 ?? string.Empty,
                        }
                    });
                }
            }

            AppendPosts(posts, manifest.Modules.Active, GamePostType.POST_TYPE_ACTIVITY);
            AppendPosts(posts, manifest.Modules.Announcements, GamePostType.POST_TYPE_ANNOUNCE);
            AppendPosts(posts, manifest.Modules.Info, GamePostType.POST_TYPE_INFO);

            var socials = GetLangValue(manifest.Modules.SocialMedia);
            if (socials is not null)
            {
                int index = 0;
                foreach (var item in socials)
                {
                    index++;
                    List<GameSocialMediaLink> links = [];
                    string jump = item.JumpLink ?? item.ShareUrl ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(jump))
                    {
                        links.Add(new GameSocialMediaLink
                        {
                            Title = item.Name ?? string.Empty,
                            Link = jump,
                        });
                    }
                    socialMedias.Add(new GameSocialMedia
                    {
                        Id = index.ToString(),
                        Icon = new GameImage { Url = NormalizeUrl(item.Icon?.Cdn), Link = jump },
                        QrImage = new GameImage { Url = NormalizeUrl(item.QrCode?.Cdn), MD5 = item.QrCode?.Md5 ?? string.Empty },
                        QrDesc = item.Name ?? string.Empty,
                        Links = links,
                    });
                }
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

    public Task<List<GamePackage>> GetGamePackageAsync(IEnumerable<GameId>? gameIds = null, CancellationToken cancellationToken = default)
    {
        var list = ResolveTargetGames(gameIds).Select(def => new GamePackage
        {
            GameId = def.ToGameId(),
            Main = new GamePackageVersion { Major = null, Patches = [] },
            PreDownload = new GamePackageVersion { Major = null, Patches = [] },
        }).ToList();
        return Task.FromResult(list);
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
        => throw new NotSupportedException("HappyElements does not support Sophon chunk builds.");

    public Task<GameSophonPatchBuild> GetGameSophonPatchBuildAsync(GameBranchPackage gameBranchPackage, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("HappyElements does not support Sophon patch builds.");

    public Task<List<WPFPackageInfo>> GetWPFPackagesAsync(IEnumerable<GameId>? gameIds = null, CancellationToken cancellationToken = default)
        => Task.FromResult<List<WPFPackageInfo>>([]);

    public Task<List<GameDXConfig>> GetDXConfigsAsync(IEnumerable<GPUInfo> gpuInfos, IEnumerable<GameId>? gameIds = null, CancellationToken cancellationToken = default)
        => Task.FromResult<List<GameDXConfig>>([]);

    public Task<List<GamePluginRelease>> GetGamePluginsAsync(IEnumerable<GameId>? gameIds = null, CancellationToken cancellationToken = default)
        => Task.FromResult<List<GamePluginRelease>>([]);

    public Task<GameReservationContent> GetGameReservationContentAsync(GameId gameId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("HappyElements does not support HoYoPlay reservation content.");

    private static T? GetLangValue<T>(Dictionary<string, T>? dict)
    {
        if (dict is null || dict.Count == 0)
        {
            return default;
        }
        if (dict.TryGetValue("zh_CN", out T? zh))
        {
            return zh;
        }
        return dict.Values.FirstOrDefault();
    }

    private static void AppendPosts(List<GamePost> posts, List<SilverPalacePostSlot>? slots, string postType)
    {
        if (slots is null)
        {
            return;
        }
        foreach (var slot in slots.OrderBy(x => x.Sort))
        {
            var lang = GetLangValue(slot.Langs);
            if (string.IsNullOrWhiteSpace(lang?.Content))
            {
                continue;
            }
            string date = !string.IsNullOrWhiteSpace(lang.Date)
                ? lang.Date
                : slot.StartTime > 0
                    ? DateTimeOffset.FromUnixTimeMilliseconds(slot.StartTime).ToLocalTime().ToString("MM/dd")
                    : string.Empty;

            posts.Add(new GamePost
            {
                Id = slot.SlotId.ToString(),
                Type = postType,
                Title = lang.Content,
                Link = lang.Link ?? string.Empty,
                Date = date,
            });
        }
    }

    private static string NormalizeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return string.Empty;
        }
        return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri.AbsoluteUri : url;
    }

    private static string SanitizeId(string? md5, string fallback)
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
        return sb.Length > 0 ? sb.ToString() : "happyelements";
    }
}
