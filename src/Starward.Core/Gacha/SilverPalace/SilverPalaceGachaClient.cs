using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Starward.Core.Gacha.SilverPalace;

/// <summary>
/// 白银之城（国服）破幕记录官方接口客户端（redirect 换取 Bearer token + get_list 游标分页）。
/// </summary>
public partial class SilverPalaceGachaClient
{
    private const string GachaHost = "pd-release-cn-gacha.happyelement.com.cn";
    private const string GachaSecret = "x8flJNZFMnUbEoJtueR2cyr0ytNEfs7h";
    private const string GachaListPath = "/server/index.php/gacha/get_list";
    private const string GachaRegion = "cn";
    private const string GachaLang = "c_zh";
    private const string GachaTimeOffset = "28800";

    private readonly HttpClient _httpClient;
    private readonly SilverPalaceAuthClient _authClient;

    public SilverPalaceGachaClient(HttpClient? httpClient = null, SilverPalaceAuthClient? authClient = null)
    {
        _httpClient = httpClient ?? new HttpClient();
        _authClient = authClient ?? new SilverPalaceAuthClient(_httpClient);
    }

    /// <summary>
    /// 拉取指定卡池的全部破幕记录（返回原始接口顺序：最新在前）。
    /// </summary>
    public async Task<List<SilverPalaceGachaRecordDto>> FetchPoolAsync(
        SilverPalaceLocalSession session,
        string poolId,
        IProgress<int>? pageProgress = null,
        CancellationToken cancellationToken = default)
    {
        string ticket = await _authClient.AuthorizeTicketAsync(session, cancellationToken).ConfigureAwait(false);
        string accessToken = await ExchangePoolAccessTokenAsync(session, ticket, poolId, cancellationToken).ConfigureAwait(false);

        var rows = new List<SilverPalaceGachaRecordDto>();
        var seenCursors = new HashSet<string>(StringComparer.Ordinal);
        int page = 1;
        string cursor = string.Empty;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            pageProgress?.Report(page);

            var data = await FetchPageAsync(accessToken, page, cursor, cancellationToken).ConfigureAwait(false);
            var batch = data.LogData ?? [];
            foreach (var rec in batch)
            {
                if (rec.Level is < 0 or > 4)
                {
                    throw new SilverPalaceApiException(-1, $"官方破幕记录星级代码异常（level={rec.Level}）。");
                }
                rows.Add(rec);
            }

            string? nextCursor = NormalizeCursor(data.NextCursor);
            if (batch.Count == 0 && (page > 1 || !string.IsNullOrEmpty(nextCursor)))
            {
                throw new SilverPalaceApiException(-1, "破幕记录分页意外中断，请稍后重试。");
            }
            if (string.IsNullOrEmpty(nextCursor))
            {
                break;
            }
            if (!seenCursors.Add(nextCursor))
            {
                throw new SilverPalaceApiException(-1, "破幕记录分页游标重复，已中止拉取。");
            }

            cursor = nextCursor;
            page++;
            if (page > 1000)
            {
                throw new SilverPalaceApiException(-1, "破幕记录页数超过安全上限。");
            }

            await Task.Delay(260, cancellationToken).ConfigureAwait(false);
        }

        return rows;
    }

    private async Task<string> ExchangePoolAccessTokenAsync(
        SilverPalaceLocalSession session,
        string ticket,
        string poolId,
        CancellationToken cancellationToken)
    {
        long ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // 参数按字母序排列以匹配官方 MD5 签名规则
        var parameters = new (string Key, string Value)[]
        {
            ("inapp", "1"),
            ("lang", GachaLang),
            ("packtype", "release"),
            ("pool_id", poolId),
            ("region", GachaRegion),
            ("role_id", session.RoleId),
            ("ticket", ticket),
            ("timeoffset", GachaTimeOffset),
            ("timestamp", ts.ToString()),
            ("udid", session.DeviceUdid),
            ("user_id", session.UserId),
            ("world_id", session.ServerId),
        };

        string formatted = string.Join('&', parameters.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
        string sign = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(formatted + GachaSecret)));
        string url = $"https://{GachaHost}/gacha/redirect?{formatted}&sign={sign}";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/128.0.0.0 Safari/537.36");

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new SilverPalaceApiException(-1, "无法连接白银之城破幕记录服务，请检查网络。", ex);
        }

        using (response)
        {
            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            string mediaType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
            if (mediaType.StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
            {
                throw new SilverPalaceApiException(-1, "破幕记录服务拒绝了本次认证请求，请重新启动游戏登录后再试。");
            }

            var match = AccessTokenRegex().Match(body);
            if (!match.Success || string.IsNullOrWhiteSpace(match.Groups[1].Value))
            {
                string finalUri = response.RequestMessage?.RequestUri?.Query ?? string.Empty;
                if (finalUri.Contains("invalid_ticket", StringComparison.OrdinalIgnoreCase))
                {
                    throw new SilverPalaceApiException(-1, "登录票据已失效（invalid_ticket），请重新启动游戏登录后再试。");
                }
                throw new SilverPalaceApiException(-1, "获取破幕记录令牌失败，请在游戏内打开一次「破幕记录」或重新登录后再试。");
            }
            return match.Groups[1].Value;
        }
    }

    private async Task<SilverPalaceGachaListData> FetchPageAsync(
        string accessToken,
        int page,
        string cursor,
        CancellationToken cancellationToken)
    {
        long tsMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string url = $"https://{GachaHost}{GachaListPath}?page={page}&cursor={Uri.EscapeDataString(cursor)}&t={tsMs}";

        Exception? lastException = null;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            if (attempt > 0)
            {
                await Task.Delay(1000 * attempt, cancellationToken).ConfigureAwait(false);
            }
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                request.Headers.TryAddWithoutValidation("Referer", $"https://{GachaHost}/{GachaLang}/gacha");
                request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/128.0.0.0 Safari/537.36");

                using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
                string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var wrapper = JsonSerializer.Deserialize(json, SilverPalaceJsonContext.Default.SilverPalaceGachaListResponse);
                if (wrapper is null)
                {
                    throw new SilverPalaceApiException((int)response.StatusCode, $"破幕记录接口返回空响应（HTTP {(int)response.StatusCode}）。");
                }
                if (wrapper.Code != 0 || wrapper.Data is null)
                {
                    string reason = !string.IsNullOrWhiteSpace(wrapper.Desc) ? wrapper.Desc! : (wrapper.Message ?? "未知错误");
                    if (wrapper.Code == -7429 || reason.Contains("busy", StringComparison.OrdinalIgnoreCase))
                    {
                        lastException = new SilverPalaceApiException(wrapper.Code, $"服务器限流（{reason}），请稍后重试。");
                        continue;
                    }
                    if (wrapper.Code == -7399 || reason.Contains("expired", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new SilverPalaceApiException(wrapper.Code, "破幕记录会话已过期，请重试同步。");
                    }
                    throw new SilverPalaceApiException(wrapper.Code, $"读取破幕记录失败：{reason} (code={wrapper.Code})");
                }
                return wrapper.Data;
            }
            catch (SilverPalaceApiException)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastException = ex;
            }
        }

        if (lastException is SilverPalaceApiException apiEx)
        {
            throw apiEx;
        }
        throw new SilverPalaceApiException(-1, $"拉取破幕记录失败：{lastException?.Message}", lastException);
    }

    private static string? NormalizeCursor(JsonElement? raw)
    {
        if (!raw.HasValue)
        {
            return null;
        }
        var el = raw.Value;
        return el.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.String => string.IsNullOrWhiteSpace(el.GetString()) || el.GetString() == "0" ? null : el.GetString(),
            JsonValueKind.Number => el.TryGetInt64(out long n) && n == 0 ? null : el.GetRawText(),
            _ => null,
        };
    }

    [GeneratedRegex(@"GACHA_ACCESS_TOKEN\s*=\s*""([^""]*)""", RegexOptions.Compiled)]
    private static partial Regex AccessTokenRegex();
}
