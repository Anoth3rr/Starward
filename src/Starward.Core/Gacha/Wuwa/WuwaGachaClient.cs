using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;

namespace Starward.Core.Gacha.Wuwa;

/// <summary>
/// 鸣潮（国服）唤取记录日志提取与官方查询 API 客户端。
/// </summary>
public class WuwaGachaClient
{
    private const string QueryApiUrlCN = "https://gmserver-api.aki-game2.com/gacha/record/query";
    private const string DefaultUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private readonly HttpClient _httpClient;

    public WuwaGachaClient(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
        };
    }

    /// <summary>
    /// 从游戏安装目录的 Client\Saved\Logs\Client.log（支持新版字节异或混淆与旧版明文）、备份日志与 KRSDKWebView\debug.log 提取所有候选国服唤取 URL。
    /// </summary>
    public static List<string> FindGachaUrlsFromGameLogs(string? installPath)
    {
        var candidates = new List<string>();
        var seenRecordIds = new HashSet<string>(StringComparer.Ordinal);

        if (string.IsNullOrWhiteSpace(installPath) || !Directory.Exists(installPath))
        {
            return candidates;
        }

        void CollectUrlsFromText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }
            var matches = Regex.Matches(text, @"https://aki-gm-resources\.aki-game\.com/aki/gacha/index\.html#/record\?[^\s""'<>]+", RegexOptions.IgnoreCase);
            for (int i = matches.Count - 1; i >= 0; i--)
            {
                string url = matches[i].Value.Trim().TrimEnd(',', ';', ')', ']', '}');
                try
                {
                    var parsed = ParseGachaUrl(url);
                    if (!string.IsNullOrWhiteSpace(parsed.RecordId) && seenRecordIds.Add(parsed.RecordId))
                    {
                        candidates.Add(url);
                    }
                }
                catch
                {
                }
            }
        }

        // 支持传入游戏本体目录（含 Client）或启动器根目录（含 Wuthering Waves Game\Client）
        var roots = new List<string> { installPath };
        string nestedGame = Path.Combine(installPath, "Wuthering Waves Game");
        if (Directory.Exists(nestedGame))
        {
            roots.Add(nestedGame);
        }

        // 1. 优先扫描 Client\Saved\Logs\Client.log 及最新备份日志（支持新版客户端字节混淆）
        var clientLogFiles = new List<string>();
        foreach (string root in roots)
        {
            string logsDir = Path.Combine(root, @"Client\Saved\Logs");
            if (!Directory.Exists(logsDir))
            {
                continue;
            }
            string mainLog = Path.Combine(logsDir, "Client.log");
            if (File.Exists(mainLog))
            {
                clientLogFiles.Add(mainLog);
            }
            try
            {
                var backups = Directory.GetFiles(logsDir, "Client-backup-*.log")
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .Take(2);
                clientLogFiles.AddRange(backups);
            }
            catch
            {
            }
        }

        foreach (string logFile in clientLogFiles.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                byte[] bytes = ReadSharedBytes(logFile);
                if (bytes.Length == 0)
                {
                    continue;
                }
                // 先按新版鸣潮 Client.log 字节异或规则解码（奇数位 ^0xA5，偶数位 ^0xEF）
                string decoded = DecodeObfuscatedClientLog(bytes);
                CollectUrlsFromText(decoded);

                // 同时兼容未混淆的旧版明文 Client.log
                string plain = Encoding.UTF8.GetString(bytes);
                CollectUrlsFromText(plain);
            }
            catch
            {
            }
        }

        // 2. 回退扫描旧版 KRSDKWebView\debug.log
        var debugLogFiles = new List<string>();
        foreach (string root in roots)
        {
            debugLogFiles.Add(Path.Combine(root, @"Client\Binaries\Win64\ThirdParty\KrPcSdk_Mainland\KRSDKRes\KRSDKWebView\debug.log"));
        }

        foreach (string debugFile in debugLogFiles.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(debugFile))
            {
                continue;
            }
            try
            {
                byte[] bytes = ReadSharedBytes(debugFile);
                if (bytes.Length > 0)
                {
                    CollectUrlsFromText(Encoding.UTF8.GetString(bytes));
                }
            }
            catch
            {
            }
        }

        return candidates;
    }

    private static byte[] ReadSharedBytes(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        return ms.ToArray();
    }

    private static string DecodeObfuscatedClientLog(byte[] raw)
    {
        byte[] decoded = new byte[raw.Length];
        for (int i = 0; i < raw.Length; i++)
        {
            byte b = raw[i];
            decoded[i] = (b & 1) == 1 ? (byte)(b ^ 0xA5) : (byte)(b ^ 0xEF);
        }
        return Encoding.UTF8.GetString(decoded);
    }

    /// <summary>
    /// 解析鸣潮唤取记录链接（参数位于 #/record? 之后）。
    /// </summary>
    public static WuwaGachaUrlParams ParseGachaUrl(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            throw new ArgumentException("请输入有效的鸣潮唤取记录链接。");
        }

        string trimmed = input.Trim().Trim('"', '\'');
        int qIndex = trimmed.IndexOf('?');
        if (qIndex < 0 || qIndex >= trimmed.Length - 1)
        {
            throw new ArgumentException("链接格式不正确，未找到查询参数（请粘贴完整的 index.html#/record?... 链接）。");
        }

        string queryStr = trimmed[(qIndex + 1)..];
        var query = HttpUtility.ParseQueryString(queryStr);

        string? playerId = query["player_id"] ?? query["playerId"];
        string? serverId = query["svr_id"] ?? query["serverId"];
        string? cardPoolId = query["resources_id"] ?? query["gacha_id"] ?? query["cardPoolId"];
        string? recordId = query["record_id"] ?? query["recordId"];
        string? lang = query["lang"] ?? query["languageCode"];

        if (string.IsNullOrWhiteSpace(playerId) || string.IsNullOrWhiteSpace(recordId) || string.IsNullOrWhiteSpace(serverId))
        {
            throw new ArgumentException("唤取链接缺少必要参数（player_id / svr_id / record_id）。");
        }

        return new WuwaGachaUrlParams
        {
            PlayerId = playerId.Trim(),
            ServerId = serverId.Trim(),
            CardPoolId = string.IsNullOrWhiteSpace(cardPoolId) ? string.Empty : cardPoolId.Trim(),
            RecordId = recordId.Trim(),
            LanguageCode = string.IsNullOrWhiteSpace(lang) ? "zh-Hans" : lang.Trim(),
            RawUrl = trimmed,
        };
    }

    /// <summary>
    /// 查询指定卡池类型的唤取记录（国服接口一次性返回近 6 个月全量记录）。
    /// </summary>
    public async Task<List<WuwaGachaRecordDto>> QueryRecordsAsync(
        WuwaGachaUrlParams urlParams,
        int cardPoolType,
        CancellationToken cancellationToken = default)
    {
        var reqBody = new WuwaGachaQueryRequest
        {
            PlayerId = urlParams.PlayerId,
            CardPoolId = urlParams.CardPoolId,
            CardPoolType = cardPoolType,
            ServerId = urlParams.ServerId,
            LanguageCode = string.IsNullOrWhiteSpace(urlParams.LanguageCode) ? "zh-Hans" : urlParams.LanguageCode,
            RecordId = urlParams.RecordId,
        };

        Exception? lastError = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, QueryApiUrlCN)
                {
                    Content = JsonContent.Create(reqBody),
                };
                req.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
                using var rsp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
                rsp.EnsureSuccessStatusCode();
                var wrapper = await rsp.Content.ReadFromJsonAsync<WuwaApiWrapper<List<WuwaGachaRecordDto>>>(cancellationToken).ConfigureAwait(false);
                if (wrapper is null)
                {
                    return [];
                }
                if (wrapper.Code != 0)
                {
                    throw new WuwaApiException(wrapper.Code, wrapper.Message);
                }
                return wrapper.Data ?? [];
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (WuwaApiException)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
                if (attempt < 3)
                {
                    await Task.Delay(400 * attempt, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        throw lastError ?? new HttpRequestException("请求鸣潮唤取记录接口失败");
    }
}
