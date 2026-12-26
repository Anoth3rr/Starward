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
        IconUrl: "https://is1-ssl.mzstatic.com/image/thumb/Purple211/v4/c7/05/61/c705618e-f3b5-ccfc-9373-80d2bdf9a48b/AppIcon-0-0-1x_U007emarketing-0-8-0-85-220.png/512x512bb.jpg");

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
        IconUrl: "https://is1-ssl.mzstatic.com/image/thumb/Purple211/v4/27/37/a1/2737a1b0-5428-64a6-0c4e-6fb34fc02e05/AppIcon-0-0-1x_U007emarketing-0-8-0-85-220.png/512x512bb.jpg");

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
