using Starward.Core.HoYoPlay;

namespace Starward.Core.Kuro;

/// <summary>
/// 库洛游戏（Kuro Games）官方启动器下的游戏元数据定义。
/// </summary>
public sealed record KuroGameDefinition(
    string GameCode,
    GameBiz GameBiz,
    string NameZh,
    string NameEn,
    string IntroductionZh,
    string IntroductionEn,
    string ExeFileName,
    string InstallationDir,
    string GameScreenshotDir,
    string IconUrl,
    string? LegacyInformationAppKey = null)
{
    public GameId ToGameId() => new(GameCode, GameBiz);

    public string GetLocalizedName(string language) =>
        language.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? NameZh : NameEn;

    public string GetLocalizedIntroduction(string language) =>
        language.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? IntroductionZh : IntroductionEn;

    public static readonly KuroGameDefinition WutheringWavesCN = new(
        GameCode: GameId.wuwa_cn,
        GameBiz: GameBiz.wuwa_cn,
        NameZh: "鸣潮",
        NameEn: "Wuthering Waves",
        IntroductionZh: "《鸣潮》是由库洛游戏开发的开放世界动作类角色扮演游戏。",
        IntroductionEn: "Wuthering Waves is an open-world action RPG developed by Kuro Games.",
        ExeFileName: "Wuthering Waves.exe",
        InstallationDir: "Wuthering Waves Game",
        GameScreenshotDir: "Client/Saved/ScreenShot",
        IconUrl: "https://is1-ssl.mzstatic.com/image/thumb/Purple211/v4/1a/1a/75/1a1a7539-aae7-9ce9-2598-98d89a6ea26a/AppIcon-0-0-1x_U007emarketing-0-8-0-85-220.png/512x512bb.jpg",
        LegacyInformationAppKey: "10003_Y8xXrXk65DqFHEDgApn3cpK5lfczpFx5");

    public static readonly KuroGameDefinition PunishingGrayRavenCN = new(
        GameCode: GameId.pgr_cn,
        GameBiz: GameBiz.pgr_cn,
        NameZh: "战双帕弥什",
        NameEn: "Punishing: Gray Raven",
        IntroductionZh: "《战双帕弥什》是由库洛游戏开发的末世科幻题材3D动作角色扮演游戏。",
        IntroductionEn: "Punishing: Gray Raven is a fast-paced ultra-stylish 3D action RPG developed by Kuro Games.",
        ExeFileName: "PGR.exe",
        InstallationDir: "Punishing Gray Raven Game",
        GameScreenshotDir: "PGR_Data/ScreenShot",
        IconUrl: "https://is1-ssl.mzstatic.com/image/thumb/Purple221/v4/9b/6b/00/9b6b001f-ab9c-8374-ef29-8e735b23e089/AppIcon-0-0-1x_U007emarketing-0-8-0-85-220.png/512x512bb.jpg");

    private static readonly IReadOnlyList<KuroGameDefinition> ChinaOfficialGames =
    [
        WutheringWavesCN,
        PunishingGrayRavenCN,
    ];

    public static IReadOnlyList<KuroGameDefinition> GetGames(LauncherConfig launcherConfig)
    {
        return launcherConfig.Region switch
        {
            ServerRegion.Kuro => ChinaOfficialGames,
            _ => [],
        };
    }

    public static KuroGameDefinition? FindByGameCode(string? gameCode)
    {
        if (string.IsNullOrWhiteSpace(gameCode))
        {
            return null;
        }
        foreach (var item in ChinaOfficialGames)
        {
            if (string.Equals(item.GameCode, gameCode, StringComparison.OrdinalIgnoreCase))
            {
                return item;
            }
        }
        return null;
    }
}
