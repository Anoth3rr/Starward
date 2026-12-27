using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Starward.Core.Gacha.Wuwa;

/// <summary>
/// 鸣潮共鸣者与武器图标数据提供者（直接对接库街区官方 Wiki 开放目录接口）。
/// </summary>
public class WuwaGachaInfoProvider
{
    private const string KuroWikiCatalogueUrl = "https://api.kurobbs.com/wiki/core/catalogue/item/getPage";
    private const int CatalogueResonators = 1105;
    private const int CatalogueWeapons = 1106;
    private const string DefaultUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private readonly HttpClient _httpClient;

    public WuwaGachaInfoProvider(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
            Timeout = TimeSpan.FromSeconds(15),
        };
    }

    public async Task<List<WuwaGachaInfo>> FetchKuroWikiIconsAsync(CancellationToken cancellationToken = default)
    {
        var result = new List<WuwaGachaInfo>();
        var resonatorTask = FetchCatalogueAsync(CatalogueResonators, "角色", cancellationToken);
        var weaponTask = FetchCatalogueAsync(CatalogueWeapons, "武器", cancellationToken);
        await Task.WhenAll(resonatorTask, weaponTask).ConfigureAwait(false);
        result.AddRange(resonatorTask.Result);
        result.AddRange(weaponTask.Result);
        return result;
    }

    private async Task<List<WuwaGachaInfo>> FetchCatalogueAsync(int catalogueId, string itemType, CancellationToken cancellationToken)
    {
        var items = new List<WuwaGachaInfo>();
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, KuroWikiCatalogueUrl)
            {
                Content = new FormUrlEncodedContent(
                [
                    new KeyValuePair<string, string>("catalogueId", catalogueId.ToString()),
                    new KeyValuePair<string, string>("page", "1"),
                    new KeyValuePair<string, string>("limit", "1000"),
                ]),
            };
            req.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
            req.Headers.TryAddWithoutValidation("wiki_type", "9");
            req.Headers.TryAddWithoutValidation("source", "h5");

            using var rsp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (!rsp.IsSuccessStatusCode)
            {
                return items;
            }

            using var stream = await rsp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;
            if (!root.TryGetProperty("code", out var codeEl) || codeEl.GetInt32() != 200)
            {
                return items;
            }

            if (!root.TryGetProperty("data", out var data)
                || !data.TryGetProperty("results", out var results)
                || !results.TryGetProperty("records", out var records)
                || records.ValueKind != JsonValueKind.Array)
            {
                return items;
            }

            foreach (var rec in records.EnumerateArray())
            {
                string? name = rec.TryGetProperty("name", out var nameEl) ? nameEl.GetString()?.Trim() : null;
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }
                string? icon = null;
                int rarity = 4;
                if (rec.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Object)
                {
                    if (content.TryGetProperty("contentUrl", out var urlEl))
                    {
                        icon = urlEl.GetString()?.Trim();
                    }
                    if (content.TryGetProperty("star", out var starEl))
                    {
                        string? starStr = starEl.ValueKind == JsonValueKind.Number
                            ? starEl.GetRawText()
                            : starEl.GetString();
                        if (int.TryParse(starStr, out int parsedStar) && parsedStar is >= 3 and <= 5)
                        {
                            rarity = parsedStar;
                        }
                    }
                }
                if (string.IsNullOrWhiteSpace(icon))
                {
                    continue;
                }
                items.Add(new WuwaGachaInfo
                {
                    Name = name,
                    ItemType = itemType,
                    Rarity = rarity,
                    Icon = icon,
                });
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
        }
        return items;
    }
}
