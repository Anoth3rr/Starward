using Dapper;
using Microsoft.Extensions.Logging;
using MiniExcelLibs;
using Starward.Core.Gacha.SilverPalace;
using Starward.Features.Database;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.Gacha.SilverPalace;

internal class SilverPalaceGachaService
{
    private readonly ILogger<SilverPalaceGachaService> _logger;
    private readonly SilverPalaceGachaClient _client;
    private readonly SilverPalaceIconProvider _iconProvider;

    public SilverPalaceGachaService(
        ILogger<SilverPalaceGachaService> logger,
        SilverPalaceGachaClient client,
        SilverPalaceIconProvider iconProvider)
    {
        _logger = logger;
        _client = client;
        _iconProvider = iconProvider;
    }

    public List<SilverPalaceGachaAccount> GetAccounts()
    {
        using var dapper = DatabaseService.CreateConnection();
        var accounts = dapper.Query<SilverPalaceGachaAccount>("SELECT * FROM SilverPalaceGachaAccount ORDER BY LastSyncTime DESC;").ToList();
        var uidSet = accounts.Select(x => x.Uid).ToHashSet(StringComparer.Ordinal);
        var itemUids = dapper.Query<string>("SELECT DISTINCT Uid FROM SilverPalaceGachaItem;").ToList();
        foreach (string uid in itemUids)
        {
            if (!string.IsNullOrWhiteSpace(uid) && uidSet.Add(uid))
            {
                accounts.Add(new SilverPalaceGachaAccount
                {
                    Uid = uid,
                    ServerId = string.Empty,
                    Nickname = string.Empty,
                    LastSyncTime = DateTime.Now,
                });
            }
        }
        return accounts;
    }

    public SilverPalaceGachaAccount? GetAccount(string uid)
    {
        using var dapper = DatabaseService.CreateConnection();
        return dapper.QueryFirstOrDefault<SilverPalaceGachaAccount>(
            "SELECT * FROM SilverPalaceGachaAccount WHERE Uid = @uid LIMIT 1;",
            new { uid });
    }

    public void UpsertAccount(SilverPalaceGachaAccount account)
    {
        using var dapper = DatabaseService.CreateConnection();
        dapper.Execute("""
            INSERT OR REPLACE INTO SilverPalaceGachaAccount (Uid, ServerId, Nickname, LastSyncTime)
            VALUES (@Uid, @ServerId, @Nickname, @LastSyncTime);
            """, account);
    }

    public int DeleteAccount(string uid)
    {
        using var dapper = DatabaseService.CreateConnection();
        using var tx = dapper.BeginTransaction();
        int count = dapper.Execute("DELETE FROM SilverPalaceGachaItem WHERE Uid = @uid;", new { uid }, tx);
        dapper.Execute("DELETE FROM SilverPalaceGachaAccount WHERE Uid = @uid;", new { uid }, tx);
        tx.Commit();
        return count;
    }

    #region Sync & Merge

    /// <summary>
    /// 只读加载本机 HeSDK 登录态并依次同步全部支持卡池（跳过 4001 首演剧目新手池）。
    /// </summary>
    public async Task<(string Uid, int FetchedCount, int AddedCount)> SyncFromLocalSessionAsync(
        string? configuredInstallPath,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        progress?.Report("正在读取本地 HeSDK 登录会话...");
        var session = SilverPalaceAuthClient.LoadLocalSession(configuredInstallPath);

        int totalFetched = 0;
        int totalAdded = 0;
        int poolTotal = SilverPalaceGachaPoolType.SupportedPoolIds.Count;

        for (int i = 0; i < poolTotal; i++)
        {
            string poolId = SilverPalaceGachaPoolType.SupportedPoolIds[i];
            string poolName = SilverPalaceGachaPoolType.GetDisplayName(poolId);
            progress?.Report($"正在获取「{poolName}」({i + 1}/{poolTotal})...");

            if (i > 0)
            {
                await Task.Delay(Random.Shared.Next(500, 800), cancellationToken).ConfigureAwait(false);
            }

            var pageProgress = new Progress<int>(page =>
                progress?.Report($"正在获取「{poolName}」({i + 1}/{poolTotal}) 第 {page} 页..."));

            var records = await _client.FetchPoolAsync(session, poolId, pageProgress, cancellationToken).ConfigureAwait(false);
            totalFetched += records.Count;
            if (records.Count > 0)
            {
                int added = MergeAndInsertPoolRecords(session.RoleId, session.ServerId, poolId, records);
                totalAdded += added;
            }
        }

        UpsertAccount(new SilverPalaceGachaAccount
        {
            Uid = session.RoleId,
            ServerId = session.ServerId,
            Nickname = session.Nickname,
            LastSyncTime = DateTime.Now,
        });

        progress?.Report($"获取 {totalFetched} 条破幕记录，新增 {totalAdded} 条记录");
        return (session.RoleId, totalFetched, totalAdded);
    }

    /// <summary>
    /// 将接口返回的某卡池记录（倒序、无唯一 ID）转为时间正序并与本地历史做后缀重叠去重合并。
    /// </summary>
    private int MergeAndInsertPoolRecords(
        string uid,
        string serverId,
        string poolId,
        List<SilverPalaceGachaRecordDto> rawNewestFirst)
    {
        // 接口返回为最新在前，先标记同秒顺位再反转为时间正序
        var newestFirstItems = new List<SilverPalaceGachaItem>(rawNewestFirst.Count);
        int sameSecondOrder = 0;
        DateTime? prevTime = null;
        foreach (var dto in rawNewestFirst)
        {
            var item = ToGachaItem(uid, serverId, poolId, dto);
            if (prevTime.HasValue && item.Time == prevTime.Value)
            {
                sameSecondOrder++;
            }
            else
            {
                sameSecondOrder = 0;
                prevTime = item.Time;
            }
            item.PullOrder = sameSecondOrder;
            newestFirstItems.Add(item);
        }

        newestFirstItems.Reverse();
        var incoming = newestFirstItems;
        if (incoming.Count == 0)
        {
            return 0;
        }

        using var dapper = DatabaseService.CreateConnection();
        var existing = dapper.Query<SilverPalaceGachaItem>(
            "SELECT * FROM SilverPalaceGachaItem WHERE Uid = @uid AND PoolId = @poolId ORDER BY Id;",
            new { uid, poolId }).ToList();

        List<SilverPalaceGachaItem> toInsert;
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
            INSERT OR REPLACE INTO SilverPalaceGachaItem
                (Uid, PoolId, Id, ServerId, PoolName, ItemName, ItemType, Level, Rarity, IsUp, Time, PullOrder)
            VALUES
                (@Uid, @PoolId, @Id, @ServerId, @PoolName, @ItemName, @ItemType, @Level, @Rarity, @IsUp, @Time, @PullOrder);
            """, toInsert, tx);
        tx.Commit();

        return toInsert.Count;
    }

    private static int FindAppendStartIndex(List<SilverPalaceGachaItem> existing, List<SilverPalaceGachaItem> incoming)
    {
        int maxSuffix = Math.Min(existing.Count, Math.Min(incoming.Count, 40));
        for (int len = maxSuffix; len >= 1; len--)
        {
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

        DateTime lastTime = existing[^1].Time;
        int idx = incoming.FindIndex(x => x.Time > lastTime);
        return idx < 0 ? incoming.Count : idx;
    }

    private static bool IsSamePull(SilverPalaceGachaItem a, SilverPalaceGachaItem b)
    {
        return a.Time == b.Time
            && a.Level == b.Level
            && a.Rarity == b.Rarity
            && string.Equals(a.ItemName, b.ItemName, StringComparison.Ordinal)
            && string.Equals(a.ItemType, b.ItemType, StringComparison.Ordinal);
    }

    private static SilverPalaceGachaItem ToGachaItem(string uid, string serverId, string poolId, SilverPalaceGachaRecordDto dto)
    {
        if (!DateTime.TryParseExact(dto.Date, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedTime))
        {
            DateTime.TryParse(dto.Date, out parsedTime);
        }
        return new SilverPalaceGachaItem
        {
            Uid = uid,
            ServerId = serverId,
            PoolId = poolId,
            PoolName = string.IsNullOrWhiteSpace(dto.PoolTypeName) ? SilverPalaceGachaPoolType.GetDisplayName(poolId) : dto.PoolTypeName.Trim(),
            ItemName = dto.ItemName?.Trim() ?? string.Empty,
            ItemType = dto.ItemTypeName?.Trim() ?? string.Empty,
            Level = dto.Level,
            Rarity = SilverPalaceGachaPoolType.LevelToRarity(dto.Level),
            IsUp = SilverPalaceGachaPoolType.LevelIsUp(dto.Level),
            Time = parsedTime == default ? DateTime.Now : parsedTime,
        };
    }

    #endregion

    #region Icons

    public void EnsureBuiltinIcons()
    {
        using var dapper = DatabaseService.CreateConnection();
        int existingCount = dapper.QueryFirstOrDefault<int>("SELECT COUNT(1) FROM SilverPalaceGachaInfo;");
        if (existingCount > 0)
        {
            return;
        }
        var builtin = SilverPalaceIconProvider.GetBuiltinIcons();
        using var tx = dapper.BeginTransaction();
        dapper.Execute("""
            INSERT OR REPLACE INTO SilverPalaceGachaInfo (ItemName, ItemType, Rarity, IconUrl)
            VALUES (@ItemName, @ItemType, @Rarity, @IconUrl);
            """, builtin, tx);
        tx.Commit();
    }

    public async Task<int> RefreshIconsAsync(CancellationToken cancellationToken = default)
    {
        var items = await _iconProvider.FetchIconsAsync(cancellationToken).ConfigureAwait(false);
        if (items.Count == 0)
        {
            return 0;
        }
        using var dapper = DatabaseService.CreateConnection();
        using var tx = dapper.BeginTransaction();
        dapper.Execute("""
            INSERT OR REPLACE INTO SilverPalaceGachaInfo (ItemName, ItemType, Rarity, IconUrl)
            VALUES (@ItemName, @ItemType, @Rarity, @IconUrl);
            """, items, tx);
        tx.Commit();
        return items.Count;
    }

    #endregion

    #region Statistics & Pity Calculation

    public (List<SilverPalaceGachaCardStats> Cards, List<SilverPalaceGachaItemEx> ItemStats) GetGachaStats(string uid)
    {
        EnsureBuiltinIcons();

        using var dapper = DatabaseService.CreateConnection();
        var rawItems = dapper.Query<SilverPalaceGachaItemEx>(
            "SELECT * FROM SilverPalaceGachaItem WHERE Uid = @uid ORDER BY PoolId, Id;",
            new { uid }).ToList();

        // 严格跳过一次性新手池 4001
        var items = rawItems.Where(x => !SilverPalaceGachaPoolType.IsSkippedNovicePool(x.PoolId)).ToList();
        if (items.Count == 0)
        {
            return ([], []);
        }

        // 绑定图标（优先按原始名匹配，其次繁转简后匹配）
        var infos = dapper.Query<SilverPalaceGachaInfo>("SELECT * FROM SilverPalaceGachaInfo;").ToList();
        var iconMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in infos)
        {
            if (!string.IsNullOrWhiteSpace(info.ItemName) && !string.IsNullOrWhiteSpace(info.IconUrl))
            {
                iconMap[info.ItemName.Trim()] = info.IconUrl;
            }
        }

        foreach (var item in items)
        {
            if (iconMap.TryGetValue(item.ItemName, out string? icon)
                || iconMap.TryGetValue(SilverPalaceIconProvider.ToSimplifiedChinese(item.ItemName), out icon))
            {
                item.Icon = icon;
            }
        }

        var cards = new List<SilverPalaceGachaCardStats>();
        foreach (string poolId in SilverPalaceGachaPoolType.SupportedPoolIds)
        {
            var group = items.Where(x => string.Equals(x.PoolId, poolId, StringComparison.Ordinal)).ToList();
            if (group.Count == 0)
            {
                continue;
            }
            cards.Add(BuildPoolCard(poolId, group));
        }

        var itemStats = items
            .GroupBy(x => $"{x.ItemType}:{x.ItemName}", StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var first = g.First();
                return new SilverPalaceGachaItemEx
                {
                    Uid = first.Uid,
                    PoolId = first.PoolId,
                    Id = first.Id,
                    ItemName = first.ItemName,
                    ItemType = first.ItemType,
                    Level = first.Level,
                    Rarity = first.Rarity,
                    IsUp = g.Any(x => x.IsUp),
                    Icon = first.Icon,
                    Time = g.Max(x => x.Time),
                    ItemCount = g.Count(),
                };
            })
            .OrderByDescending(x => x.Rarity)
            .ThenByDescending(x => x.ItemCount)
            .ThenByDescending(x => x.Time)
            .ToList();

        return (cards, itemStats);
    }

    private static SilverPalaceGachaCardStats BuildPoolCard(string poolId, List<SilverPalaceGachaItemEx> list)
    {
        int hardPity = SilverPalaceGachaPoolType.GetHardPity(poolId);
        int softPity = SilverPalaceGachaPoolType.GetSoftPity(poolId);
        bool isLimited = SilverPalaceGachaPoolType.IsLimitedPool(poolId);

        int pityAny5 = 0;
        int pityUp5 = 0;
        int pity4 = 0;
        int index = 0;

        foreach (var item in list)
        {
            item.Index = ++index;
            item.SoftPity = softPity;
            item.HardPity = hardPity;
            item.HasUpItem = isLimited;
            pityAny5++;
            if (isLimited)
            {
                pityUp5++;
            }
            pity4++;

            if (item.Rarity == 5)
            {
                item.Pity = pityAny5;
                if (isLimited)
                {
                    item.UpPity = pityUp5;
                    if (item.IsUp)
                    {
                        // 仅当期限定 5★（level=4）重置限定保底计数；中途歪常驻（level=3）不重置！
                        pityUp5 = 0;
                    }
                }
                pityAny5 = 0;
                pity4 = 0;
            }
            else if (item.Rarity == 4)
            {
                item.Pity = pity4;
                pity4 = 0;
            }
        }

        int count5 = list.Count(x => x.Rarity == 5);
        int count5Up = isLimited ? list.Count(x => x.Rarity == 5 && x.IsUp) : 0;
        int count4 = list.Count(x => x.Rarity == 4);
        int count3 = list.Count(x => x.Rarity <= 3);
        int currentMainPity = isLimited ? pityUp5 : pityAny5;
        int spentCrystals = list.Count * SilverPalaceGachaPoolType.CrystalsPerPull;

        var stats = new SilverPalaceGachaCardStats
        {
            PoolId = poolId,
            PoolName = SilverPalaceGachaPoolType.GetDisplayName(poolId),
            Count = list.Count,
            Pity_5_Up = pityUp5,
            Pity_5_Any = pityAny5,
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
            Average_5 = count5 > 0 ? (double)(list.Count - pityAny5) / count5 : 0,
            Average_5_Up = count5Up > 0 ? (double)(list.Count - pityUp5) / count5Up : 0,
            List_5 = list.Where(x => x.Rarity == 5).Reverse().ToList(),
            List_4 = list.Where(x => x.Rarity == 4).Reverse().ToList(),
        };

        if (isLimited)
        {
            stats.PityMeters.Add(new SilverPalacePityMeter
            {
                Label = "限定 UP 5★ 保底（歪不重置）",
                ValueText = $"{pityUp5} / {hardPity}",
                Progress = Math.Clamp(pityUp5 / (double)hardPity, 0, 1),
                IsWarning = pityUp5 >= softPity,
            });
            stats.GuaranteeBadgeText = $"距上次任意 5★：{pityAny5} 抽 · 消耗 {spentCrystals:N0} 反应结晶 · 66 抽起递增";
        }
        else
        {
            stats.PityMeters.Add(new SilverPalacePityMeter
            {
                Label = "5★ 保底",
                ValueText = $"{pityAny5} / {hardPity}",
                Progress = Math.Clamp(pityAny5 / (double)hardPity, 0, 1),
                IsWarning = pityAny5 >= softPity,
            });
            string softHint = poolId == SilverPalaceGachaPoolType.StandardCharacter ? " · 66 抽起递增" : "";
            stats.GuaranteeBadgeText = $"消耗 {spentCrystals:N0} 反应结晶{softHint}";
        }

        stats.List_5.Insert(0, new SilverPalaceGachaItemEx
        {
            ItemName = isLimited ? "限定保底进度" : Lang.GachaStatsCard_Pity,
            Pity = currentMainPity,
            UpPity = pityUp5,
            AnyPity = pityAny5,
            SoftPity = softPity,
            HardPity = hardPity,
            Time = list[^1].Time,
            HasUpItem = isLimited,
            IsPityPlaceholder = true,
        });

        stats.List_4.Insert(0, new SilverPalaceGachaItemEx
        {
            ItemName = Lang.GachaStatsCard_Pity,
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
        var list = dapper.Query<SilverPalaceGachaItem>(
            "SELECT * FROM SilverPalaceGachaItem WHERE Uid = @uid ORDER BY PoolId, Id;",
            new { uid }).ToList();
        var account = GetAccount(uid);

        if (string.Equals(format, "excel", StringComparison.OrdinalIgnoreCase))
        {
            var rows = list.Select(x => new
            {
                时间 = x.Time.ToString("yyyy-MM-dd HH:mm:ss"),
                名称 = x.ItemName,
                类别 = x.ItemType,
                星级 = x.Rarity,
                是否UP = x.IsUp ? "是" : "否",
                卡池名称 = SilverPalaceGachaPoolType.GetDisplayName(x.PoolId),
                卡池编号 = x.PoolId,
                序号 = x.Id,
            }).ToList();
            await MiniExcel.SaveAsAsync(file, rows, overwriteFile: true).ConfigureAwait(false);
        }
        else
        {
            var payload = new SilverPalaceExportFile
            {
                Info = new SilverPalaceExportInfo
                {
                    Uid = uid,
                    ServerId = account?.ServerId ?? string.Empty,
                    Nickname = account?.Nickname ?? string.Empty,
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
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        string uid = string.Empty;
        string serverId = string.Empty;
        string nickname = string.Empty;
        List<SilverPalaceGachaItem> items = [];

        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("List", out _))
        {
            // Starward 原生导出格式
            var payload = JsonSerializer.Deserialize<SilverPalaceExportFile>(json, AppConfig.JsonSerializerOptions);
            if (payload?.List is { Count: > 0 })
            {
                uid = payload.Info?.Uid ?? payload.List.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.Uid))?.Uid ?? string.Empty;
                serverId = payload.Info?.ServerId ?? string.Empty;
                nickname = payload.Info?.Nickname ?? string.Empty;
                items = payload.List;
            }
        }
        else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("records", out var recordsEl) && recordsEl.ValueKind == JsonValueKind.Array)
        {
            // 兼容社区 SilverPalaceGachaStats JSON 格式
            if (root.TryGetProperty("account", out var acctEl) && acctEl.ValueKind == JsonValueKind.Object)
            {
                uid = acctEl.TryGetProperty("role_id", out var rEl) ? rEl.ToString() : string.Empty;
                serverId = acctEl.TryGetProperty("server_id", out var sEl) ? sEl.ToString() : string.Empty;
                nickname = acctEl.TryGetProperty("display_name", out var nEl) ? nEl.ToString() : string.Empty;
            }
            var seqByPool = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var rec in recordsEl.EnumerateArray())
            {
                string poolId = rec.TryGetProperty("pool_id", out var pEl) ? pEl.ToString() : string.Empty;
                if (string.IsNullOrWhiteSpace(poolId) || SilverPalaceGachaPoolType.IsSkippedNovicePool(poolId))
                {
                    continue;
                }
                string itemName = rec.TryGetProperty("item_name", out var inEl) ? inEl.GetString() ?? "" : "";
                string itemType = rec.TryGetProperty("item_type", out var itEl) ? itEl.GetString() ?? "" : "";
                string poolName = rec.TryGetProperty("pool_name", out var pnEl) ? pnEl.GetString() ?? "" : SilverPalaceGachaPoolType.GetDisplayName(poolId);
                string dateStr = rec.TryGetProperty("pulled_at", out var dEl) ? dEl.GetString() ?? "" : "";
                int level = rec.TryGetProperty("level", out var lvEl) && lvEl.TryGetInt32(out int lv) ? lv : 0;
                int rarity = rec.TryGetProperty("rarity", out var raEl) && raEl.TryGetInt32(out int ra) ? ra : SilverPalaceGachaPoolType.LevelToRarity(level);
                bool isUp = rec.TryGetProperty("is_up", out var upEl) && upEl.ValueKind is JsonValueKind.True or JsonValueKind.Number
                    ? (upEl.ValueKind == JsonValueKind.True || upEl.GetInt32() != 0)
                    : SilverPalaceGachaPoolType.LevelIsUp(level);
                int pullOrder = rec.TryGetProperty("seen_order", out var soEl) && soEl.TryGetInt32(out int so) ? so : 0;

                if (!DateTime.TryParseExact(dateStr, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedTime))
                {
                    DateTime.TryParse(dateStr, out parsedTime);
                }
                seqByPool[poolId] = seqByPool.GetValueOrDefault(poolId) + 1;
                items.Add(new SilverPalaceGachaItem
                {
                    Uid = uid,
                    ServerId = serverId,
                    PoolId = poolId,
                    Id = seqByPool[poolId],
                    PoolName = poolName,
                    ItemName = itemName,
                    ItemType = itemType,
                    Level = level,
                    Rarity = rarity,
                    IsUp = isUp,
                    Time = parsedTime == default ? DateTime.Now : parsedTime,
                    PullOrder = pullOrder,
                });
            }
        }

        var validItems = items.Where(x => !SilverPalaceGachaPoolType.IsSkippedNovicePool(x.PoolId)).ToList();
        if (validItems.Count == 0)
        {
            throw new InvalidDataException("导入文件中未包含有效的白银之城破幕记录。");
        }
        if (string.IsNullOrWhiteSpace(uid))
        {
            throw new InvalidDataException("导入文件中缺少角色 UID（role_id）。");
        }

        foreach (var item in validItems)
        {
            if (string.IsNullOrWhiteSpace(item.Uid))
            {
                item.Uid = uid;
            }
            if (string.IsNullOrWhiteSpace(item.ServerId))
            {
                item.ServerId = serverId;
            }
        }

        using var dapper = DatabaseService.CreateConnection();
        using var tx = dapper.BeginTransaction();
        int count = dapper.Execute("""
            INSERT OR REPLACE INTO SilverPalaceGachaItem
                (Uid, PoolId, Id, ServerId, PoolName, ItemName, ItemType, Level, Rarity, IsUp, Time, PullOrder)
            VALUES
                (@Uid, @PoolId, @Id, @ServerId, @PoolName, @ItemName, @ItemType, @Level, @Rarity, @IsUp, @Time, @PullOrder);
            """, validItems, tx);
        tx.Commit();

        var existingAcct = GetAccount(uid);
        UpsertAccount(new SilverPalaceGachaAccount
        {
            Uid = uid,
            ServerId = !string.IsNullOrWhiteSpace(serverId) ? serverId : (existingAcct?.ServerId ?? string.Empty),
            Nickname = !string.IsNullOrWhiteSpace(nickname) ? nickname : (existingAcct?.Nickname ?? string.Empty),
            LastSyncTime = DateTime.Now,
        });

        return (uid, count);
    }

    private sealed class SilverPalaceExportFile
    {
        public SilverPalaceExportInfo? Info { get; set; }

        public List<SilverPalaceGachaItem> List { get; set; } = [];
    }

    private sealed class SilverPalaceExportInfo
    {
        public string Uid { get; set; } = string.Empty;

        public string ServerId { get; set; } = string.Empty;

        public string Nickname { get; set; } = string.Empty;

        public string ExportTime { get; set; } = string.Empty;

        public string ExportApp { get; set; } = string.Empty;

        public string ExportAppVersion { get; set; } = string.Empty;
    }

    #endregion
}
