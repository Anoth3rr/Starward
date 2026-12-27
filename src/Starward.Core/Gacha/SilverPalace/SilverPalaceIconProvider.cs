using System.Runtime.InteropServices;
using System.Text.Json;

namespace Starward.Core.Gacha.SilverPalace;

/// <summary>
/// 白银之城角色与动机图标提供器：
/// 基于社区静态资源库 Argent-evidence/evidence + AixLnyt/silverpalace-toolkit/icons.json，
/// 利用 Windows LCMapStringEx 自动建立繁简双键映射，并内置 1.0 全量简体兜底表。
/// </summary>
public class SilverPalaceIconProvider
{
    public const string AssetBaseUrl = "https://raw.githubusercontent.com/Argent-evidence/evidence/main/";
    private const string RemoteIconsJsonUrl = "https://raw.githubusercontent.com/AixLnyt/silverpalace-toolkit/HEAD/web/src/icons.json";

    private readonly HttpClient _httpClient;

    public SilverPalaceIconProvider(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient();
    }

    /// <summary>
    /// 拉取远程图标映射并与内置 1.0 兜底表合并，返回可用于写入 SilverPalaceGachaInfo 的条目列表。
    /// </summary>
    public async Task<List<SilverPalaceGachaInfo>> FetchIconsAsync(CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, SilverPalaceGachaInfo>(StringComparer.OrdinalIgnoreCase);

        // 先加载内置 1.0 简体兜底映射，确保离线/网络受限时依然有完整图标
        foreach (var (name, relPath) in BuiltinFallbackMap)
        {
            AddIconEntry(result, name, relPath);
        }

        // 尝试从社区维护的 icons.json 增量拉取新版本角色/动机映射，并自动繁转简
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, RemoteIconsJsonUrl);
            request.Headers.TryAddWithoutValidation("User-Agent", "Starward");
            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var remoteMap = JsonSerializer.Deserialize(json, SilverPalaceJsonContext.Default.DictionaryStringString);
                if (remoteMap is not null)
                {
                    foreach (var (rawName, relPath) in remoteMap)
                    {
                        if (string.IsNullOrWhiteSpace(rawName) || string.IsNullOrWhiteSpace(relPath) || rawName.StartsWith('<'))
                        {
                            continue;
                        }
                        string trimmed = rawName.Trim();
                        AddIconEntry(result, trimmed, relPath.Trim());

                        string simplified = ToSimplifiedChinese(trimmed);
                        if (!string.IsNullOrWhiteSpace(simplified) && !string.Equals(simplified, trimmed, StringComparison.Ordinal))
                        {
                            AddIconEntry(result, simplified, relPath.Trim());
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // 网络不可达时保留内置兜底映射
        }

        return result.Values.ToList();
    }

    /// <summary>
    /// 仅返回内置 1.0 兜底表（无需网络请求，适合首次加载快速填充）。
    /// </summary>
    public static List<SilverPalaceGachaInfo> GetBuiltinIcons()
    {
        var result = new Dictionary<string, SilverPalaceGachaInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, relPath) in BuiltinFallbackMap)
        {
            AddIconEntry(result, name, relPath);
        }
        return result.Values.ToList();
    }

    private static void AddIconEntry(Dictionary<string, SilverPalaceGachaInfo> map, string itemName, string relPath)
    {
        string normalizedPath = relPath.TrimStart('/');
        string url = normalizedPath.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? normalizedPath
            : AssetBaseUrl + normalizedPath;
        bool isMotive = normalizedPath.StartsWith("motive/", StringComparison.OrdinalIgnoreCase);
        int rarity = InferRarityFromPath(normalizedPath);

        map[itemName] = new SilverPalaceGachaInfo
        {
            ItemName = itemName,
            ItemType = isMotive ? "动机" : "角色",
            Rarity = rarity,
            IconUrl = url,
        };
    }

    private static int InferRarityFromPath(string relPath)
    {
        string file = Path.GetFileNameWithoutExtension(relPath);
        if (relPath.StartsWith("character/", StringComparison.OrdinalIgnoreCase))
        {
            // 15xx 为 5★ 角色，10xx 为 4★ 角色
            if (file.StartsWith("15", StringComparison.Ordinal)) return 5;
            if (file.StartsWith("10", StringComparison.Ordinal)) return 4;
            return 5;
        }
        if (relPath.StartsWith("motive/", StringComparison.OrdinalIgnoreCase))
        {
            // 1205xxxx=5★, 1204xxxx=4★, 1203xxxx=3★
            if (file.StartsWith("1205", StringComparison.Ordinal)) return 5;
            if (file.StartsWith("1204", StringComparison.Ordinal)) return 4;
            if (file.StartsWith("1203", StringComparison.Ordinal)) return 3;
        }
        return 0;
    }

    private const uint LCMAP_SIMPLIFIED_CHINESE = 0x02000000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int LCMapStringEx(
        string lpLocaleName,
        uint dwMapFlags,
        string lpSrcStr,
        int cchSrc,
        char[]? lpDestStr,
        int cchDest,
        nint lpVersionInformation,
        nint lpReserved,
        nint sortHandle);

    public static string ToSimplifiedChinese(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }
        // 处理台服常见异体字
        string pre = text.Replace('祕', '秘').Replace('甦', '苏');
        if (!OperatingSystem.IsWindows())
        {
            return pre;
        }
        try
        {
            int len = LCMapStringEx("zh-CN", LCMAP_SIMPLIFIED_CHINESE, pre, pre.Length, null, 0, nint.Zero, nint.Zero, nint.Zero);
            if (len <= 0)
            {
                return pre;
            }
            char[] buf = new char[len];
            int written = LCMapStringEx("zh-CN", LCMAP_SIMPLIFIED_CHINESE, pre, pre.Length, buf, len, nint.Zero, nint.Zero, nint.Zero);
            return written > 0 ? new string(buf, 0, written) : pre;
        }
        catch
        {
            return pre;
        }
    }

    /// <summary>
    /// 1.0 公测版本全量简体中文名称 -> Argent-evidence/evidence 静态资源相对路径兜底表。
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> BuiltinFallbackMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        // 角色（5★ & 4★）
        ["雾宁"] = "character/101.webp",
        ["灰姑娘"] = "character/1501.webp",
        ["厄什栗"] = "character/1501.webp",
        ["库拉蒂"] = "character/1502.webp",
        ["雷可司"] = "character/1503.webp",
        ["红蔷薇"] = "character/1504.webp",
        ["馨西亚二世"] = "character/1505.webp",
        ["摩戈"] = "character/1507.webp",
        ["汀思黎"] = "character/1509.webp",
        ["海基"] = "character/1002.webp",
        ["法索"] = "character/1003.webp",
        ["阿芙"] = "character/1004.webp",
        ["格林"] = "character/1005.webp",
        ["劳伦"] = "character/1006.webp",
        ["尔阁"] = "character/1007.webp",
        ["边沁"] = "character/1008.webp",
        ["咯噔队长"] = "character/1009.webp",
        ["蓝舌"] = "character/1010.webp",
        ["考狄莱"] = "character/1011.webp",
        ["梭闪"] = "character/1013.webp",
        ["菲斯"] = "character/1014.webp",
        ["古科"] = "character/1016.webp",

        // 5★ 动机
        ["镜中你我之谜"] = "motive/12051001.webp",
        ["秩序与罚之谜"] = "motive/12051002.webp",
        ["小飞侠之谜"] = "motive/12051003.webp",
        ["骑士精神之谜"] = "motive/12052001.webp",
        ["灰姑娘之谜"] = "motive/12052002.webp",
        ["石中流火之谜"] = "motive/12053001.webp",
        ["小红帽之谜"] = "motive/12053002.webp",
        ["隐密齿轮之谜"] = "motive/12053003.webp",
        ["小美人鱼之谜"] = "motive/12054001.webp",
        ["..."] = "motive/12054002.webp",
        ["血洗礼之谜"] = "motive/12055001.webp",
        ["爱与死之谜"] = "motive/12055002.webp",
        ["白雪公主之谜"] = "motive/12055003.webp",
        ["午间梦之谜"] = "motive/12056001.webp",
        ["睡美人之谜"] = "motive/12056002.webp",

        // 4★ 动机
        ["求知欲之谜"] = "motive/12041001.webp",
        ["洞若观火之谜"] = "motive/12041002.webp",
        ["白银失窃之谜"] = "motive/12041005.webp",
        ["堇花凋零之谜"] = "motive/12041008.webp",
        ["雏鸟破壳之谜"] = "motive/12041009.webp",
        ["心跳率之谜"] = "motive/12042001.webp",
        ["形式主义之谜"] = "motive/12042002.webp",
        ["野家族之谜"] = "motive/12042003.webp",
        ["死体苏生之谜"] = "motive/12042004.webp",
        ["无声雨之谜"] = "motive/12042005.webp",
        ["生死相依之谜"] = "motive/12042006.webp",
        ["昔日身影之谜"] = "motive/12042008.webp",
        ["死者降灵之谜"] = "motive/12042009.webp",
        ["办公室之谜"] = "motive/12043001.webp",
        ["机械造物之谜"] = "motive/12043002.webp",
        ["不朽皮囊之谜"] = "motive/12043003.webp",
        ["劳作群蜂之谜"] = "motive/12043004.webp",
        ["异鳞漂泊之谜"] = "motive/12043005.webp",
        ["地下棺椁之谜"] = "motive/12043007.webp",
        ["繁盛辉光之谜"] = "motive/12044001.webp",
        ["旧日圣人之谜"] = "motive/12044003.webp",
        ["塔间振翅之谜"] = "motive/12044005.webp",
        ["新生庆典之谜"] = "motive/12044006.webp",
        ["焚尽灰姑娘之谜"] = "motive/12044008.webp",
        ["青春期之谜"] = "motive/12044002.webp",
        ["象牙塔之谜"] = "motive/12045001.webp",
        ["小大人之谜"] = "motive/12045002.webp",
        ["细针脚之谜"] = "motive/12045003.webp",
        ["空铠甲之谜"] = "motive/12045004.webp",
        ["思维宫殿之谜"] = "motive/12045005.webp",
        ["永恒号之谜"] = "motive/12045007.webp",
        ["假真心之谜"] = "motive/12046001.webp",
        ["闪光灯之谜"] = "motive/12046002.webp",
        ["庆典冷饮之谜"] = "motive/12046003.webp",
        ["小聪明之谜"] = "motive/12046004.webp",
        ["无魂者之谜"] = "motive/12046005.webp",
        ["狩猎眼之谜"] = "motive/12046008.webp",

        // 3★ 动机
        ["硬币之谜"] = "motive/12031001.webp",
        ["尖啸之谜"] = "motive/12031002.webp",
        ["功勋之谜"] = "motive/12031003.webp",
        ["醇厚之谜"] = "motive/12032001.webp",
        ["螯肢之谜"] = "motive/12032002.webp",
        ["重金之谜"] = "motive/12032003.webp",
        ["异类之谜"] = "motive/12033001.webp",
        ["狂速之谜"] = "motive/12033002.webp",
        ["断尾之谜"] = "motive/12033003.webp",
        ["守护之谜"] = "motive/12034001.webp",
        ["挽歌之谜"] = "motive/12034002.webp",
        ["婉歌之谜"] = "motive/12034002.webp",
        ["秘教之谜"] = "motive/12034003.webp",
        ["铅弹之谜"] = "motive/12035001.webp",
        ["刃风之谜"] = "motive/12035002.webp",
        ["炮声之谜"] = "motive/12035003.webp",
        ["糊涂之谜"] = "motive/12036001.webp",
        ["馥郁之谜"] = "motive/12036002.webp",
        ["宝匣之谜"] = "motive/12036003.webp",
    };
}
