using System.Net;
using System.Net.Http.Json;

namespace Starward.Core.Gacha.Endfield;

/// <summary>
/// 明日方舟：终末地（国服）寻访记录与卡池元数据 API 客户端。
/// </summary>
public class EndfieldGachaClient
{
    private const string BaseHostCN = "https://ef-webview.hypergryph.com";
    private const string DefaultUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private readonly HttpClient _httpClient;

    public EndfieldGachaClient(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
        };
    }

    /// <summary>
    /// 获取角色寻访卡池类型清单（跳过启程寻访新手池）。
    /// </summary>
    public async Task<List<string>> GetCharPoolTypesAsync(string u8Token, string serverId = "1", string lang = "zh-cn", CancellationToken cancellationToken = default)
    {
        try
        {
            string url = $"{BaseHostCN}/api/record/char/meta?lang={Uri.EscapeDataString(lang)}&token={Uri.EscapeDataString(u8Token)}&server_id={Uri.EscapeDataString(serverId)}";
            var wrapper = await GetAsync<EndfieldApiWrapper<EndfieldCharMetaData>>(url, cancellationToken).ConfigureAwait(false);
            if (wrapper?.Code == 0 && wrapper.Data?.Tabs is { Count: > 0 } tabs)
            {
                var result = new List<string>();
                foreach (var tab in tabs)
                {
                    string? poolType = tab.PoolType?.Trim();
                    if (string.IsNullOrWhiteSpace(poolType))
                    {
                        continue;
                    }
                    if (EndfieldGachaPoolType.IsBeginnerPool(poolType))
                    {
                        continue;
                    }
                    if (!result.Contains(poolType, StringComparer.Ordinal))
                    {
                        result.Add(poolType);
                    }
                }
                if (result.Count > 0)
                {
                    return result;
                }
            }
        }
        catch
        {
            // meta 不可用时回退到默认卡池列表
        }
        return [.. EndfieldGachaPoolType.DefaultQueryCharPoolTypes];
    }

    /// <summary>
    /// 分页拉取指定角色卡池类型的寻访记录（按 seq_id 增量截断）。
    /// </summary>
    public async Task<List<EndfieldCharRecordDto>> GetCharRecordsAsync(
        string u8Token,
        string serverId,
        string poolType,
        string? stopSeqId = null,
        string lang = "zh-cn",
        IProgress<int>? pageProgress = null,
        CancellationToken cancellationToken = default)
    {
        var all = new List<EndfieldCharRecordDto>();
        string? nextSeqId = null;
        int page = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            page++;
            pageProgress?.Report(page);

            if (page > 1)
            {
                await Task.Delay(Random.Shared.Next(250, 450), cancellationToken).ConfigureAwait(false);
            }

            string url = $"{BaseHostCN}/api/record/char?lang={Uri.EscapeDataString(lang)}&pool_type={Uri.EscapeDataString(poolType)}&token={Uri.EscapeDataString(u8Token)}&server_id={Uri.EscapeDataString(serverId)}";
            if (!string.IsNullOrWhiteSpace(nextSeqId))
            {
                url += $"&seq_id={Uri.EscapeDataString(nextSeqId)}";
            }

            var wrapper = await GetWithRetryAsync<EndfieldApiWrapper<EndfieldGachaPageData<EndfieldCharRecordDto>>>(url, cancellationToken).ConfigureAwait(false);
            if (wrapper is null)
            {
                break;
            }
            if (wrapper.Code != 0)
            {
                throw new EndfieldApiException(wrapper.Code, wrapper.Msg);
            }

            var list = wrapper.Data?.List;
            if (list is null || list.Count == 0)
            {
                break;
            }

            bool hitStop = false;
            foreach (var item in list)
            {
                if (!string.IsNullOrWhiteSpace(stopSeqId) && CompareSeqId(item.SeqId, stopSeqId) <= 0)
                {
                    hitStop = true;
                    continue;
                }
                all.Add(item);
            }

            if (hitStop || !(wrapper.Data?.HasMore ?? false))
            {
                break;
            }

            string lastSeqId = list[^1].SeqId;
            if (string.IsNullOrWhiteSpace(lastSeqId) || string.Equals(lastSeqId, nextSeqId, StringComparison.Ordinal))
            {
                break;
            }
            nextSeqId = lastSeqId;
        }

        return all;
    }

    /// <summary>
    /// 获取玩家有记录或在线的武器池清单。
    /// </summary>
    public async Task<List<EndfieldWeaponPoolDto>> GetWeaponPoolsAsync(string u8Token, string serverId = "1", string lang = "zh-cn", CancellationToken cancellationToken = default)
    {
        string url = $"{BaseHostCN}/api/record/weapon/pool?lang={Uri.EscapeDataString(lang)}&token={Uri.EscapeDataString(u8Token)}&server_id={Uri.EscapeDataString(serverId)}";
        var wrapper = await GetWithRetryAsync<EndfieldApiWrapper<List<EndfieldWeaponPoolDto>>>(url, cancellationToken).ConfigureAwait(false);
        if (wrapper is null)
        {
            return [];
        }
        if (wrapper.Code != 0)
        {
            throw new EndfieldApiException(wrapper.Code, wrapper.Msg);
        }
        return wrapper.Data ?? [];
    }

    /// <summary>
    /// 分页拉取武器申领记录（支持单池 pool_id 或重构多池合并 pool_ids）。
    /// </summary>
    public async Task<List<EndfieldWeaponRecordDto>> GetWeaponRecordsAsync(
        string u8Token,
        string serverId,
        string poolParamKey,
        string poolParamValue,
        string? stopSeqId = null,
        string lang = "zh-cn",
        IProgress<int>? pageProgress = null,
        CancellationToken cancellationToken = default)
    {
        var all = new List<EndfieldWeaponRecordDto>();
        string? nextSeqId = null;
        int page = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            page++;
            pageProgress?.Report(page);

            if (page > 1)
            {
                await Task.Delay(Random.Shared.Next(250, 450), cancellationToken).ConfigureAwait(false);
            }

            string url = $"{BaseHostCN}/api/record/weapon?lang={Uri.EscapeDataString(lang)}&{poolParamKey}={Uri.EscapeDataString(poolParamValue)}&token={Uri.EscapeDataString(u8Token)}&server_id={Uri.EscapeDataString(serverId)}";
            if (!string.IsNullOrWhiteSpace(nextSeqId))
            {
                url += $"&seq_id={Uri.EscapeDataString(nextSeqId)}";
            }

            var wrapper = await GetWithRetryAsync<EndfieldApiWrapper<EndfieldGachaPageData<EndfieldWeaponRecordDto>>>(url, cancellationToken).ConfigureAwait(false);
            if (wrapper is null)
            {
                break;
            }
            if (wrapper.Code != 0)
            {
                throw new EndfieldApiException(wrapper.Code, wrapper.Msg);
            }

            var list = wrapper.Data?.List;
            if (list is null || list.Count == 0)
            {
                break;
            }

            bool hitStop = false;
            foreach (var item in list)
            {
                if (!string.IsNullOrWhiteSpace(stopSeqId) && CompareSeqId(item.SeqId, stopSeqId) <= 0)
                {
                    hitStop = true;
                    continue;
                }
                all.Add(item);
            }

            if (hitStop || !(wrapper.Data?.HasMore ?? false))
            {
                break;
            }

            string lastSeqId = list[^1].SeqId;
            if (string.IsNullOrWhiteSpace(lastSeqId) || string.Equals(lastSeqId, nextSeqId, StringComparison.Ordinal))
            {
                break;
            }
            nextSeqId = lastSeqId;
        }

        return all;
    }

    /// <summary>
    /// 查询官方卡池详情接口（无需登录），获取 UP 6★ ID 与卡池版本号。
    /// </summary>
    public async Task<EndfieldPoolInfo?> GetPoolContentAsync(string poolId, string serverId = "1", string lang = "zh-cn", CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(poolId))
        {
            return null;
        }
        try
        {
            string url = $"{BaseHostCN}/api/content?lang={Uri.EscapeDataString(lang)}&pool_id={Uri.EscapeDataString(poolId)}&server_id={Uri.EscapeDataString(serverId)}";
            var wrapper = await GetAsync<EndfieldApiWrapper<EndfieldPoolContentData>>(url, cancellationToken).ConfigureAwait(false);
            var pool = wrapper?.Code == 0 ? wrapper.Data?.Pool : null;
            if (pool is null)
            {
                return null;
            }

            var all = pool.All ?? [];
            var upNames = new List<string>();
            if (string.Equals(pool.PoolType, "extra", StringComparison.OrdinalIgnoreCase) && pool.RotateRewardItemList is { Count: > 0 })
            {
                foreach (var reward in pool.RotateRewardItemList)
                {
                    string name = reward.Trim();
                    if (name.EndsWith("的信物", StringComparison.Ordinal))
                    {
                        name = name[..^3].Trim();
                    }
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        upNames.Add(name);
                    }
                }
            }
            if (upNames.Count == 0 && !string.IsNullOrWhiteSpace(pool.Up6Name))
            {
                upNames.Add(pool.Up6Name.Trim());
            }

            var upIds = new List<string>();
            foreach (string upName in upNames)
            {
                var found = all.FirstOrDefault(x => string.Equals(x.Name, upName, StringComparison.Ordinal) && x.Rarity == 6)
                    ?? all.FirstOrDefault(x => string.Equals(x.Name, upName, StringComparison.Ordinal));
                if (!string.IsNullOrWhiteSpace(found?.Id) && !upIds.Contains(found.Id, StringComparer.Ordinal))
                {
                    upIds.Add(found.Id);
                }
            }

            string gachaType = pool.PoolGachaType ?? string.Empty;
            bool isWeapon = string.Equals(gachaType, EndfieldGachaPoolType.CategoryWeapon, StringComparison.OrdinalIgnoreCase)
                || poolId.Contains("weapon", StringComparison.OrdinalIgnoreCase)
                || poolId.Contains("wepon", StringComparison.OrdinalIgnoreCase)
                || poolId.Contains("wpn_", StringComparison.OrdinalIgnoreCase);

            return new EndfieldPoolInfo
            {
                PoolId = poolId,
                PoolGachaType = isWeapon ? EndfieldGachaPoolType.CategoryWeapon : EndfieldGachaPoolType.CategoryChar,
                PoolName = pool.PoolName ?? string.Empty,
                PoolType = isWeapon ? EndfieldGachaPoolType.ResolveWeaponPoolType(poolId, pool.PoolType) : (pool.PoolType ?? string.Empty),
                Up6Ids = string.Join(',', upIds),
                VersionNum = pool.VersionNum?.ToString()?.Trim() ?? string.Empty,
            };
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 查询重构卡池官方累计寻访次数。
    /// </summary>
    public async Task<Dictionary<string, int>> TryGetRerunCountsAsync(string category, string u8Token, string serverId = "1", string lang = "zh-cn", CancellationToken cancellationToken = default)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        try
        {
            string url = $"{BaseHostCN}/api/record/{category}/rerun-counts?lang={Uri.EscapeDataString(lang)}&token={Uri.EscapeDataString(u8Token)}&server_id={Uri.EscapeDataString(serverId)}";
            var wrapper = await GetAsync<EndfieldApiWrapper<List<EndfieldRerunCountDto>>>(url, cancellationToken).ConfigureAwait(false);
            if (wrapper?.Code == 0 && wrapper.Data is not null)
            {
                foreach (var item in wrapper.Data)
                {
                    if (!string.IsNullOrWhiteSpace(item.PoolId) && item.TotalPullCount > 0)
                    {
                        map[item.PoolId.Trim()] = item.TotalPullCount;
                    }
                }
            }
        }
        catch
        {
        }
        return map;
    }

    public static int CompareSeqId(string? left, string? right)
    {
        string a = left?.Trim() ?? string.Empty;
        string b = right?.Trim() ?? string.Empty;
        if (long.TryParse(a, out long la) && long.TryParse(b, out long lb))
        {
            return la.CompareTo(lb);
        }
        if (a.Length != b.Length)
        {
            return a.Length.CompareTo(b.Length);
        }
        return string.CompareOrdinal(a, b);
    }

    private async Task<T?> GetWithRetryAsync<T>(string url, CancellationToken cancellationToken)
    {
        Exception? last = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                return await GetAsync<T>(url, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (EndfieldApiException)
            {
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
                if (attempt < 3)
                {
                    await Task.Delay(500 * attempt, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        throw last ?? new HttpRequestException("请求终末地寻访接口失败");
    }

    private async Task<T?> GetAsync<T>(string url, CancellationToken cancellationToken)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
        using var rsp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        rsp.EnsureSuccessStatusCode();
        return await rsp.Content.ReadFromJsonAsync<T>(cancellationToken).ConfigureAwait(false);
    }
}
