using Starward.Core.HoYoPlay;

namespace Starward.Core.HappyElements;

/// <summary>
/// 乐元素（Happy Elements）官方游戏元数据定义。
/// </summary>
public sealed record HappyElementsGameDefinition(
    string AppId,
    GameBiz GameBiz,
    string NameZh,
    string NameEn,
    string IntroductionZh,
    string IntroductionEn,
    string ExeFileName,
    string InstallationDir,
    string GameScreenshotDir,
    string IconUrl,
    string DefaultBackgroundUrl)
{
    public GameId ToGameId() => new(AppId, GameBiz);

    public string GetLocalizedName(string language) =>
        language.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? NameZh : NameEn;

    public string GetLocalizedIntroduction(string language) =>
        language.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? IntroductionZh : IntroductionEn;

    public static readonly HappyElementsGameDefinition SilverPalaceCN = new(
        AppId: GameId.silverpalace_cn,
        GameBiz: GameBiz.silverpalace_cn,
        NameZh: "白银之城",
        NameEn: "Silver Palace",
        IntroductionZh: "《白银之城》是由乐元素研发的维多利亚奇幻侦探题材开放世界动作角色扮演游戏。",
        IntroductionEn: "Silver Palace is a Victorian fantasy detective open-world action RPG developed by Happy Elements.",
        ExeFileName: "SilverPalaceClient-Win64-Shipping.exe",
        InstallationDir: "Silver Palace",
        GameScreenshotDir: "SilverPalace/Saved/Screenshots",
        IconUrl: "https://is1-ssl.mzstatic.com/image/thumb/Purple221/v4/82/50/2d/82502dad-2243-65cb-c7de-3e82806f658c/AppIcon-0-0-1x_U007emarketing-0-4-85-220.png/512x512bb.jpg",
        DefaultBackgroundUrl: "https://fcupload.happyelements.com/uploads/file/20261212/384ae5445bf76e532dad6fea9fcc9b8c.jpg");

    private static readonly IReadOnlyList<HappyElementsGameDefinition> ChinaOfficialGames =
    [
        SilverPalaceCN,
    ];

    public static IReadOnlyList<HappyElementsGameDefinition> GetGames(LauncherConfig launcherConfig)
    {
        return launcherConfig.Region switch
        {
            ServerRegion.HappyElements => ChinaOfficialGames,
            _ => [],
        };
    }

    public static HappyElementsGameDefinition? FindByAppId(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            return null;
        }
        foreach (var item in ChinaOfficialGames)
        {
            if (string.Equals(item.AppId, appId, StringComparison.OrdinalIgnoreCase))
            {
                return item;
            }
        }
        return null;
    }
}
