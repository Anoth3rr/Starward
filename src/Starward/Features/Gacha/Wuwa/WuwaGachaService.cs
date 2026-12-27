using Dapper;
using Microsoft.Extensions.Logging;
using MiniExcelLibs;
using Starward.Core.Gacha.Wuwa;
using Starward.Features.Database;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.Gacha.Wuwa;

internal class WuwaGachaService
{
    private readonly ILogger<WuwaGachaService> _logger;
    private readonly WuwaGachaClient _client;
    private readonly WuwaGachaInfoProvider _infoProvider;

    public WuwaGachaService(
        ILogger<WuwaGachaService> logger,
        WuwaGachaClient client,
        WuwaGachaInfoProvider infoProvider)
    {
        _logger = logger;
        _client = client;
        _infoProvider = infoProvider;
    }

    public List<WuwaGachaAccount> GetAccounts()
    {
        using var dapper = DatabaseService.CreateConnection();
        var accounts = dapper.Query<WuwaGachaAccount>("SELECT * FROM WuwaGachaAccount ORDER BY UpdateTime DESC;").ToList();
        var uidSet = accounts.Select(x => x.Uid).ToHashSet(StringComparer.Ordinal);
        var itemUids = dapper.Query<string>("SELECT DISTINCT Uid FROM WuwaGachaItem;").ToList();
        foreach (string uid in itemUids)
        {
            if (!string.IsNullOrWhiteSpace(uid) && uidSet.Add(uid))
            {
                accounts.Add(new WuwaGachaAccount
                {
                    Uid = uid,
                    ServerId = string.Empty,
                    UpdateTime = DateTime.Now,
                });
            }
        }
        return accounts;
    }

    public WuwaGachaAccount? GetAccount(string uid)
    {
        using var dapper = DatabaseService.CreateConnection();
        return dapper.QueryFirstOrDefault<WuwaGachaAccount>("SELECT * FROM WuwaGachaAccount WHERE Uid = @uid LIMIT 1;", new { uid });
    }

    public void UpsertAccount(WuwaGachaAccount account)
    {
        using var dapper = DatabaseService.CreateConnection();
        dapper.Execute("""
            INSERT OR REPLACE INTO WuwaGachaAccount (Uid, ServerId, CardPoolId, CachedUrl, UpdateTime)
            VALUES (@Uid, @ServerId, @CardPoolId, @CachedUrl, @UpdateTime);
            """, account);
    }

    public int DeleteAccount(string uid)
    {
        using var dapper = DatabaseService.CreateConnection();
        using var tx = dapper.BeginTransaction();
        int count = dapper.Execute("DELETE FROM WuwaGachaItem WHERE Uid = @uid;", new { uid }, tx);
        dapper.Execute("DELETE FROM WuwaGachaAccount WHERE Uid = @uid;", new { uid }, tx);
        tx.Commit();
        return count;
    }

    #region Sync & Merge

    /// <summary>
    /// 从游戏日志中依次尝试所有候选唤取链接并执行同步。
    /// </summary>
    public async Task<(string Uid, int FetchedCount, int AddedCount)> SyncFromGameLogsAsync(
        string? installPath,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var candidates = WuwaGachaClient.FindGachaUrlsFromGameLogs(installPath);
        if (candidates.Count == 0)
        {
            throw new FileNotFoundException("未在游戏日志（KRSDKWebView\\debug.log 或 Client.log）中找到唤取记录链接。请先在游戏内打开一次唤取记录页面后再重试。");
        }

        Exception? lastError = null;
        foreach (string url in candidates)
        {
            try
            {
                return await SyncByUrlAsync(url, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        throw new WuwaApiException(-1, $"本地日志中的唤取链接已过期，请在游戏中重新打开一次唤取记录页面后再重试。({lastError?.Message})");
    }

    /// <summary>
    /// 使用指定唤取 URL 拉取全部支持卡池（自动跳过 5/6/7/8/9 一次性新手池）并增量去重入库。
    /// </summary>
    public async Task<(string Uid, int FetchedCount, int AddedCount)> SyncByUrlAsync(
        string url,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var urlParams = WuwaGachaClient.ParseGachaUrl(url);
        string uid = urlParams.PlayerId;

        int totalFetched = 0;
        int totalAdded = 0;

        for (int i = 0; i < WuwaGachaPoolType.SupportedPoolTypes.Count; i++)
        {
            int poolType = WuwaGachaPoolType.SupportedPoolTypes[i];
            string poolName = WuwaGachaPoolType.GetDisplayName(poolType);
            progress?.Report($"正在获取「{poolName}」({i + 1}/{WuwaGachaPoolType.SupportedPoolTypes.Count})...");

            if (i > 0)
            {
                await Task.Delay(Random.Shared.Next(200, 350), cancellationToken).ConfigureAwait(false);
            }

            var records = await _client.QueryRecordsAsync(urlParams, poolType, cancellationToken).ConfigureAwait(false);
            totalFetched += records.Count;
            if (records.Count > 0)
            {
                int added = MergeAndInsertPoolRecords(uid, poolType, records, urlParams.LanguageCode);
                totalAdded += added;
            }
        }

        UpsertAccount(new WuwaGachaAccount
        {
            Uid = uid,
            ServerId = urlParams.ServerId,
            CardPoolId = urlParams.CardPoolId,
            CachedUrl = urlParams.RawUrl,
            UpdateTime = DateTime.Now,
        });

        progress?.Report($"获取 {totalFetched} 条唤取记录，新增 {totalAdded} 条记录");
        return (uid, totalFetched, totalAdded);
    }

    /// <summary>
    /// 将接口返回的某卡池记录（倒序、无唯一 ID）转为时间正序并与本地历史做后缀重叠去重合并。
    /// </summary>
    private int MergeAndInsertPoolRecords(string uid, int cardPoolType, List<WuwaGachaRecordDto> rawNewestFirst, string lang)
    {
        // 接口返回为最新在前，反转后即为真实抽卡时间正序（十连内顺序稳定）
        var incoming = rawNewestFirst
            .AsEnumerable()
            .Reverse()
            .Select(dto => ToGachaItem(uid, cardPoolType, dto, lang))
            .ToList();

        if (incoming.Count == 0)
        {
            return 0;
        }

        using var dapper = DatabaseService.CreateConnection();
        var existing = dapper.Query<WuwaGachaItem>(
            "SELECT * FROM WuwaGachaItem WHERE Uid = @uid AND CardPoolType = @cardPoolType ORDER BY Id;",
            new { uid, cardPoolType }).ToList();

        List<WuwaGachaItem> toInsert;
        long nextId;

        if (existing.Count == 0)
        {
            toInsert = incoming;
            nextId = 1;
        }
        else
        {
            nextId = existing[^1].Id + 1;
            int appendStartIndex = FindAppendStartIndex(existing, incoming);
            if (appendStartIndex >= incoming.Count)
            {
                return 0;
            }
            toInsert = incoming.GetRange(appendStartIndex, incoming.Count - appendStartIndex);
        }

        foreach (var item in toInsert)
        {
            item.Id = nextId++;
        }

        using var tx = dapper.BeginTransaction();
        dapper.Execute("""
            INSERT OR REPLACE INTO WuwaGachaItem
                (Uid, CardPoolType, Id, ResourceId, Name, ResourceType, QualityLevel, Count, Time, Lang)
            VALUES
                (@Uid, @CardPoolType, @Id, @ResourceId, @Name, @ResourceType, @QualityLevel, @Count, @Time, @Lang);
            """, toInsert, tx);
        tx.Commit();

        return toInsert.Count;
    }

    /// <summary>
    /// 在 incoming（正序）中定位 existing 尾部的最长重叠段，返回需要追加的新记录起始索引。
    /// </summary>
    private static int FindAppendStartIndex(List<WuwaGachaItem> existing, List<WuwaGachaItem> incoming)
    {
        int maxSuffix = Math.Min(existing.Count, Math.Min(incoming.Count, 30));
        for (int len = maxSuffix; len >= 1; len--)
        {
            // 从后往前寻找与 existing 末尾 len 条完全一致的区间
            for (int start = incoming.Count - len; start >= 0; start--)
            {
                bool match = true;
                for (int k = 0; k < len; k++)
                {
                    if (!IsSamePull(existing[existing.Count - len + k], incoming[start + k]))
                    {
                        match = false;
                        break;
                    }
                }
                if (match)
                {
                    return start + len;
                }
            }
        }

        // 若无重叠（如间隔超过 6 个月），仅追加严格晚于本地最新时间的记录
        DateTime lastTime = existing[^1].Time;
        int idx = incoming.FindIndex(x => x.Time > lastTime);
        return idx < 0 ? incoming.Count : idx;
    }

    private static bool IsSamePull(WuwaGachaItem a, WuwaGachaItem b)
    {
        return a.Time == b.Time
            && a.ResourceId == b.ResourceId
            && a.QualityLevel == b.QualityLevel
            && string.Equals(a.Name, b.Name, StringComparison.Ordinal);
    }

    private static WuwaGachaItem ToGachaItem(string uid, int cardPoolType, WuwaGachaRecordDto dto, string lang)
    {
        if (!DateTime.TryParseExact(dto.Time, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedTime))
        {
            DateTime.TryParse(dto.Time, out parsedTime);
        }
        return new WuwaGachaItem
        {
            Uid = uid,
            CardPoolType = cardPoolType,
            ResourceId = dto.ResourceId,
            Name = dto.Name?.Trim() ?? string.Empty,
            ResourceType = dto.ResourceType?.Trim() ?? string.Empty,
            QualityLevel = dto.QualityLevel,
            Count = dto.Count > 0 ? dto.Count : 1,
            Time = parsedTime == default ? DateTime.Now : parsedTime,
            Lang = lang,
        };
    }

    #endregion

    #region KuroBBS Wiki Icons

    public async Task<int> RefreshWikiIconsAsync(CancellationToken cancellationToken = default)
    {
        var items = await _infoProvider.FetchKuroWikiIconsAsync(cancellationToken).ConfigureAwait(false);
        if (items.Count == 0)
        {
            return 0;
        }
        using var dapper = DatabaseService.CreateConnection();
        using var tx = dapper.BeginTransaction();
        dapper.Execute("""
            INSERT OR REPLACE INTO WuwaGachaInfo (Name, ItemType, Rarity, Icon)
            VALUES (@Name, @ItemType, @Rarity, @Icon);
            """, items, tx);
        tx.Commit();
        return items.Count;
    }

    #endregion

    #region Statistics & Pity Calculation

    public (List<WuwaGachaCardStats> Cards, List<WuwaGachaItemEx> ItemStats) GetGachaStats(string uid)
    {
        using var dapper = DatabaseService.CreateConnection();
        var rawItems = dapper.Query<WuwaGachaItemEx>(
            "SELECT * FROM WuwaGachaItem WHERE Uid = @uid ORDER BY CardPoolType, Id;",
            new { uid }).ToList();

        // 严格过滤掉一次性新手池（5/6/7/8/9）
        var items = rawItems.Where(x => !WuwaGachaPoolType.IsSkippedNovicePool(x.CardPoolType)).ToList();
        if (items.Count == 0)
        {
            return ([], []);
        }

        // 绑定库街区 Wiki 图标（优先按 (Name, ItemType) 匹配，其次按 Name 匹配）
        var infos = dapper.Query<WuwaGachaInfo>("SELECT * FROM WuwaGachaInfo;").ToList();
        var iconByNameType = new Dictionary<(string Name, string Type), string>();
        var iconByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in infos)
        {
            if (string.IsNullOrWhiteSpace(info.Icon) || string.IsNullOrWhiteSpace(info.Name))
            {
                continue;
            }
            iconByNameType[(info.Name.Trim(), info.ItemType.Trim())] = info.Icon;
            iconByName.TryAdd(info.Name.Trim(), info.Icon);
        }

        foreach (var item in items)
        {
            string normalizedType = item.ResourceType.Contains("武器", StringComparison.OrdinalIgnoreCase)
                || item.ResourceType.Contains("Weapon", StringComparison.OrdinalIgnoreCase)
                ? "武器"
                : "角色";
            if (iconByNameType.TryGetValue((item.Name, normalizedType), out string? icon)
                || iconByName.TryGetValue(item.Name, out icon))
            {
                item.Icon = icon;
            }
        }

        var cards = new List<WuwaGachaCardStats>();
        foreach (int poolType in WuwaGachaPoolType.SupportedPoolTypes)
        {
            var group = items.Where(x => x.CardPoolType == poolType).ToList();
            if (group.Count == 0)
            {
                continue;
            }
            cards.Add(BuildPoolCard(poolType, group));
        }

        var itemStats = items
            .GroupBy(x => x.ResourceId > 0 ? $"{x.ResourceId}" : $"{x.ResourceType}:{x.Name}", StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var first = g.First();
                return new WuwaGachaItemEx
                {
                    Uid = first.Uid,
                    CardPoolType = first.CardPoolType,
                    Id = first.Id,
                    ResourceId = first.ResourceId,
                    Name = first.Name,
                    ResourceType = first.ResourceType,
                    QualityLevel = first.QualityLevel,
                    Icon = first.Icon,
                    Time = g.Max(x => x.Time),
                    ItemCount = g.Count(),
                };
            })
            .OrderByDescending(x => x.QualityLevel)
            .ThenByDescending(x => x.ItemCount)
            .ThenByDescending(x => x.Time)
            .ToList();

        return (cards, itemStats);
    }

    private static WuwaGachaCardStats BuildPoolCard(int cardPoolType, List<WuwaGachaItemEx> list)
    {
        int hardPity = WuwaGachaPoolType.GetHardPity(cardPoolType);
        int softPity = WuwaGachaPoolType.GetSoftPity(cardPoolType);
        bool hasFiftyFifty = WuwaGachaPoolType.HasFiftyFiftyPity(cardPoolType);
        bool isGuaranteedWeapon = WuwaGachaPoolType.IsGuaranteedWeaponPool(cardPoolType);

        int pity5 = 0;
        int pity4 = 0;
        int index = 0;
        bool nextGuaranteedUp = false;

        foreach (var item in list)
        {
            item.Index = ++index;
            item.SoftPity = softPity;
            item.HardPity = hardPity;
            pity5++;
            pity4++;

            if (item.QualityLevel == 5)
            {
                item.Pity = pity5;
                if (hasFiftyFifty)
                {
                    item.HasUpItem = true;
                    bool isOffBanner = WuwaGachaPoolType.IsStandardFiveStarResonator(item.ResourceId, item.Name);
                    item.IsUp = !isOffBanner;
                    nextGuaranteedUp = isOffBanner;
                }
                else if (isGuaranteedWeapon)
                {
                    item.HasUpItem = true;
                    item.IsUp = true;
                }
                pity5 = 0;
                pity4 = 0;
            }
            else if (item.QualityLevel == 4)
            {
                item.Pity = pity4;
                pity4 = 0;
            }
        }

        int count5 = list.Count(x => x.QualityLevel == 5);
        int count5Up = hasFiftyFifty
            ? list.Count(x => x.QualityLevel == 5 && x.IsUp)
            : 0;
        int count4 = list.Count(x => x.QualityLevel == 4);
        int count3 = list.Count(x => x.QualityLevel <= 3);

        var stats = new WuwaGachaCardStats
        {
            CardPoolType = cardPoolType,
            CardPoolTypeText = WuwaGachaPoolType.GetDisplayName(cardPoolType),
            Count = list.Count,
            Pity_5 = pity5,
            Pity_4 = pity4,
            StartTime = list[0].Time,
            EndTime = list[^1].Time,
            Count_5 = count5,
            Count_5_Up = count5Up,
            Count_4 = count4,
            Count_3 = count3,
            Ratio_5 = (double)count5 / list.Count,
            Ratio_4 = (double)count4 / list.Count,
            Ratio_3 = (double)count3 / list.Count,
            Average_5 = count5 > 0 ? (double)(list.Count - pity5) / count5 : 0,
            Average_5_Up = count5Up > 0 ? (double)(list.Count - pity5) / count5Up : 0,
            List_5 = list.Where(x => x.QualityLevel == 5).Reverse().ToList(),
            List_4 = list.Where(x => x.QualityLevel == 4).Reverse().ToList(),
        };

        stats.PityMeters.Add(new WuwaPityMeter
        {
            Label = hasFiftyFifty
                ? (nextGuaranteedUp ? "5★ 保底（大保底必 UP）" : "5★ 保底（小保底 50%）")
                : (isGuaranteedWeapon ? "5★ 保底（100% 不歪）" : "5★ 保底"),
            ValueText = $"{pity5} / {hardPity}",
            Progress = Math.Clamp(pity5 / (double)hardPity, 0, 1),
            IsWarning = pity5 >= softPity,
            IsGuaranteed = nextGuaranteedUp,
        });

        stats.GuaranteeBadgeText = hasFiftyFifty
            ? (nextGuaranteedUp ? "大保底状态：下次出金必为当期 UP" : "小保底状态：50% 概率当期 UP（66 抽起软保底）")
            : (isGuaranteedWeapon ? "武器定向 100% 不歪（66 抽起软保底）" : "常驻保底（66 抽起软保底）");

        stats.List_5.Insert(0, new WuwaGachaItemEx
        {
            Name = Lang.GachaStatsCard_Pity,
            Pity = pity5,
            SoftPity = softPity,
            HardPity = hardPity,
            Time = list[^1].Time,
            HasUpItem = hasFiftyFifty || isGuaranteedWeapon,
            IsPityPlaceholder = true,
        });

        stats.List_4.Insert(0, new WuwaGachaItemEx
        {
            Name = Lang.GachaStatsCard_Pity,
            Pity = pity4,
            SoftPity = 8,
            HardPity = 10,
            Time = list[^1].Time,
            IsPityPlaceholder = true,
        });

        return stats;
    }

    #endregion

    #region Import & Export

    public async Task ExportGachaLogAsync(string uid, string file, string format)
    {
        using var dapper = DatabaseService.CreateConnection();
        var list = dapper.Query<WuwaGachaItem>(
            "SELECT * FROM WuwaGachaItem WHERE Uid = @uid ORDER BY CardPoolType, Id;",
            new { uid }).ToList();
        var account = GetAccount(uid);

        if (string.Equals(format, "excel", StringComparison.OrdinalIgnoreCase))
        {
            var rows = list.Select(x => new
            {
                时间 = x.Time.ToString("yyyy-MM-dd HH:mm:ss"),
                名称 = x.Name,
                类别 = x.ResourceType,
                星级 = x.QualityLevel,
                卡池类型 = WuwaGachaPoolType.GetDisplayName(x.CardPoolType),
                卡池编号 = x.CardPoolType,
                物品ID = x.ResourceId,
                序号 = x.Id,
            }).ToList();
            await MiniExcel.SaveAsAsync(file, rows, overwriteFile: true).ConfigureAwait(false);
        }
        else
        {
            var payload = new WuwaExportFile
            {
                Info = new WuwaExportInfo
                {
                    Uid = uid,
                    ServerId = account?.ServerId ?? string.Empty,
                    ExportTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    ExportApp = "Starward",
                    ExportAppVersion = AppConfig.AppVersion ?? string.Empty,
                },
                List = list,
            };
            using var fs = File.Create(file);
            await JsonSerializer.SerializeAsync(fs, payload, AppConfig.JsonSerializerOptions).ConfigureAwait(false);
        }
    }

    public (string Uid, int Count) ImportGachaLog(string file)
    {
        string json = File.ReadAllText(file);
        var payload = JsonSerializer.Deserialize<WuwaExportFile>(json, AppConfig.JsonSerializerOptions);
        if (payload?.List is null || payload.List.Count == 0)
        {
            throw new InvalidDataException("导入文件中未包含有效的鸣潮唤取记录。");
        }
        string uid = payload.Info?.Uid ?? payload.List.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.Uid))?.Uid ?? string.Empty;
        if (string.IsNullOrWhiteSpace(uid))
        {
            throw new InvalidDataException("导入文件中缺少账号 Uid。");
        }

        var validItems = payload.List.Where(x => !WuwaGachaPoolType.IsSkippedNovicePool(x.CardPoolType)).ToList();
        foreach (var item in validItems)
        {
            if (string.IsNullOrWhiteSpace(item.Uid))
            {
                item.Uid = uid;
            }
        }

        using var dapper = DatabaseService.CreateConnection();
        using var tx = dapper.BeginTransaction();
        int count = dapper.Execute("""
            INSERT OR REPLACE INTO WuwaGachaItem
                (Uid, CardPoolType, Id, ResourceId, Name, ResourceType, QualityLevel, Count, Time, Lang)
            VALUES
                (@Uid, @CardPoolType, @Id, @ResourceId, @Name, @ResourceType, @QualityLevel, @Count, @Time, @Lang);
            """, validItems, tx);
        tx.Commit();

        UpsertAccount(new WuwaGachaAccount
        {
            Uid = uid,
            ServerId = payload.Info?.ServerId ?? GetAccount(uid)?.ServerId ?? string.Empty,
            CardPoolId = GetAccount(uid)?.CardPoolId ?? string.Empty,
            CachedUrl = GetAccount(uid)?.CachedUrl ?? string.Empty,
            UpdateTime = DateTime.Now,
        });
        return (uid, count);
    }

    private sealed class WuwaExportFile
    {
        public WuwaExportInfo? Info { get; set; }

        public List<WuwaGachaItem> List { get; set; } = [];
    }

    private sealed class WuwaExportInfo
    {
        public string Uid { get; set; } = string.Empty;

        public string ServerId { get; set; } = string.Empty;

        public string ExportTime { get; set; } = string.Empty;

        public string ExportApp { get; set; } = "Starward";

        public string ExportAppVersion { get; set; } = string.Empty;
    }

    #endregion
}
