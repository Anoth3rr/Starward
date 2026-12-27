using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Starward.Core.Gacha.Endfield;

/// <summary>
/// 终末地干员/武器图标与卡池元数据聚合提供者（社区 ArkMetaData 双源 + 森空岛官方接口）。
/// </summary>
public class EndfieldGachaInfoProvider
{
    private static readonly string[] CommunityMirrorBaseUrls =
    [
        "https://raw.giteeusercontent.com/Bhao/ArkMetaData/raw/main",
        "https://raw.githubusercontent.com/bhaoo/ArkMetaData/main",
    ];

    private const string DefaultUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private readonly HttpClient _httpClient;

    public EndfieldGachaInfoProvider(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
            Timeout = TimeSpan.FromSeconds(15),
        };
    }

    /// <summary>
    /// 从社区源（ArkMetaData Gitee / GitHub 双镜像）拉取干员、武器图标与卡池 UP 清单。
    /// </summary>
    public async Task<(List<EndfieldGachaInfo> Items, List<EndfieldPoolInfo> Pools)> FetchCommunityMetadataAsync(CancellationToken cancellationToken = default)
    {
        foreach (string baseUrl in CommunityMirrorBaseUrls)
        {
            try
            {
                var items = new List<EndfieldGachaInfo>();
                var pools = new List<EndfieldPoolInfo>();

                var charsNode = await GetJsonNodeAsync($"{baseUrl}/endfield/data/characters.json", cancellationToken).ConfigureAwait(false);
                if (charsNode is JsonArray charArr)
                {
                    foreach (var node in charArr)
                    {
                        string? id = node?["id"]?.GetValue<string>();
                        if (string.IsNullOrWhiteSpace(id))
                        {
                            continue;
                        }
                        string name = node?["name"]?["zh-cn"]?.GetValue<string>()
                            ?? node?["name"]?["en-us"]?.GetValue<string>()
                            ?? id;
                        int rarity = node?["rarity"]?.GetValue<int>() ?? 4;
                        string? iconRel = node?["assets"]?["icon"]?.GetValue<string>();
                        string iconUrl = string.IsNullOrWhiteSpace(iconRel) ? string.Empty : $"{baseUrl}/{iconRel.TrimStart('/')}";
                        items.Add(new EndfieldGachaInfo
                        {
                            Id = id.Trim(),
                            Name = name.Trim(),
                            ItemType = "干员",
                            Rarity = rarity,
                            Icon = iconUrl,
                            Source = "community",
                        });
                    }
                }

                var weaponsNode = await GetJsonNodeAsync($"{baseUrl}/endfield/data/weapons.json", cancellationToken).ConfigureAwait(false);
                if (weaponsNode is JsonArray weaponArr)
                {
                    foreach (var node in weaponArr)
                    {
                        string? id = node?["id"]?.GetValue<string>();
                        if (string.IsNullOrWhiteSpace(id))
                        {
                            continue;
                        }
                        string name = node?["name"]?["zh-cn"]?.GetValue<string>()
                            ?? node?["name"]?["en-us"]?.GetValue<string>()
                            ?? id;
                        int rarity = node?["rarity"]?.GetValue<int>() ?? 4;
                        string? iconRel = node?["assets"]?["icon"]?.GetValue<string>();
                        string iconUrl = string.IsNullOrWhiteSpace(iconRel) ? string.Empty : $"{baseUrl}/{iconRel.TrimStart('/')}";
                        items.Add(new EndfieldGachaInfo
                        {
                            Id = id.Trim(),
                            Name = name.Trim(),
                            ItemType = "武器",
                            Rarity = rarity,
                            Icon = iconUrl,
                            Source = "community",
                        });
                    }
                }

                var charPoolsNode = await GetJsonNodeAsync($"{baseUrl}/endfield/data/character_pools.json", cancellationToken).ConfigureAwait(false);
                ParseCommunityPools(charPoolsNode, EndfieldGachaPoolType.CategoryChar, pools);

                var weaponPoolsNode = await GetJsonNodeAsync($"{baseUrl}/endfield/data/weapon_pools.json", cancellationToken).ConfigureAwait(false);
                ParseCommunityPools(weaponPoolsNode, EndfieldGachaPoolType.CategoryWeapon, pools);

                if (items.Count > 0)
                {
                    return (items, pools);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // 尝试下一个镜像源
            }
        }

        return ([], []);
    }

    /// <summary>
    /// 从森空岛官方接口拉取终末地干员与武器高清图标（需森空岛 cred + token）。
    /// 结合角色卡片详情（自带精确 charId/weaponId 与官方 CDN 图床）与森空岛 Wiki 目录接口。
    /// </summary>
    public async Task<List<EndfieldGachaInfo>> FetchSklandIconsAsync(
        EndfieldSklandCredential credential,
        string? roleId = null,
        string serverId = "1",
        CancellationToken cancellationToken = default)
    {
        var map = new Dictionary<string, EndfieldGachaInfo>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(credential.Cred) || string.IsNullOrWhiteSpace(credential.Token))
        {
            return [];
        }

        // 1. 若有 roleId，从森空岛终末地角色详情接口提取官方 CDN 干员头像与武器图标
        if (!string.IsNullOrWhiteSpace(roleId))
        {
            try
            {
                string userId = credential.UserId;
                if (string.IsNullOrWhiteSpace(userId))
                {
                    var teen = await GetSklandJsonAsync(credential, "/api/v1/user/teenager", "", cancellationToken).ConfigureAwait(false);
                    userId = teen?["data"]?["teenager"]?["userId"]?.ToString() ?? string.Empty;
                }

                if (!string.IsNullOrWhiteSpace(userId))
                {
                    string query = $"roleId={Uri.EscapeDataString(roleId)}&serverId={Uri.EscapeDataString(serverId)}&userId={Uri.EscapeDataString(userId)}";
                    var detail = await GetSklandJsonAsync(credential, "/web/v1/game/endfield/card/detail", query, cancellationToken).ConfigureAwait(false);
                    var chars = detail?["data"]?["detail"]?["chars"] as JsonArray;
                    if (chars is not null)
                    {
                        foreach (var c in chars)
                        {
                            var charData = c?["charData"];
                            string? charId = charData?["id"]?.GetValue<string>();
                            string? charName = charData?["name"]?.GetValue<string>();
                            string? avatarUrl = charData?["avatarSqUrl"]?.GetValue<string>()
                                ?? charData?["avatarRtUrl"]?.GetValue<string>()
                                ?? charData?["iconUrl"]?.GetValue<string>();
                            int rarity = ParseRarity(charData?["rarity"]);

                            if (!string.IsNullOrWhiteSpace(charId) && !string.IsNullOrWhiteSpace(avatarUrl))
                            {
                                map[charId] = new EndfieldGachaInfo
                                {
                                    Id = charId.Trim(),
                                    Name = charName?.Trim() ?? charId.Trim(),
                                    ItemType = "干员",
                                    Rarity = rarity > 0 ? rarity : 4,
                                    Icon = avatarUrl.Trim(),
                                    Source = "skland",
                                };
                            }

                            var weaponData = c?["weapon"]?["weaponData"];
                            string? weaponId = weaponData?["id"]?.GetValue<string>();
                            string? weaponName = weaponData?["name"]?.GetValue<string>();
                            string? weaponIcon = weaponData?["iconUrl"]?.GetValue<string>();
                            int wRarity = ParseRarity(weaponData?["rarity"]);

                            if (!string.IsNullOrWhiteSpace(weaponId) && !string.IsNullOrWhiteSpace(weaponIcon))
                            {
                                map[weaponId] = new EndfieldGachaInfo
                                {
                                    Id = weaponId.Trim(),
                                    Name = weaponName?.Trim() ?? weaponId.Trim(),
                                    ItemType = "武器",
                                    Rarity = wRarity > 0 ? wRarity : 4,
                                    Icon = weaponIcon.Trim(),
                                    Source = "skland",
                                };
                            }
                        }
                    }
                }
            }
            catch
            {
            }
        }

        // 2. 尝试拉取森空岛 Wiki 干员/武器目录（按名称映射补充官方图床图标）
        foreach (int typeMainId in new[] { 1, 2 })
        {
            try
            {
                string query = $"typeMainId={typeMainId}&typeSubId=0";
                var wiki = await GetSklandJsonAsync(credential, "/web/v1/wiki/item/catalog", query, cancellationToken).ConfigureAwait(false);
                if (wiki?["data"]?["catalog"] is JsonArray catalogs)
                {
                    foreach (var cat in catalogs)
                    {
                        if (cat?["typeSub"] is JsonArray subArr)
                        {
                            foreach (var sub in subArr)
                            {
                                CollectSklandWikiItems(sub?["items"] as JsonArray, typeMainId == 1 ? "干员" : "武器", map);
                            }
                        }
                    }
                }
                else if (wiki?["data"]?["list"] is JsonArray list)
                {
                    CollectSklandWikiItems(list, typeMainId == 1 ? "干员" : "武器", map);
                }
            }
            catch
            {
            }
        }

        return [.. map.Values];
    }

    private static void CollectSklandWikiItems(JsonArray? items, string itemType, Dictionary<string, EndfieldGachaInfo> map)
    {
        if (items is null)
        {
            return;
        }
        foreach (var node in items)
        {
            string? name = node?["name"]?.GetValue<string>() ?? node?["brief"]?["name"]?.GetValue<string>();
            string? cover = node?["brief"]?["cover"]?.GetValue<string>()
                ?? node?["iconUrl"]?.GetValue<string>()
                ?? node?["cover"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(cover))
            {
                continue;
            }
            string key = $"skland_name:{name.Trim()}";
            if (!map.ContainsKey(key))
            {
                map[key] = new EndfieldGachaInfo
                {
                    Id = key,
                    Name = name.Trim(),
                    ItemType = itemType,
                    Rarity = ParseRarity(node?["rarity"]),
                    Icon = cover.Trim(),
                    Source = "skland",
                };
            }
        }
    }

    private static int ParseRarity(JsonNode? node)
    {
        if (node is null)
        {
            return 0;
        }
        if (node is JsonValue v && v.TryGetValue<int>(out int num))
        {
            return num;
        }
        string? raw = node["key"]?.ToString() ?? node["value"]?.ToString() ?? node.ToString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return 0;
        }
        if (raw.Contains('6')) return 6;
        if (raw.Contains('5')) return 5;
        if (raw.Contains('4')) return 4;
        return 0;
    }

    private static void ParseCommunityPools(JsonNode? poolsNode, string gachaType, List<EndfieldPoolInfo> output)
    {
        if (poolsNode is not JsonArray arr)
        {
            return;
        }
        foreach (var node in arr)
        {
            string? poolId = node?["id"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(poolId))
            {
                continue;
            }
            string poolName = node?["poolName"]?["zh-cn"]?.GetValue<string>()
                ?? node?["poolName"]?["en-us"]?.GetValue<string>()
                ?? poolId;
            string poolType = node?["poolType"]?.GetValue<string>() ?? string.Empty;
            var upIds = new List<string>();
            if (node?["up6Ids"] is JsonArray upArr)
            {
                foreach (var item in upArr)
                {
                    string? id = item?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        upIds.Add(id.Trim());
                    }
                }
            }
            string? singleUp = node?["up6Id"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(singleUp) && !upIds.Contains(singleUp.Trim(), StringComparer.Ordinal))
            {
                upIds.Add(singleUp.Trim());
            }

            output.Add(new EndfieldPoolInfo
            {
                PoolId = poolId.Trim(),
                PoolGachaType = gachaType,
                PoolName = poolName.Trim(),
                PoolType = gachaType == EndfieldGachaPoolType.CategoryWeapon
                    ? EndfieldGachaPoolType.ResolveWeaponPoolType(poolId, poolType)
                    : poolType,
                Up6Ids = string.Join(',', upIds),
                VersionNum = node?["versionNum"]?.ToString()?.Trim() ?? string.Empty,
            });
        }
    }

    private async Task<JsonNode?> GetJsonNodeAsync(string url, CancellationToken cancellationToken)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
        using var rsp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        rsp.EnsureSuccessStatusCode();
        return await rsp.Content.ReadFromJsonAsync<JsonNode>(cancellationToken).ConfigureAwait(false);
    }

    private async Task<JsonNode?> GetSklandJsonAsync(EndfieldSklandCredential credential, string path, string query, CancellationToken cancellationToken)
    {
        string url = $"https://zonai.skland.com{path}{(string.IsNullOrWhiteSpace(query) ? string.Empty : "?" + query)}";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
        foreach (var kv in EndfieldAuthClient.BuildSklandHeaders(credential.Cred, credential.Token, path, query))
        {
            req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
        }
        using var rsp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        if (!rsp.IsSuccessStatusCode)
        {
            return null;
        }
        var root = await rsp.Content.ReadFromJsonAsync<JsonNode>(cancellationToken).ConfigureAwait(false);
        if ((root?["code"]?.GetValue<int>() ?? -1) != 0)
        {
            return null;
        }
        return root;
    }
}
