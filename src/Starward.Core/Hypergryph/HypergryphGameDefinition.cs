using Starward.Core.HoYoPlay;

namespace Starward.Core.Hypergryph;

/// <summary>
/// 鹰角官方启动器下的游戏元数据定义（鹰角 API 按单款游戏 appcode 请求，无全局 getGames 目录接口）。
/// </summary>
public sealed record HypergryphGameDefinition(
    string AppCode,
    GameBiz GameBiz,
    string NameZh,
    string NameEn,
    string IntroductionZh,
    string IntroductionEn,
    string ExeFileName,
    string InstallationDir,
    string GameScreenshotDir,
    string IconUrl)
{
    public GameId ToGameId() => new(AppCode, GameBiz);

    public string GetLocalizedName(string language) =>
        language.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? NameZh : NameEn;

    public string GetLocalizedIntroduction(string language) =>
        language.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? IntroductionZh : IntroductionEn;

    public static readonly HypergryphGameDefinition ArknightsCN = new(
        AppCode: GameId.ak_cn,
        GameBiz: GameBiz.ak_cn,
        NameZh: "明日方舟",
        NameEn: "Arknights",
        IntroductionZh: "《明日方舟》是由鹰角网络自主开发运营的一款策略向即时战略塔防游戏。",
        IntroductionEn: "Arknights is a tactical tower defense RPG developed by Hypergryph.",
        ExeFileName: "Arknights.exe",
        InstallationDir: "Arknights Game",
        GameScreenshotDir: "ScreenShot",
        IconUrl: "https://ak.hypergryph.com/favicon.ico");

    public static readonly HypergryphGameDefinition EndfieldCN = new(
        AppCode: GameId.endfield_cn,
        GameBiz: GameBiz.endfield_cn,
        NameZh: "明日方舟：终末地",
        NameEn: "Arknights: Endfield",
        IntroductionZh: "《明日方舟：终末地》是由鹰角网络自主研发的3D即时策略RPG。",
        IntroductionEn: "Arknights: Endfield is a real-time 3D RPG with strategic elements developed by Hypergryph.",
        ExeFileName: "Endfield.exe",
        InstallationDir: "Arknights Endfield Game",
        GameScreenshotDir: "ScreenShot",
        IconUrl: "https://endfield.hypergryph.com/favicon.ico");

    private static readonly IReadOnlyList<HypergryphGameDefinition> ChinaOfficialGames =
    [
        ArknightsCN,
        EndfieldCN,
    ];

    public static IReadOnlyList<HypergryphGameDefinition> GetGames(LauncherConfig launcherConfig)
    {
        return launcherConfig.Region switch
        {
            ServerRegion.Hypergryph => ChinaOfficialGames,
            _ => [],
        };
    }

    public static HypergryphGameDefinition? FindByAppCode(string? appCode)
    {
        if (string.IsNullOrWhiteSpace(appCode))
        {
            return null;
        }
        foreach (var item in ChinaOfficialGames)
        {
            if (string.Equals(item.AppCode, appCode, StringComparison.Ordinal))
            {
                return item;
            }
        }
        return null;
    }
}
