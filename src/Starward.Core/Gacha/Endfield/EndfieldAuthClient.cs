using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Web;

namespace Starward.Core.Gacha.Endfield;

/// <summary>
/// 明日方舟：终末地（国服）账号认证、Token 交换、日志提取与森空岛签名客户端。
/// </summary>
public class EndfieldAuthClient
{
    public const string BindingAppCodeCN = "be36d44aa36bfb5b";
    public const string SklandAppCodeCN = "4ca99fa6b56cc2fe";
    public const string EndfieldGameAppCode = "endfield";

    private const string SklandPlatform = "3";
    private const string SklandDid = "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:109.0) Gecko/20100101 Firefox/118.0";
    private const string SklandVName = "1.2.0";

    private const string DefaultUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private readonly HttpClient _httpClient;

    public EndfieldAuthClient(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
        };
    }

    public static string GetDefaultLogFilePath()
    {
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(userProfile, @"AppData\LocalLow\HyperGryph\Endfield\sdklogs\HGWebview.log");
    }

    public static string GetDefaultWebCacheDirectory()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, @"PlatformProcess\Cache");
    }

    /// <summary>
    /// 从本地 PlatformProcess WebView 缓存（新版客户端）与 HGWebview.log（旧版客户端）提取所有候选寻访 URL（按优先级和最新顺序去重）。
    /// </summary>
    public static List<string> FindGachaUrlsFromLocalSources(string? customLogPath = null)
    {
        var candidates = new List<string>();
        var seenTokens = new HashSet<string>(StringComparer.Ordinal);

        void TryAddUrl(string url)
        {
            string cleaned = url.Trim().TrimEnd(',', ';', ')', ']', '}');
            if (!cleaned.Contains("u8_token=", StringComparison.OrdinalIgnoreCase)
                && !cleaned.Contains("token=", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            try
            {
                var (token, _) = ParseUrlOrToken(cleaned);
                if (!string.IsNullOrWhiteSpace(token) && seenTokens.Add(token))
                {
                    candidates.Add(cleaned);
                }
            }
            catch
            {
            }
        }

        // 1. 优先扫描新版客户端 QtWebEngine 磁盘缓存（%LOCALAPPDATA%\PlatformProcess\Cache\data_1 等）
        string cacheDir = GetDefaultWebCacheDirectory();
        if (Directory.Exists(cacheDir))
        {
            string[] cacheFiles = ["data_1", "data_2", "data_3", "data_0"];
            foreach (string fileName in cacheFiles)
            {
                string filePath = Path.Combine(cacheDir, fileName);
                if (!File.Exists(filePath))
                {
                    continue;
                }
                try
                {
                    using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var ms = new MemoryStream();
                    fs.CopyTo(ms);
                    string ascii = Encoding.ASCII.GetString(ms.ToArray());
                    var matches = Regex.Matches(ascii, @"https://ef-webview\.hypergryph\.com/[^\x00""\s'<>]+", RegexOptions.IgnoreCase);
                    // 先收集 /api/record/ 与 /page/gacha_ 链接（倒序，越靠后通常越新）
                    for (int i = matches.Count - 1; i >= 0; i--)
                    {
                        string val = matches[i].Value;
                        if (val.Contains("/api/record/", StringComparison.OrdinalIgnoreCase)
                            || val.Contains("/page/gacha_", StringComparison.OrdinalIgnoreCase))
                        {
                            TryAddUrl(val);
                        }
                    }
                    // 再补充同域名下其他带 token/u8_token 的链接作为兜底
                    for (int i = matches.Count - 1; i >= 0; i--)
                    {
                        TryAddUrl(matches[i].Value);
                    }
                }
                catch
                {
                }
            }
        }

        // 2. 回退扫描旧版客户端 HGWebview.log
        string logPath = string.IsNullOrWhiteSpace(customLogPath) ? GetDefaultLogFilePath() : customLogPath;
        if (File.Exists(logPath))
        {
            try
            {
                using var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                var logUrls = new List<string>();
                while (reader.ReadLine() is string line)
                {
                    if (line.Contains("ef-webview.hypergryph.com/", StringComparison.OrdinalIgnoreCase))
                    {
                        var match = Regex.Match(line, @"https://ef-webview\.hypergryph\.com/[^\s""'<>]+", RegexOptions.IgnoreCase);
                        if (match.Success)
                        {
                            logUrls.Add(match.Value);
                        }
                    }
                }
                for (int i = logUrls.Count - 1; i >= 0; i--)
                {
                    TryAddUrl(logUrls[i]);
                }
            }
            catch
            {
            }
        }

        return candidates;
    }

    /// <summary>
    /// 从本地缓存或 HGWebview.log 提取最新的国服终末地寻访 URL。
    /// </summary>
    public static string? FindGachaUrlFromLocalLog(string? customPath = null)
    {
        return FindGachaUrlsFromLocalSources(customPath).FirstOrDefault();
    }

    /// <summary>
    /// 解析用户输入的寻访 URL 或原始 u8_token。
    /// </summary>
    public static (string U8Token, string ServerId) ParseUrlOrToken(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            throw new ArgumentException("请输入有效的寻访链接或 u8_token。");
        }

        string trimmed = input.Trim().Trim('"', '\'');
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
            {
                throw new ArgumentException("无法解析该 URL，请确认链接完整。");
            }
            var query = HttpUtility.ParseQueryString(uri.Query);
            string? token = query["u8_token"];
            if (string.IsNullOrWhiteSpace(token))
            {
                token = query["token"];
            }
            if (string.IsNullOrWhiteSpace(token))
            {
                throw new ArgumentException("URL 中未找到 u8_token 或 token 参数。");
            }
            string? serverId = query["server_id"] ?? query["serverId"] ?? query["server"];
            if (string.IsNullOrWhiteSpace(serverId))
            {
                serverId = "1";
            }
            return (token.Trim(), serverId.Trim());
        }

        // 允许直接粘贴 query 字符串（如 u8_token=xxx&server_id=1）
        if (trimmed.Contains("u8_token=", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("token=", StringComparison.OrdinalIgnoreCase))
        {
            var query = HttpUtility.ParseQueryString(trimmed.TrimStart('?'));
            string? token = query["u8_token"] ?? query["token"];
            if (!string.IsNullOrWhiteSpace(token))
            {
                string serverId = query["server_id"] ?? query["serverId"] ?? query["server"] ?? "1";
                return (token.Trim(), serverId.Trim());
            }
        }

        // 否则视为原始 u8_token
        return (trimmed, "1");
    }

    /// <summary>
    /// 通过鹰角通行证主 token 换取绑定服务 OAuth token。
    /// </summary>
    public async Task<string> GrantOAuthTokenAsync(string hgToken, CancellationToken cancellationToken = default)
    {
        var payload = new JsonObject
        {
            ["type"] = 1,
            ["appCode"] = BindingAppCodeCN,
            ["token"] = hgToken,
        };
        using var req = CreateJsonPost("https://as.hypergryph.com/user/oauth2/v2/grant", payload);
        using var rsp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        rsp.EnsureSuccessStatusCode();
        var root = await rsp.Content.ReadFromJsonAsync<JsonObject>(cancellationToken).ConfigureAwait(false);
        int status = root?["status"]?.GetValue<int>() ?? -1;
        string? token = root?["data"]?["token"]?.GetValue<string>();
        if (status != 0 || string.IsNullOrWhiteSpace(token))
        {
            throw new EndfieldApiException(status, root?["msg"]?.GetValue<string>() ?? "鹰角 OAuth 授权失败");
        }
        return token;
    }

    /// <summary>
    /// 查询鹰角通行证绑定的终末地角色列表。
    /// </summary>
    public async Task<List<EndfieldBoundRole>> GetBoundRolesAsync(string oauthToken, CancellationToken cancellationToken = default)
    {
        string url = $"https://binding-api-account-prod.hypergryph.com/account/binding/v1/binding_list?token={Uri.EscapeDataString(oauthToken)}&appCode={EndfieldGameAppCode}";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
        using var rsp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        rsp.EnsureSuccessStatusCode();
        var root = await rsp.Content.ReadFromJsonAsync<JsonObject>(cancellationToken).ConfigureAwait(false);
        int status = root?["status"]?.GetValue<int>() ?? root?["code"]?.GetValue<int>() ?? -1;
        if (status != 0)
        {
            throw new EndfieldApiException(status, root?["msg"]?.GetValue<string>() ?? "获取终末地绑定角色失败");
        }

        var result = new List<EndfieldBoundRole>();
        if (root?["data"]?["list"] is JsonArray appList)
        {
            foreach (var appNode in appList)
            {
                string? appCode = appNode?["appCode"]?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(appCode) && !string.Equals(appCode, EndfieldGameAppCode, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (appNode?["bindingList"] is JsonArray bindingList)
                {
                    foreach (var bindNode in bindingList)
                    {
                        string hgUid = bindNode?["uid"]?.GetValue<string>() ?? string.Empty;
                        string defaultChannel = bindNode?["channelName"]?.GetValue<string>() ?? "官服";
                        if (bindNode?["roles"] is JsonArray roles && roles.Count > 0)
                        {
                            foreach (var roleNode in roles)
                            {
                                string roleId = roleNode?["roleId"]?.GetValue<string>() ?? string.Empty;
                                if (string.IsNullOrWhiteSpace(roleId))
                                {
                                    continue;
                                }
                                result.Add(new EndfieldBoundRole
                                {
                                    HgUid = hgUid,
                                    RoleId = roleId,
                                    Nickname = roleNode?["nickName"]?.GetValue<string>() ?? roleNode?["nickname"]?.GetValue<string>() ?? roleId,
                                    ServerId = roleNode?["serverId"]?.GetValue<string>() ?? "1",
                                    ServerName = roleNode?["serverName"]?.GetValue<string>() ?? defaultChannel,
                                    IsDefault = roleNode?["isDefault"]?.GetValue<bool>() ?? false,
                                });
                            }
                        }
                        else if (!string.IsNullOrWhiteSpace(hgUid))
                        {
                            result.Add(new EndfieldBoundRole
                            {
                                HgUid = hgUid,
                                RoleId = hgUid,
                                Nickname = bindNode?["nickName"]?.GetValue<string>() ?? hgUid,
                                ServerId = "1",
                                ServerName = defaultChannel,
                                IsDefault = bindNode?["isDefault"]?.GetValue<bool>() ?? false,
                            });
                        }
                    }
                }
            }
        }
        return result;
    }

    /// <summary>
    /// 通过绑定 uid + OAuth token 换取寻访接口所需的 u8_token。
    /// </summary>
    public async Task<string> GetU8TokenByUidAsync(string hgUid, string oauthToken, CancellationToken cancellationToken = default)
    {
        var payload = new JsonObject
        {
            ["uid"] = hgUid,
            ["token"] = oauthToken,
        };
        using var req = CreateJsonPost("https://binding-api-account-prod.hypergryph.com/account/binding/v1/u8_token_by_uid", payload);
        using var rsp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        rsp.EnsureSuccessStatusCode();
        var root = await rsp.Content.ReadFromJsonAsync<JsonObject>(cancellationToken).ConfigureAwait(false);
        int status = root?["status"]?.GetValue<int>() ?? root?["code"]?.GetValue<int>() ?? -1;
        string? u8Token = root?["data"]?["token"]?.GetValue<string>();
        if (status != 0 || string.IsNullOrWhiteSpace(u8Token))
        {
            throw new EndfieldApiException(status, root?["msg"]?.GetValue<string>() ?? "换取 u8_token 失败");
        }
        return u8Token;
    }

    /// <summary>
    /// 通过 u8_token 反查游戏角色 UID、RoleId 与昵称（适用于日志抓取与手动输入场景）。
    /// </summary>
    public async Task<EndfieldBoundRole> QueryRoleByU8TokenAsync(string u8Token, string serverId = "1", CancellationToken cancellationToken = default)
    {
        var payload = new JsonObject
        {
            ["token"] = u8Token,
            ["serverId"] = string.IsNullOrWhiteSpace(serverId) ? "1" : serverId,
        };
        using var req = CreateJsonPost("https://u8.hypergryph.com/game/role/v1/query_role_list", payload);
        using var rsp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        rsp.EnsureSuccessStatusCode();
        // 鹰角 query_role_list 响应的 role 对象可能包含重复键（如 nickname / nickName），
        // JsonNode/JsonObject 会抛出重复键异常，因此使用 JsonDocument 安全解析。
        using var stream = await rsp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = doc.RootElement;

        int status = TryGetInt32(root, "status") ?? -1;
        if (status != 0)
        {
            throw new EndfieldApiException(status, TryGetString(root, "msg") ?? "u8_token 无效或已过期");
        }

        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            throw new EndfieldApiException(-1, "未查询到终末地角色数据");
        }

        string hgUid = TryGetString(data, "uid") ?? string.Empty;
        JsonElement? targetRole = null;
        if (data.TryGetProperty("roles", out var roles) && roles.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in roles.EnumerateArray())
            {
                if (targetRole is null)
                {
                    targetRole = r;
                }
                if (string.Equals(TryGetString(r, "serverId"), serverId, StringComparison.OrdinalIgnoreCase))
                {
                    targetRole = r;
                    break;
                }
            }
        }

        string roleId = (targetRole.HasValue ? TryGetString(targetRole.Value, "roleId") : null) ?? hgUid;
        string nickname = (targetRole.HasValue ? (TryGetString(targetRole.Value, "nickname") ?? TryGetString(targetRole.Value, "nickName")) : null)
            ?? roleId;
        string resolvedServerId = (targetRole.HasValue ? TryGetString(targetRole.Value, "serverId") : null) ?? serverId;
        string serverName = (targetRole.HasValue ? TryGetString(targetRole.Value, "serverName") : null) ?? "官服";

        if (string.IsNullOrWhiteSpace(roleId))
        {
            throw new EndfieldApiException(-1, "未查询到终末地角色信息");
        }

        return new EndfieldBoundRole
        {
            HgUid = hgUid,
            RoleId = roleId,
            Nickname = nickname,
            ServerId = resolvedServerId,
            ServerName = serverName,
            IsDefault = true,
        };
    }

    private static string? TryGetString(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        foreach (var prop in element.EnumerateObject())
        {
            if (string.Equals(prop.Name, propertyName, StringComparison.Ordinal))
            {
                return prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString(),
                    JsonValueKind.Number => prop.Value.GetRawText(),
                    _ => null,
                };
            }
        }
        return null;
    }

    private static int? TryGetInt32(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        foreach (var prop in element.EnumerateObject())
        {
            if (string.Equals(prop.Name, propertyName, StringComparison.Ordinal))
            {
                if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out int v))
                {
                    return v;
                }
                if (prop.Value.ValueKind == JsonValueKind.String && int.TryParse(prop.Value.GetString(), out int sv))
                {
                    return sv;
                }
            }
        }
        return null;
    }

    /// <summary>
    /// 通过鹰角主 token 换取森空岛 cred 与签名 token（用于同步官方森空岛图床图标）。
    /// </summary>
    public async Task<EndfieldSklandCredential?> TryGetSklandCredentialAsync(string hgToken, CancellationToken cancellationToken = default)
    {
        try
        {
            var grantPayload = new JsonObject
            {
                ["type"] = 0,
                ["appCode"] = SklandAppCodeCN,
                ["token"] = hgToken,
            };
            using var grantReq = CreateJsonPost("https://as.hypergryph.com/user/oauth2/v2/grant", grantPayload);
            using var grantRsp = await _httpClient.SendAsync(grantReq, cancellationToken).ConfigureAwait(false);
            if (!grantRsp.IsSuccessStatusCode)
            {
                return null;
            }
            var grantRoot = await grantRsp.Content.ReadFromJsonAsync<JsonObject>(cancellationToken).ConfigureAwait(false);
            if ((grantRoot?["status"]?.GetValue<int>() ?? -1) != 0)
            {
                return null;
            }
            string? code = grantRoot?["data"]?["code"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(code))
            {
                return null;
            }

            var credPayload = new JsonObject
            {
                ["kind"] = 1,
                ["code"] = code,
            };
            using var credReq = CreateJsonPost("https://zonai.skland.com/api/v1/user/auth/generate_cred_by_code", credPayload);
            using var credRsp = await _httpClient.SendAsync(credReq, cancellationToken).ConfigureAwait(false);
            if (!credRsp.IsSuccessStatusCode)
            {
                return null;
            }
            var credRoot = await credRsp.Content.ReadFromJsonAsync<JsonObject>(cancellationToken).ConfigureAwait(false);
            if ((credRoot?["code"]?.GetValue<int>() ?? -1) != 0)
            {
                return null;
            }
            string? cred = credRoot?["data"]?["cred"]?.GetValue<string>();
            string? signToken = credRoot?["data"]?["token"]?.GetValue<string>();
            string userId = credRoot?["data"]?["userId"]?.ToString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(cred) || string.IsNullOrWhiteSpace(signToken))
            {
                return null;
            }

            return new EndfieldSklandCredential
            {
                Cred = cred,
                Token = signToken,
                UserId = userId,
            };
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 构造森空岛 zonai 接口签名请求头。
    /// </summary>
    public static Dictionary<string, string> BuildSklandHeaders(string cred, string token, string path, string query = "", string? body = null)
    {
        string timestamp = ((DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 300) / 1000).ToString();
        string headerJson = $"{{\"platform\":\"{SklandPlatform}\",\"timestamp\":\"{timestamp}\",\"dId\":\"{SklandDid}\",\"vName\":\"{SklandVName}\"}}";
        string payload = body ?? query;
        string raw = $"{path}{payload}{timestamp}{headerJson}";

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(token));
        byte[] hmacBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(raw));
        string hexHmac = Convert.ToHexStringLower(hmacBytes);

        byte[] md5Bytes = MD5.HashData(Encoding.UTF8.GetBytes(hexHmac));
        string sign = Convert.ToHexStringLower(md5Bytes);

        return new Dictionary<string, string>
        {
            ["cred"] = cred,
            ["sign"] = sign,
            ["platform"] = SklandPlatform,
            ["timestamp"] = timestamp,
            ["dId"] = SklandDid,
            ["vName"] = SklandVName,
        };
    }

    private static HttpRequestMessage CreateJsonPost(string url, JsonObject body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
        return req;
    }
}
