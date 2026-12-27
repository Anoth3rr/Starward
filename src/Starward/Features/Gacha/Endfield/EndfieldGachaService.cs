using Dapper;
using Microsoft.Extensions.Logging;
using MiniExcelLibs;
using Starward.Core.Gacha.Endfield;
using Starward.Features.Database;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.Gacha.Endfield;

internal class EndfieldGachaService
{
    private readonly ILogger<EndfieldGachaService> _logger;
    private readonly EndfieldAuthClient _authClient;
    private readonly EndfieldGachaClient _gachaClient;
    private readonly EndfieldGachaInfoProvider _infoProvider;

    private EndfieldSklandCredential? _lastSklandCredential;

    public EndfieldGachaService(
        ILogger<EndfieldGachaService> logger,
        EndfieldAuthClient authClient,
        EndfieldGachaClient gachaClient,
        EndfieldGachaInfoProvider infoProvider)
    {
        _logger = logger;
        _authClient = authClient;
        _gachaClient = gachaClient;
        _infoProvider = infoProvider;
    }

    public List<EndfieldGachaAccount> GetAccounts()
    {
        using var dapper = DatabaseService.CreateConnection();
        var accounts = dapper.Query<EndfieldGachaAccount>("SELECT * FROM EndfieldGachaAccount ORDER BY UpdateTime DESC;").ToList();
        var uidSet = accounts.Select(x => x.Uid).ToHashSet(StringComparer.Ordinal);
        var itemUids = dapper.Query<string>("SELECT DISTINCT Uid FROM EndfieldGachaItem;").ToList();
        foreach (string uid in itemUids)
        {
            if (!string.IsNullOrWhiteSpace(uid) && uidSet.Add(uid))
            {
                accounts.Add(new EndfieldGachaAccount
                {
                    Uid = uid,
                    Nickname = uid,
                    ServerId = "1",
                    ServerName = "官服",
                    UpdateTime = DateTime.Now,
                });
            }
        }
        return accounts;
    }

    public EndfieldGachaAccount? GetAccount(string uid)
    {
        using var dapper = DatabaseService.CreateConnection();
        return dapper.QueryFirstOrDefault<EndfieldGachaAccount>("SELECT * FROM EndfieldGachaAccount WHERE Uid = @uid LIMIT 1;", new { uid });
    }

    public void UpsertAccount(EndfieldGachaAccount account)
    {
        using var dapper = DatabaseService.CreateConnection();
        dapper.Execute("""
            INSERT OR REPLACE INTO EndfieldGachaAccount (Uid, HgUid, Nickname, ServerId, ServerName, CachedUrl, UpdateTime)
            VALUES (@Uid, @HgUid, @Nickname, @ServerId, @ServerName, @CachedUrl, @UpdateTime);
            """, account);
    }

    public int DeleteAccount(string uid)
    {
        using var dapper = DatabaseService.CreateConnection();
        using var tx = dapper.BeginTransaction();
        int count = dapper.Execute("DELETE FROM EndfieldGachaItem WHERE Uid = @uid;", new { uid }, tx);
        dapper.Execute("DELETE FROM EndfieldGachaAccount WHERE Uid = @uid;", new { uid }, tx);
        tx.Commit();
        return count;
    }

    public int DeleteRecordsByTime(string uid, DateTime begin, DateTime end)
    {
        using var dapper = DatabaseService.CreateConnection();
        return dapper.Execute("DELETE FROM EndfieldGachaItem WHERE Uid = @uid AND Time >= @begin AND Time <= @end;", new { uid, begin, end });
    }

    #region Auth & Sync

    /// <summary>
    /// 方式 1：通过 WebView2 登录鹰角通行证获得的 hgToken 获取绑定角色并换取 u8_token + 森空岛凭据。
    /// </summary>
    public async Task<(string OAuthToken, List<EndfieldBoundRole> Roles, EndfieldSklandCredential? SklandCred)> ResolveRolesFromHgTokenAsync(
        string hgToken,
        CancellationToken cancellationToken = default)
    {
        string oauthToken = await _authClient.GrantOAuthTokenAsync(hgToken, cancellationToken).ConfigureAwait(false);
        var roles = await _authClient.GetBoundRolesAsync(oauthToken, cancellationToken).ConfigureAwait(false);
        var sklandCred = await _authClient.TryGetSklandCredentialAsync(hgToken, cancellationToken).ConfigureAwait(false);
        if (sklandCred is not null)
        {
            _lastSklandCredential = sklandCred;
        }
        return (oauthToken, roles, sklandCred);
    }

    public async Task<EndfieldAuthSession> CreateSessionFromBoundRoleAsync(
        string oauthToken,
        EndfieldBoundRole role,
        EndfieldSklandCredential? sklandCred = null,
        CancellationToken cancellationToken = default)
    {
        string u8Token = await _authClient.GetU8TokenByUidAsync(role.HgUid, oauthToken, cancellationToken).ConfigureAwait(false);
        return new EndfieldAuthSession
        {
            U8Token = u8Token,
            ServerId = string.IsNullOrWhiteSpace(role.ServerId) ? "1" : role.ServerId,
            HgUid = role.HgUid,
            RoleId = role.RoleId,
            Nickname = role.Nickname,
            ServerName = string.IsNullOrWhiteSpace(role.ServerName) ? "官服" : role.ServerName,
            SourceUrlOrToken = u8Token,
            SklandCredential = sklandCred ?? _lastSklandCredential,
        };
    }

    /// <summary>
    /// 方式 2：从本地 PlatformProcess WebView 缓存 / HGWebview.log 扫描并解析有效会话。
    /// </summary>
    public async Task<EndfieldAuthSession> ResolveSessionFromLocalLogAsync(CancellationToken cancellationToken = default)
    {
        var candidates = EndfieldAuthClient.FindGachaUrlsFromLocalSources();
        if (candidates.Count == 0)
        {
            throw new FileNotFoundException("未在本地游戏缓存（PlatformProcess\\Cache）或 HGWebview.log 中找到寻访链接。请先在游戏内打开寻访记录页面，或使用「登录鹰角通行证」同步。");
        }

        Exception? lastError = null;
        foreach (string url in candidates)
        {
            try
            {
                return await ResolveSessionFromUrlOrTokenAsync(url, cancellationToken).ConfigureAwait(false);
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

        throw new EndfieldApiException(-1, $"本地缓存中的寻访凭证已过期，请在游戏中重新打开一次寻访记录页面后再重试，或使用「登录鹰角通行证」同步。({lastError?.Message})");
    }

    /// <summary>
    /// 方式 3：解析用户手动输入的 URL 或 u8_token，并反查真实角色信息。
    /// </summary>
    public async Task<EndfieldAuthSession> ResolveSessionFromUrlOrTokenAsync(string urlOrToken, CancellationToken cancellationToken = default)
    {
        var (u8Token, serverId) = EndfieldAuthClient.ParseUrlOrToken(urlOrToken);
        var role = await _authClient.QueryRoleByU8TokenAsync(u8Token, serverId, cancellationToken).ConfigureAwait(false);
        return new EndfieldAuthSession
        {
            U8Token = u8Token,
            ServerId = string.IsNullOrWhiteSpace(role.ServerId) ? serverId : role.ServerId,
            HgUid = role.HgUid,
            RoleId = role.RoleId,
            Nickname = role.Nickname,
            ServerName = string.IsNullOrWhiteSpace(role.ServerName) ? "官服" : role.ServerName,
            SourceUrlOrToken = urlOrToken.Trim(),
            SklandCredential = _lastSklandCredential,
        };
    }

    /// <summary>
    /// 执行角色 + 武器全卡池同步（跳过启程寻访新手池），并自动补全卡池 UP 信息与社区/森空岛图标。
    /// </summary>
    public async Task<(string Uid, int FetchedCount, int AddedCount)> SyncGachaRecordsAsync(
        EndfieldAuthSession session,
        bool fullSync,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        string uid = session.RoleId;
        string serverId = string.IsNullOrWhiteSpace(session.ServerId) ? "1" : session.ServerId;
        const string lang = "zh-cn";

        UpsertAccount(new EndfieldGachaAccount
        {
            Uid = uid,
            HgUid = session.HgUid,
            Nickname = session.Nickname,
            ServerId = serverId,
            ServerName = session.ServerName,
            CachedUrl = session.SourceUrlOrToken,
            UpdateTime = DateTime.Now,
        });

        using var dapper = DatabaseService.CreateConnection();
        int oldCount = dapper.QueryFirstOrDefault<int>("SELECT COUNT(*) FROM EndfieldGachaItem WHERE Uid = @uid;", new { uid });

        var newItems = new List<EndfieldGachaItem>();
        var discoveredPoolIds = new HashSet<string>(StringComparer.Ordinal);

        // 1. 同步角色寻访（排除启程寻访新手池）
        progress?.Report("正在获取角色寻访卡池列表...");
        var charPoolTypes = await _gachaClient.GetCharPoolTypesAsync(session.U8Token, serverId, lang, cancellationToken).ConfigureAwait(false);
        foreach (string poolType in charPoolTypes)
        {
            if (EndfieldGachaPoolType.IsBeginnerPool(poolType))
            {
                continue;
            }
            string poolDisplay = EndfieldGachaPoolType.GetDisplayName(poolType);
            string? stopSeqId = fullSync ? null : GetLatestSeqIdForCharPool(uid, poolType);

            var pageProgress = new Progress<int>(p => progress?.Report($"正在获取 {poolDisplay} 第 {p} 页..."));
            var records = await _gachaClient.GetCharRecordsAsync(session.U8Token, serverId, poolType, stopSeqId, lang, pageProgress, cancellationToken).ConfigureAwait(false);

            foreach (var r in records)
            {
                if (EndfieldGachaPoolType.IsBeginnerPool(r.PoolType ?? poolType, r.PoolId))
                {
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(r.PoolId) && EndfieldGachaPoolType.SupportsUpPoolInfo(poolType))
                {
                    discoveredPoolIds.Add(r.PoolId);
                }
                newItems.Add(ToCharGachaItem(uid, poolType, r, lang));
            }
        }

        // 2. 同步武库申领（武器池）
        progress?.Report("正在获取武库申领卡池列表...");
        var weaponPools = await _gachaClient.GetWeaponPoolsAsync(session.U8Token, serverId, lang, cancellationToken).ConfigureAwait(false);
        var rerunWeaponPoolIds = new List<string>();
        var independentWeaponPools = new List<EndfieldWeaponPoolDto>();
        foreach (var wp in weaponPools)
        {
            if (string.IsNullOrWhiteSpace(wp.PoolId))
            {
                continue;
            }
            discoveredPoolIds.Add(wp.PoolId);
            string resolvedType = EndfieldGachaPoolType.ResolveWeaponPoolType(wp.PoolId, wp.PoolType);
            if (resolvedType == EndfieldGachaPoolType.WeaponTypeRerun)
            {
                rerunWeaponPoolIds.Add(wp.PoolId);
            }
            else
            {
                independentWeaponPools.Add(wp);
            }
        }

        foreach (var wp in independentWeaponPools)
        {
            string displayName = string.IsNullOrWhiteSpace(wp.PoolName) ? wp.PoolId : wp.PoolName;
            string? stopSeqId = fullSync ? null : GetLatestSeqIdForWeaponPool(uid, wp.PoolId);
            var pageProgress = new Progress<int>(p => progress?.Report($"正在获取武库申领「{displayName}」第 {p} 页..."));
            var records = await _gachaClient.GetWeaponRecordsAsync(session.U8Token, serverId, "pool_id", wp.PoolId, stopSeqId, lang, pageProgress, cancellationToken).ConfigureAwait(false);
            foreach (var r in records)
            {
                newItems.Add(ToWeaponGachaItem(uid, r, lang));
            }
        }

        if (rerunWeaponPoolIds.Count > 0)
        {
            string? stopSeqId = fullSync ? null : GetLatestSeqIdForWeaponPools(uid, rerunWeaponPoolIds);
            var pageProgress = new Progress<int>(p => progress?.Report($"正在获取重构武库申领第 {p} 页..."));
            var records = await _gachaClient.GetWeaponRecordsAsync(session.U8Token, serverId, "pool_ids", string.Join(',', rerunWeaponPoolIds), stopSeqId, lang, pageProgress, cancellationToken).ConfigureAwait(false);
            foreach (var r in records)
            {
                newItems.Add(ToWeaponGachaItem(uid, r, lang));
            }
        }

        // 3. 写入数据库
        InsertGachaItems(newItems);
        int newCount = dapper.QueryFirstOrDefault<int>("SELECT COUNT(*) FROM EndfieldGachaItem WHERE Uid = @uid;", new { uid });
        int added = Math.Max(0, newCount - oldCount);

        // 4. 自动补全缺失的官方卡池 UP 信息
        if (discoveredPoolIds.Count > 0)
        {
            progress?.Report("正在同步卡池 UP 信息...");
            await EnsurePoolInfosAsync(discoveredPoolIds, serverId, lang, cancellationToken).ConfigureAwait(false);
        }

        // 5. 若有森空岛凭据，顺带刷新森空岛高清图标
        if (session.SklandCredential is not null)
        {
            progress?.Report("正在同步森空岛图标...");
            await RefreshGachaIconsAsync(session.SklandCredential, uid, serverId, cancellationToken).ConfigureAwait(false);
        }

        progress?.Report($"获取 {newItems.Count} 条寻访记录，新增 {added} 条记录");
        return (uid, newItems.Count, added);
    }

    private string? GetLatestSeqIdForCharPool(string uid, string poolType)
    {
        using var dapper = DatabaseService.CreateConnection();
        var seqIds = dapper.Query<string>(
            "SELECT SeqId FROM EndfieldGachaItem WHERE Uid = @uid AND RecordCategory = @cat AND PoolType = @poolType;",
            new { uid, cat = EndfieldGachaPoolType.CategoryChar, poolType }).ToList();
        return seqIds.OrderByDescending(x => x, Comparer<string>.Create(EndfieldGachaClient.CompareSeqId)).FirstOrDefault();
    }

    private string? GetLatestSeqIdForWeaponPool(string uid, string poolId)
    {
        using var dapper = DatabaseService.CreateConnection();
        var seqIds = dapper.Query<string>(
            "SELECT SeqId FROM EndfieldGachaItem WHERE Uid = @uid AND RecordCategory = @cat AND PoolId = @poolId;",
            new { uid, cat = EndfieldGachaPoolType.CategoryWeapon, poolId }).ToList();
        return seqIds.OrderByDescending(x => x, Comparer<string>.Create(EndfieldGachaClient.CompareSeqId)).FirstOrDefault();
    }

    private string? GetLatestSeqIdForWeaponPools(string uid, List<string> poolIds)
    {
        if (poolIds.Count == 0)
        {
            return null;
        }
        var poolIdSet = poolIds.ToHashSet(StringComparer.Ordinal);
        using var dapper = DatabaseService.CreateConnection();
        var rows = dapper.Query<(string PoolId, string SeqId)>(
            "SELECT PoolId, SeqId FROM EndfieldGachaItem WHERE Uid = @uid AND RecordCategory = @cat;",
            new { uid, cat = EndfieldGachaPoolType.CategoryWeapon });
        return rows
            .Where(x => poolIdSet.Contains(x.PoolId))
            .Select(x => x.SeqId)
            .OrderByDescending(x => x, Comparer<string>.Create(EndfieldGachaClient.CompareSeqId))
            .FirstOrDefault();
    }

    private int InsertGachaItems(List<EndfieldGachaItem> items)
    {
        if (items.Count == 0)
        {
            return 0;
        }
        using var dapper = DatabaseService.CreateConnection();
        using var tx = dapper.BeginTransaction();
        int affect = dapper.Execute("""
            INSERT OR REPLACE INTO EndfieldGachaItem
                (Uid, RecordCategory, SeqId, PoolType, PoolId, PoolName, ItemId, ItemName, ItemType, Rarity, IsNew, IsFree, Kind, PoolVersion, GachaTs, Time, Lang)
            VALUES
                (@Uid, @RecordCategory, @SeqId, @PoolType, @PoolId, @PoolName, @ItemId, @ItemName, @ItemType, @Rarity, @IsNew, @IsFree, @Kind, @PoolVersion, @GachaTs, @Time, @Lang);
            """, items, tx);
        tx.Commit();
        return affect;
    }

    private static EndfieldGachaItem ToCharGachaItem(string uid, string poolType, EndfieldCharRecordDto dto, string lang)
    {
        DateTime time = dto.GachaTs > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(dto.GachaTs).ToLocalTime().DateTime
            : DateTime.Now;
        return new EndfieldGachaItem
        {
            Uid = uid,
            RecordCategory = EndfieldGachaPoolType.CategoryChar,
            SeqId = dto.SeqId,
            PoolType = string.IsNullOrWhiteSpace(dto.PoolType) ? poolType : dto.PoolType,
            PoolId = dto.PoolId,
            PoolName = dto.PoolName,
            ItemId = dto.CharId,
            ItemName = string.IsNullOrWhiteSpace(dto.CharName) ? (dto.NameText ?? dto.CharId) : dto.CharName,
            ItemType = "干员",
            Rarity = dto.Rarity,
            IsNew = dto.IsNew,
            IsFree = dto.IsFree,
            Kind = dto.Kind ?? string.Empty,
            PoolVersion = dto.PoolVersion,
            GachaTs = dto.GachaTs,
            Time = time,
            Lang = lang,
        };
    }

    private static EndfieldGachaItem ToWeaponGachaItem(string uid, EndfieldWeaponRecordDto dto, string lang)
    {
        DateTime time = dto.GachaTs > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(dto.GachaTs).ToLocalTime().DateTime
            : DateTime.Now;
        return new EndfieldGachaItem
        {
            Uid = uid,
            RecordCategory = EndfieldGachaPoolType.CategoryWeapon,
            SeqId = dto.SeqId,
            PoolType = EndfieldGachaPoolType.Weapon,
            PoolId = dto.PoolId,
            PoolName = dto.PoolName,
            ItemId = dto.WeaponId,
            ItemName = string.IsNullOrWhiteSpace(dto.WeaponName) ? (dto.NameText ?? dto.WeaponId) : dto.WeaponName,
            ItemType = "武器",
            Rarity = dto.Rarity,
            IsNew = dto.IsNew,
            IsFree = dto.IsFree,
            Kind = dto.Kind ?? string.Empty,
            PoolVersion = dto.PoolVersion,
            GachaTs = dto.GachaTs,
            Time = time,
            Lang = lang,
        };
    }

    #endregion

    #region Metadata & Icons (Community + Skland + Official Content)

    public async Task<int> RefreshGachaIconsAsync(
        EndfieldSklandCredential? sklandCred = null,
        string? roleId = null,
        string serverId = "1",
        CancellationToken cancellationToken = default)
    {
        int totalUpdated = 0;

        // 1. 社区源（ArkMetaData Gitee / GitHub 双镜像）
        var (communityItems, communityPools) = await _infoProvider.FetchCommunityMetadataAsync(cancellationToken).ConfigureAwait(false);
        if (communityItems.Count > 0)
        {
            UpsertGachaInfos(communityItems, overwriteSkland: false);
            totalUpdated += communityItems.Count;
        }
        if (communityPools.Count > 0)
        {
            UpsertPoolInfos(communityPools);
        }

        // 2. 森空岛官方源（若具备森空岛登录凭据，优先覆盖为官方 CDN 高清图标）
        var cred = sklandCred ?? _lastSklandCredential;
        if (cred is not null)
        {
            var sklandItems = await _infoProvider.FetchSklandIconsAsync(cred, roleId, serverId, cancellationToken).ConfigureAwait(false);
            if (sklandItems.Count > 0)
            {
                UpsertGachaInfos(sklandItems, overwriteSkland: true);
                totalUpdated += sklandItems.Count;
            }
        }

        return totalUpdated;
    }

    public async Task EnsurePoolInfosAsync(IEnumerable<string> poolIds, string serverId = "1", string lang = "zh-cn", CancellationToken cancellationToken = default)
    {
        var existing = GetPoolInfoMap();
        var toSave = new List<EndfieldPoolInfo>();
        foreach (string poolId in poolIds.Distinct(StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(poolId))
            {
                continue;
            }
            if (existing.TryGetValue(poolId, out var info) && info.Up6IdList.Count > 0)
            {
                continue;
            }
            var fetched = await _gachaClient.GetPoolContentAsync(poolId, serverId, lang, cancellationToken).ConfigureAwait(false);
            if (fetched is not null)
            {
                toSave.Add(fetched);
            }
        }
        if (toSave.Count > 0)
        {
            UpsertPoolInfos(toSave);
        }
    }

    private void UpsertGachaInfos(List<EndfieldGachaInfo> infos, bool overwriteSkland)
    {
        using var dapper = DatabaseService.CreateConnection();
        using var tx = dapper.BeginTransaction();
        if (overwriteSkland)
        {
            dapper.Execute("""
                INSERT OR REPLACE INTO EndfieldGachaInfo (Id, Name, ItemType, Rarity, Icon, Source)
                VALUES (@Id, @Name, @ItemType, @Rarity, @Icon, @Source);
                """, infos, tx);
        }
        else
        {
            // 不覆盖已有森空岛官方高清图源
            dapper.Execute("""
                INSERT INTO EndfieldGachaInfo (Id, Name, ItemType, Rarity, Icon, Source)
                VALUES (@Id, @Name, @ItemType, @Rarity, @Icon, @Source)
                ON CONFLICT(Id) DO UPDATE SET
                    Name = excluded.Name,
                    ItemType = excluded.ItemType,
                    Rarity = excluded.Rarity,
                    Icon = CASE WHEN EndfieldGachaInfo.Source = 'skland' AND length(IFNULL(EndfieldGachaInfo.Icon, '')) > 0
                                THEN EndfieldGachaInfo.Icon
                                ELSE excluded.Icon END,
                    Source = CASE WHEN EndfieldGachaInfo.Source = 'skland' AND length(IFNULL(EndfieldGachaInfo.Icon, '')) > 0
                                  THEN EndfieldGachaInfo.Source
                                  ELSE excluded.Source END;
                """, infos, tx);
        }
        tx.Commit();
    }

    private void UpsertPoolInfos(List<EndfieldPoolInfo> pools)
    {
        using var dapper = DatabaseService.CreateConnection();
        using var tx = dapper.BeginTransaction();
        dapper.Execute("""
            INSERT INTO EndfieldPoolInfo (PoolId, PoolGachaType, PoolName, PoolType, Up6Ids, VersionNum)
            VALUES (@PoolId, @PoolGachaType, @PoolName, @PoolType, @Up6Ids, @VersionNum)
            ON CONFLICT(PoolId) DO UPDATE SET
                PoolGachaType = CASE WHEN length(excluded.PoolGachaType) > 0 THEN excluded.PoolGachaType ELSE EndfieldPoolInfo.PoolGachaType END,
                PoolName = CASE WHEN length(excluded.PoolName) > 0 THEN excluded.PoolName ELSE EndfieldPoolInfo.PoolName END,
                PoolType = CASE WHEN length(excluded.PoolType) > 0 THEN excluded.PoolType ELSE EndfieldPoolInfo.PoolType END,
                Up6Ids = CASE WHEN length(IFNULL(excluded.Up6Ids, '')) > 0 THEN excluded.Up6Ids ELSE EndfieldPoolInfo.Up6Ids END,
                VersionNum = CASE WHEN length(IFNULL(excluded.VersionNum, '')) > 0 THEN excluded.VersionNum ELSE EndfieldPoolInfo.VersionNum END;
            """, pools, tx);
        tx.Commit();
    }

    private Dictionary<string, EndfieldPoolInfo> GetPoolInfoMap()
    {
        using var dapper = DatabaseService.CreateConnection();
        return dapper.Query<EndfieldPoolInfo>("SELECT * FROM EndfieldPoolInfo;")
                     .ToDictionary(x => x.PoolId, StringComparer.Ordinal);
    }

    #endregion

    #region Statistics & Pity Calculation

    public (List<EndfieldGachaCardStats> Cards, List<EndfieldGachaItemEx> ItemStats) GetGachaStats(string uid)
    {
        using var dapper = DatabaseService.CreateConnection();
        var rawItems = dapper.Query<EndfieldGachaItemEx>("""
            SELECT * FROM EndfieldGachaItem WHERE Uid = @uid;
            """, new { uid }).ToList();

        // 过滤：1) 跳过启程寻访新手池；2) 跳过赠礼记录（kind = gift_*）
        var items = rawItems
            .Where(x => !EndfieldGachaPoolType.IsBeginnerPool(x.PoolType, x.PoolId) && !EndfieldGachaPoolType.IsGiftKind(x.Kind))
            .OrderBy(x => x.GachaTs)
            .ThenBy(x => x.SeqId, Comparer<string>.Create(EndfieldGachaClient.CompareSeqId))
            .ToList();

        if (items.Count == 0)
        {
            return ([], []);
        }

        // 绑定图标（优先按 ItemId 精确匹配，其次按 Name 匹配森空岛 Wiki 图标）
        var infos = dapper.Query<EndfieldGachaInfo>("SELECT * FROM EndfieldGachaInfo;").ToList();
        var iconById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var iconByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in infos)
        {
            if (string.IsNullOrWhiteSpace(info.Icon))
            {
                continue;
            }
            if (!info.Id.StartsWith("skland_name:", StringComparison.Ordinal))
            {
                if (!iconById.ContainsKey(info.Id) || info.Source == "skland")
                {
                    iconById[info.Id] = info.Icon;
                }
            }
            if (!string.IsNullOrWhiteSpace(info.Name))
            {
                if (!iconByName.ContainsKey(info.Name) || info.Source == "skland")
                {
                    iconByName[info.Name] = info.Icon;
                }
            }
        }

        foreach (var item in items)
        {
            if (iconById.TryGetValue(item.ItemId, out string? icon) || iconByName.TryGetValue(item.ItemName, out icon))
            {
                item.Icon = icon;
            }
        }

        var poolInfos = GetPoolInfoMap();
        var cards = new List<EndfieldGachaCardStats>();

        foreach (string poolType in EndfieldGachaPoolType.DisplayPoolOrder)
        {
            var group = items.Where(x => string.Equals(x.PoolType, poolType, StringComparison.Ordinal)).ToList();
            if (group.Count == 0)
            {
                continue;
            }

            var card = poolType switch
            {
                EndfieldGachaPoolType.Special => BuildSpecialCard(group, poolInfos),
                EndfieldGachaPoolType.Weapon => BuildWeaponCard(group, poolInfos),
                EndfieldGachaPoolType.Standard => BuildStandardCard(group),
                EndfieldGachaPoolType.Rerun => BuildPerPoolCharCard(poolType, group, poolInfos, bigPityMax: 120),
                EndfieldGachaPoolType.Joint => BuildPerPoolCharCard(poolType, group, poolInfos, bigPityMax: 0),
                _ => BuildStandardCard(group),
            };
            cards.Add(card);
        }

        var itemStats = items
            .GroupBy(x => x.ItemId, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var first = g.First();
                return new EndfieldGachaItemEx
                {
                    Uid = first.Uid,
                    RecordCategory = first.RecordCategory,
                    SeqId = first.SeqId,
                    PoolType = first.PoolType,
                    PoolId = first.PoolId,
                    PoolName = first.PoolName,
                    ItemId = first.ItemId,
                    ItemName = first.ItemName,
                    ItemType = first.ItemType,
                    Rarity = first.Rarity,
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

    private static EndfieldGachaCardStats BuildSpecialCard(List<EndfieldGachaItemEx> list, Dictionary<string, EndfieldPoolInfo> poolInfos)
    {
        var snapshot = BuildSnapshot(list, poolInfos, softPity: 65, hardPity: 80, hasUpPool: true, crossPoolPity: true);

        // 特许寻访分层保底：
        // 1. 80 抽 6★ 小保底（同类特许池继承）
        snapshot.PityMeters.Add(new EndfieldPityMeter
        {
            Label = "6★ 保底（跨池继承）",
            ValueText = $"{snapshot.Pity_6} / 80",
            Progress = Math.Clamp(snapshot.Pity_6 / 80.0, 0, 1),
            IsWarning = snapshot.Pity_6 >= 65,
        });

        // 2. 当前最新一期池的 120 抽 UP 大保底 + 240 抽信物（单池不继承，排除 isFree）
        var latest = list[^1];
        var currentPoolPaid = list.Where(x => string.Equals(x.PoolId, latest.PoolId, StringComparison.Ordinal) && !x.IsFree).ToList();
        int currentPaidCount = currentPoolPaid.Count;
        bool hasUpMeta = poolInfos.TryGetValue(latest.PoolId, out var pInfo) && pInfo.Up6IdList.Count > 0;
        bool gotCurrentUp = hasUpMeta && currentPoolPaid.Any(x => x.Rarity == 6 && pInfo!.Up6IdList.Contains(x.ItemId, StringComparer.OrdinalIgnoreCase));

        string poolLabel = string.IsNullOrWhiteSpace(latest.PoolName) ? "当期" : latest.PoolName;
        if (gotCurrentUp)
        {
            snapshot.PityMeters.Add(new EndfieldPityMeter
            {
                Label = $"{poolLabel} · UP大保底",
                ValueText = "已出当期 UP",
                Progress = 1,
                IsCompleted = true,
            });
        }
        else
        {
            int clamped120 = Math.Min(currentPaidCount, 120);
            snapshot.PityMeters.Add(new EndfieldPityMeter
            {
                Label = $"{poolLabel} · UP大保底",
                ValueText = $"{clamped120} / 120",
                Progress = Math.Clamp(clamped120 / 120.0, 0, 1),
                IsWarning = clamped120 >= 90,
            });
        }

        int tokenCount = currentPaidCount / 240;
        int tokenMod = currentPaidCount % 240;
        string urgent = currentPaidCount >= 30 ? "加急30✓" : $"加急{currentPaidCount}/30";
        string intel = currentPaidCount >= 60 ? "情报书60✓" : $"情报书{currentPaidCount}/60";
        string tokenText = tokenCount > 0 ? $"信物×{tokenCount} ({tokenMod}/240)" : $"信物{tokenMod}/240";
        snapshot.MilestoneHint = $"{poolLabel}：{urgent} · {intel} · {tokenText}";

        return new EndfieldGachaCardStats
        {
            PoolType = EndfieldGachaPoolType.Special,
            PoolTypeText = EndfieldGachaPoolType.GetDisplayName(EndfieldGachaPoolType.Special),
            Current = snapshot,
        };
    }

    private static EndfieldGachaCardStats BuildStandardCard(List<EndfieldGachaItemEx> list)
    {
        var snapshot = BuildSnapshot(list, [], softPity: 65, hardPity: 80, hasUpPool: false, crossPoolPity: true);

        snapshot.PityMeters.Add(new EndfieldPityMeter
        {
            Label = "6★ 保底",
            ValueText = $"{snapshot.Pity_6} / 80",
            Progress = Math.Clamp(snapshot.Pity_6 / 80.0, 0, 1),
            IsWarning = snapshot.Pity_6 >= 65,
        });

        int selectCount = Math.Min(snapshot.PaidCount, 300);
        snapshot.PityMeters.Add(new EndfieldPityMeter
        {
            Label = "常驻 6★ 自选",
            ValueText = selectCount >= 300 ? "已达成 (300/300)" : $"{selectCount} / 300",
            Progress = Math.Clamp(selectCount / 300.0, 0, 1),
            IsCompleted = selectCount >= 300,
        });

        return new EndfieldGachaCardStats
        {
            PoolType = EndfieldGachaPoolType.Standard,
            PoolTypeText = EndfieldGachaPoolType.GetDisplayName(EndfieldGachaPoolType.Standard),
            Current = snapshot,
        };
    }

    private static EndfieldGachaCardStats BuildWeaponCard(List<EndfieldGachaItemEx> list, Dictionary<string, EndfieldPoolInfo> poolInfos)
    {
        var subPools = new List<EndfieldSubPoolOption>();

        // 按最近抽卡时间倒序排列各武器池
        var poolGroups = list
            .GroupBy(x => x.PoolId, StringComparer.Ordinal)
            .OrderByDescending(g => g.Max(x => x.GachaTs))
            .ToList();

        foreach (var pg in poolGroups)
        {
            var poolItems = pg.ToList();
            string poolId = pg.Key;
            string poolName = poolItems.LastOrDefault(x => !string.IsNullOrWhiteSpace(x.PoolName))?.PoolName ?? poolId;
            bool isConstant = EndfieldGachaPoolType.ResolveWeaponPoolType(poolId) == EndfieldGachaPoolType.WeaponTypeConstant;
            var snap = BuildSnapshot(poolItems, poolInfos, softPity: 30, hardPity: 40, hasUpPool: !isConstant, crossPoolPity: false);

            snap.PityMeters.Add(new EndfieldPityMeter
            {
                Label = "6★ 武器保底",
                ValueText = $"{snap.Pity_6} / 40",
                Progress = Math.Clamp(snap.Pity_6 / 40.0, 0, 1),
                IsWarning = snap.Pity_6 >= 30,
            });

            if (!isConstant)
            {
                bool hasUpMeta = poolInfos.TryGetValue(poolId, out var pInfo) && pInfo.Up6IdList.Count > 0;
                bool gotUp = hasUpMeta && poolItems.Any(x => x.Rarity == 6 && pInfo!.Up6IdList.Contains(x.ItemId, StringComparer.OrdinalIgnoreCase));
                if (gotUp)
                {
                    snap.PityMeters.Add(new EndfieldPityMeter
                    {
                        Label = "当期 UP 武器大保底",
                        ValueText = "已出当期 UP",
                        Progress = 1,
                        IsCompleted = true,
                    });
                }
                else
                {
                    int c80 = Math.Min(snap.PaidCount, 80);
                    snap.PityMeters.Add(new EndfieldPityMeter
                    {
                        Label = "当期 UP 武器大保底",
                        ValueText = $"{c80} / 80",
                        Progress = Math.Clamp(c80 / 80.0, 0, 1),
                        IsWarning = c80 >= 60,
                    });
                }

                string box100 = snap.PaidCount >= 100 ? "自选箱100✓" : $"自选箱{snap.PaidCount}/100";
                string gift180 = snap.PaidCount >= 180 ? "赠UP180✓" : $"赠UP{snap.PaidCount}/180";
                snap.MilestoneHint = $"单池累计（不继承）：{box100} · {gift180}";
            }

            subPools.Add(new EndfieldSubPoolOption
            {
                PoolId = poolId,
                DisplayName = $"{poolName} ({snap.Count}抽)",
                Snapshot = snap,
            });
        }

        // 添加「全部武器池汇总」选项
        var allSnap = BuildSnapshot(list, poolInfos, softPity: 30, hardPity: 40, hasUpPool: true, crossPoolPity: false);
        allSnap.MilestoneHint = $"共 {poolGroups.Count} 个武库申领池（各池保底独立，请切换单池查看精确水位）";
        subPools.Add(new EndfieldSubPoolOption
        {
            PoolId = "__ALL__",
            DisplayName = $"全部汇总 ({allSnap.Count}抽)",
            Snapshot = allSnap,
        });

        var card = new EndfieldGachaCardStats
        {
            PoolType = EndfieldGachaPoolType.Weapon,
            PoolTypeText = EndfieldGachaPoolType.GetDisplayName(EndfieldGachaPoolType.Weapon),
            SubPools = subPools,
        };
        card.SelectedSubPool = subPools[0];
        return card;
    }

    private static EndfieldGachaCardStats BuildPerPoolCharCard(
        string poolType,
        List<EndfieldGachaItemEx> list,
        Dictionary<string, EndfieldPoolInfo> poolInfos,
        int bigPityMax)
    {
        var subPools = new List<EndfieldSubPoolOption>();
        var poolGroups = list
            .GroupBy(x => x.PoolId, StringComparer.Ordinal)
            .OrderByDescending(g => g.Max(x => x.GachaTs))
            .ToList();

        foreach (var pg in poolGroups)
        {
            var poolItems = pg.ToList();
            string poolId = pg.Key;
            string poolName = poolItems.LastOrDefault(x => !string.IsNullOrWhiteSpace(x.PoolName))?.PoolName ?? poolId;
            var snap = BuildSnapshot(poolItems, poolInfos, softPity: 65, hardPity: 80, hasUpPool: true, crossPoolPity: false);

            snap.PityMeters.Add(new EndfieldPityMeter
            {
                Label = "6★ 保底（该池独立）",
                ValueText = $"{snap.Pity_6} / 80",
                Progress = Math.Clamp(snap.Pity_6 / 80.0, 0, 1),
                IsWarning = snap.Pity_6 >= 65,
            });

            if (bigPityMax > 0)
            {
                bool hasUpMeta = poolInfos.TryGetValue(poolId, out var pInfo) && pInfo.Up6IdList.Count > 0;
                bool gotUp = hasUpMeta && poolItems.Any(x => !x.IsFree && x.Rarity == 6 && pInfo!.Up6IdList.Contains(x.ItemId, StringComparer.OrdinalIgnoreCase));
                if (gotUp)
                {
                    snap.PityMeters.Add(new EndfieldPityMeter
                    {
                        Label = "UP 大保底",
                        ValueText = "已出当期 UP",
                        Progress = 1,
                        IsCompleted = true,
                    });
                }
                else
                {
                    int c = Math.Min(snap.PaidCount, bigPityMax);
                    snap.PityMeters.Add(new EndfieldPityMeter
                    {
                        Label = "UP 大保底",
                        ValueText = $"{c} / {bigPityMax}",
                        Progress = Math.Clamp(c / (double)bigPityMax, 0, 1),
                        IsWarning = c >= 90,
                    });
                }
            }

            subPools.Add(new EndfieldSubPoolOption
            {
                PoolId = poolId,
                DisplayName = $"{poolName} ({snap.Count}抽)",
                Snapshot = snap,
            });
        }

        if (poolGroups.Count > 1)
        {
            var allSnap = BuildSnapshot(list, poolInfos, softPity: 65, hardPity: 80, hasUpPool: true, crossPoolPity: false);
            subPools.Add(new EndfieldSubPoolOption
            {
                PoolId = "__ALL__",
                DisplayName = $"全部汇总 ({allSnap.Count}抽)",
                Snapshot = allSnap,
            });
        }

        var card = new EndfieldGachaCardStats
        {
            PoolType = poolType,
            PoolTypeText = EndfieldGachaPoolType.GetDisplayName(poolType),
            SubPools = subPools,
        };
        card.SelectedSubPool = subPools[0];
        return card;
    }

    private static EndfieldGachaCardSnapshot BuildSnapshot(
        List<EndfieldGachaItemEx> source,
        Dictionary<string, EndfieldPoolInfo> poolInfos,
        int softPity,
        int hardPity,
        bool hasUpPool,
        bool crossPoolPity)
    {
        var list = source.Select(CloneItem).ToList();
        int pity6 = 0;
        int pity5 = 0;
        int index = 0;
        string? lastPoolId = null;

        foreach (var item in list)
        {
            if (!crossPoolPity && lastPoolId is not null && !string.Equals(lastPoolId, item.PoolId, StringComparison.Ordinal))
            {
                pity6 = 0;
                pity5 = 0;
            }
            lastPoolId = item.PoolId;

            item.Index = ++index;
            item.SoftPity = softPity;
            item.HardPity = hardPity;

            if (!item.IsFree)
            {
                pity6++;
                pity5++;
            }

            if (item.Rarity == 6)
            {
                item.Pity = item.IsFree ? 0 : pity6;
                item.HasUpItem = hasUpPool;
                if (hasUpPool && poolInfos.TryGetValue(item.PoolId, out var pInfo) && pInfo.Up6IdList.Count > 0)
                {
                    item.IsUp = pInfo.Up6IdList.Contains(item.ItemId, StringComparer.OrdinalIgnoreCase);
                }
                if (!item.IsFree)
                {
                    pity6 = 0;
                    pity5 = 0;
                }
            }
            else if (item.Rarity == 5)
            {
                item.Pity = item.IsFree ? 0 : pity5;
                if (!item.IsFree)
                {
                    pity5 = 0;
                }
            }
        }

        int paidCount = list.Count(x => !x.IsFree);
        int freeCount = list.Count - paidCount;
        int count6 = list.Count(x => x.Rarity == 6);
        int count6Paid = list.Count(x => x.Rarity == 6 && !x.IsFree);
        int count6Up = list.Count(x => x.Rarity == 6 && !x.IsFree && x.IsUp);
        int count5 = list.Count(x => x.Rarity == 5);
        int count4 = list.Count(x => x.Rarity <= 4);

        var snapshot = new EndfieldGachaCardSnapshot
        {
            Count = list.Count,
            PaidCount = paidCount,
            FreeCount = freeCount,
            Pity_6 = pity6,
            Pity_5 = pity5,
            StartTime = list[0].Time,
            EndTime = list[^1].Time,
            Count_6 = count6,
            Count_6_Paid = count6Paid,
            Count_6_Up = count6Up,
            Count_5 = count5,
            Count_4 = count4,
            Ratio_6 = list.Count > 0 ? (double)count6 / list.Count : 0,
            Ratio_5 = list.Count > 0 ? (double)count5 / list.Count : 0,
            Ratio_4 = list.Count > 0 ? (double)count4 / list.Count : 0,
            Average_6 = count6Paid > 0 ? (double)(paidCount - pity6) / count6Paid : 0,
            Average_6_Up = count6Up > 0 ? (double)(paidCount - pity6) / count6Up : 0,
            List_6 = list.Where(x => x.Rarity == 6).Reverse().ToList(),
            List_5 = list.Where(x => x.Rarity == 5).Reverse().ToList(),
        };

        // 顶部插入「保底中」占位行（同 Starward 原神/星铁/绝区零卡片样式）
        snapshot.List_6.Insert(0, new EndfieldGachaItemEx
        {
            ItemName = Lang.GachaStatsCard_Pity,
            Pity = pity6,
            SoftPity = softPity,
            HardPity = hardPity,
            Time = list[^1].Time,
            PoolName = list[^1].PoolName,
            HasUpItem = hasUpPool,
            IsPityPlaceholder = true,
        });
        snapshot.List_5.Insert(0, new EndfieldGachaItemEx
        {
            ItemName = Lang.GachaStatsCard_Pity,
            Pity = pity5,
            SoftPity = 8,
            HardPity = 10,
            Time = list[^1].Time,
            PoolName = list[^1].PoolName,
            IsPityPlaceholder = true,
        });

        return snapshot;
    }

    private static EndfieldGachaItemEx CloneItem(EndfieldGachaItemEx x) => new()
    {
        Uid = x.Uid,
        RecordCategory = x.RecordCategory,
        SeqId = x.SeqId,
        PoolType = x.PoolType,
        PoolId = x.PoolId,
        PoolName = x.PoolName,
        ItemId = x.ItemId,
        ItemName = x.ItemName,
        ItemType = x.ItemType,
        Rarity = x.Rarity,
        IsNew = x.IsNew,
        IsFree = x.IsFree,
        Kind = x.Kind,
        PoolVersion = x.PoolVersion,
        GachaTs = x.GachaTs,
        Time = x.Time,
        Lang = x.Lang,
        Icon = x.Icon,
    };

    #endregion

    #region Import & Export

    public async Task ExportGachaLogAsync(string uid, string file, string format)
    {
        using var dapper = DatabaseService.CreateConnection();
        var list = dapper.Query<EndfieldGachaItem>("SELECT * FROM EndfieldGachaItem WHERE Uid = @uid ORDER BY GachaTs, SeqId;", new { uid }).ToList();
        var account = GetAccount(uid);

        if (string.Equals(format, "excel", StringComparison.OrdinalIgnoreCase))
        {
            var rows = list.Select(x => new
            {
                时间 = x.Time.ToString("yyyy-MM-dd HH:mm:ss"),
                名称 = x.ItemName,
                类别 = x.ItemType,
                星级 = x.Rarity,
                卡池类型 = EndfieldGachaPoolType.GetDisplayName(x.PoolType),
                卡池名称 = x.PoolName,
                免费 = x.IsFree ? "是" : "否",
                新获得 = x.IsNew ? "是" : "否",
                序号 = x.SeqId,
            }).ToList();
            await MiniExcel.SaveAsAsync(file, rows, overwriteFile: true).ConfigureAwait(false);
        }
        else
        {
            var payload = new EndfieldExportFile
            {
                Info = new EndfieldExportInfo
                {
                    Uid = uid,
                    Nickname = account?.Nickname ?? uid,
                    ServerId = account?.ServerId ?? "1",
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
        var payload = JsonSerializer.Deserialize<EndfieldExportFile>(json, AppConfig.JsonSerializerOptions);
        if (payload?.List is null || payload.List.Count == 0)
        {
            throw new InvalidDataException("导入文件中未包含有效的终末地寻访记录。");
        }
        string uid = payload.Info?.Uid ?? payload.List.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.Uid))?.Uid ?? string.Empty;
        if (string.IsNullOrWhiteSpace(uid))
        {
            throw new InvalidDataException("导入文件中缺少账号 Uid。");
        }
        foreach (var item in payload.List)
        {
            if (string.IsNullOrWhiteSpace(item.Uid))
            {
                item.Uid = uid;
            }
            if (item.Time == default && item.GachaTs > 0)
            {
                item.Time = DateTimeOffset.FromUnixTimeMilliseconds(item.GachaTs).ToLocalTime().DateTime;
            }
        }
        int count = InsertGachaItems(payload.List);
        UpsertAccount(new EndfieldGachaAccount
        {
            Uid = uid,
            Nickname = payload.Info?.Nickname ?? uid,
            ServerId = payload.Info?.ServerId ?? "1",
            ServerName = "官服",
            CachedUrl = GetAccount(uid)?.CachedUrl ?? string.Empty,
            UpdateTime = DateTime.Now,
        });
        return (uid, count);
    }

    private sealed class EndfieldExportFile
    {
        public EndfieldExportInfo? Info { get; set; }

        public List<EndfieldGachaItem> List { get; set; } = [];
    }

    private sealed class EndfieldExportInfo
    {
        public string Uid { get; set; } = string.Empty;

        public string Nickname { get; set; } = string.Empty;

        public string ServerId { get; set; } = "1";

        public string ExportTime { get; set; } = string.Empty;

        public string ExportApp { get; set; } = "Starward";

        public string ExportAppVersion { get; set; } = string.Empty;
    }

    #endregion
}
