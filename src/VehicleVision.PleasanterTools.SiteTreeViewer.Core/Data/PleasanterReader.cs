using System.Data.Common;
using Dapper;
using VehicleVision.PleasanterTools.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>
/// Pleasanter の DB を読む実装。呼び出しごとに接続を開き、<b>読み取り専用のトランザクション</b>の中で SELECT だけを発行する。
/// </summary>
public sealed partial class PleasanterReader : IPleasanterReader, IPleasanterAccessReader, IOperatorKeyReader, ISitePublishReader, ISiteScriptReader, ISiteApiCountReader, ISiteVolumeReader, IRecordPermissionReader, IColumnAccessReader, ISiteStateReader, ISiteStampReader, ISiteSettingsPresenceReader, ISiteAggregateReader, IUserUsageReader, IOrgTreeReader
{
    private readonly DbConnectionFactory _factory;
    private readonly PleasanterSql _sql;
    private readonly PleasanterOptions _options;

    public PleasanterReader(PleasanterOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _sql = new PleasanterSql(options);
        _factory = new DbConnectionFactory(options.Provider, options.ConnectionString);
    }

    public Task<IReadOnlyList<SiteNode>> GetSitesAsync(CancellationToken cancellationToken) =>
        QueryAsync<SiteNode>(_sql.Sites, null, cancellationToken);

    public Task<IReadOnlyList<SiteInheritance>> GetInheritancesAsync(CancellationToken cancellationToken) =>
        QueryAsync<SiteInheritance>(_sql.Inheritances, null, cancellationToken);

    public Task<IReadOnlyList<PermissionRow>> GetSitePermissionsAsync(CancellationToken cancellationToken) =>
        QueryAsync<PermissionRow>(_sql.SitePermissions, null, cancellationToken);

    public Task<IReadOnlyList<SiteStamp>> GetSiteStampsAsync(CancellationToken cancellationToken) =>
        QueryAsync<SiteStamp>(_sql.SiteStamps, null, cancellationToken);

    public Task<IReadOnlyList<DeptInfo>> GetDeptsAsync(CancellationToken cancellationToken) =>
        QueryAsync<DeptInfo>(_sql.Depts, null, cancellationToken);

    public Task<IReadOnlyList<GroupInfo>> GetGroupsAsync(CancellationToken cancellationToken) =>
        QueryAsync<GroupInfo>(_sql.Groups, null, cancellationToken);

    public Task<IReadOnlyList<UserInfo>> GetUsersAsync(CancellationToken cancellationToken) =>
        QueryAsync<UserInfo>(_sql.Users, null, cancellationToken);

    public Task<IReadOnlyList<Usage.UserUsageRow>> GetUserUsagesAsync(CancellationToken cancellationToken) =>
        QueryAsync<Usage.UserUsageRow>(_sql.UserUsages, null, cancellationToken);

    /// <inheritdoc />
    public async Task<Writing.OperatorApiKey?> FindApiKeyAsync(string loginId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loginId);
        var rows = await QueryAsync<string?>(_sql.OperatorApiKey, new { loginId }, cancellationToken).ConfigureAwait(false);
        // 1 行だけ（ログイン ID は一意）。複数行・空のキーは、使えないものとして扱う
        return rows.Count == 1 && !string.IsNullOrWhiteSpace(rows[0]) ? new Writing.OperatorApiKey(rows[0]!) : null;
    }

    public Task<IReadOnlyList<GroupMember>> GetGroupMembersAsync(CancellationToken cancellationToken) =>
        QueryAsync<GroupMember>(_sql.GroupMembers, null, cancellationToken);

    public Task<IReadOnlyList<GroupChild>> GetGroupChildrenAsync(CancellationToken cancellationToken) =>
        QueryAsync<GroupChild>(_sql.GroupChildren, null, cancellationToken);

    public Task<IReadOnlyList<Org.GroupMemberRow>> GetGroupMemberRowsAsync(CancellationToken cancellationToken) =>
        QueryAsync<Org.GroupMemberRow>(_sql.GroupMemberRows, null, cancellationToken);

    public Task<IReadOnlyList<TenantInfo>> GetTenantsAsync(CancellationToken cancellationToken) =>
        QueryAsync<TenantInfo>(_sql.Tenants, null, cancellationToken);

    /// <summary>同じ接続で、別のテナント（<c>null</c> なら絞らない）だけを読む読み取りを返す。</summary>
    public PleasanterReader ForTenant(int? tenantId) =>
        tenantId == _options.TenantId ? this : new PleasanterReader(_options with { TenantId = tenantId });

    public Task<IReadOnlyList<SitePublish>> GetSitePublishAsync(CancellationToken cancellationToken) =>
        QueryAsync<SitePublish>(_sql.SitePublish, null, cancellationToken);

    public async Task<IReadOnlyList<RecordPermissionSummary>> GetRecordPermissionSummariesAsync(CancellationToken cancellationToken) =>
        ToSummaries(await QueryAsync<RecordPermissionRow>(_sql.RecordPermissionSummaries, null, cancellationToken));

    public async Task<IReadOnlyList<RecordPermissionSummary>> GetTrashedRecordPermissionSummariesAsync(CancellationToken cancellationToken) =>
        ToSummaries(await QueryAsync<RecordPermissionRow>(_sql.TrashedRecordPermissionSummaries, null, cancellationToken));

    // COUNT の型は DB で異なる（SQL Server は int、他は bigint）ため、プロパティ経由で long に揃える。
    private static IReadOnlyList<RecordPermissionSummary> ToSummaries(IReadOnlyList<RecordPermissionRow> rows) =>
        rows.Select(r => new RecordPermissionSummary(r.SiteId, r.RecordCount, r.PermissionCount, r.AllUsersCount)).ToList();

    private sealed class RecordPermissionRow
    {
        public long SiteId { get; set; }
        public long RecordCount { get; set; }
        public long PermissionCount { get; set; }
        public long AllUsersCount { get; set; }
    }

    public Task<IReadOnlyList<SiteSettingsRaw>> GetLinkCandidatesAsync(CancellationToken cancellationToken) =>
        QueryAsync<SiteSettingsRaw>(_sql.LinkCandidates, null, cancellationToken);

    public Task<IReadOnlyList<SiteApiCount>> GetSiteApiCountsAsync(CancellationToken cancellationToken) =>
        QueryAsync<SiteApiCount>(_sql.SiteApiCounts, null, cancellationToken);

    public Task<IReadOnlyList<SiteSettingsRaw>> GetScriptCandidatesAsync(CancellationToken cancellationToken) =>
        QueryAsync<SiteSettingsRaw>(_sql.ScriptCandidates, null, cancellationToken);
    public Task<IReadOnlyList<SiteSettingsRaw>> GetAggregateCandidatesAsync(CancellationToken cancellationToken) =>
        QueryAsync<SiteSettingsRaw>(_sql.AggregateCandidates, null, cancellationToken);

    public Task<IReadOnlyList<SiteSettingsRaw>> GetColumnAccessCandidatesAsync(CancellationToken cancellationToken) =>
        QueryAsync<SiteSettingsRaw>(_sql.ColumnAccessCandidates, null, cancellationToken);

    public Task<IReadOnlyList<SiteStateRow>> GetSiteStatesAsync(CancellationToken cancellationToken) =>
        QueryAsync<SiteStateRow>(_sql.SiteStates, null, cancellationToken);

    public Task<IReadOnlyList<SiteSettingsRaw>> GetSiteStateSettingsCandidatesAsync(CancellationToken cancellationToken) =>
        QueryAsync<SiteSettingsRaw>(_sql.SiteStateSettingsCandidates, null, cancellationToken);
    public Task<IReadOnlyList<SiteSettingsRaw>> GetSettingsPresenceCandidatesAsync(CancellationToken cancellationToken) =>
        QueryAsync<SiteSettingsRaw>(_sql.SettingsPresenceCandidates, null, cancellationToken);

    /// <summary>削除済みサイトの検索は、パラメータ数の上限（SQL Server は 2,100）を超えないよう、分けて引く。</summary>
    private const int DeletedSiteBatchSize = 1000;

    public async Task<IReadOnlySet<long>> GetDeletedSiteIdsAsync(
        IReadOnlyCollection<long> siteIds,
        CancellationToken cancellationToken) =>
        (await GetDeletedSitesAsync(siteIds, cancellationToken).ConfigureAwait(false)).Select(d => d.SiteId).ToHashSet();

    public async Task<IReadOnlyList<Trash.DeletedSite>> GetDeletedSitesAsync(
        IReadOnlyCollection<long> siteIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(siteIds);
        var result = new List<Trash.DeletedSite>();
        foreach (var batch in siteIds.Distinct().Chunk(DeletedSiteBatchSize))
        {
            result.AddRange(await QueryAsync<Trash.DeletedSite>(_sql.DeletedSites, new { ids = batch }, cancellationToken).ConfigureAwait(false));
        }

        return result;
    }

    /// <summary>接続できるかを確かめる（起動時の案内用）。成功すれば <c>null</c>、失敗すれば接続文字列を含まない説明を返す。</summary>
    public async Task<string?> CheckConnectionAsync(CancellationToken cancellationToken)
    {
        try
        {
            await QueryAsync<int>(_sql.Probe, null, cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (OperationCanceledException)
        {
            return "Timed out";
        }
        catch (DbException ex)
        {
            // ドライバの文言にパスワード・接続文字列は含まれないが、型名と文言だけに絞る
            return $"{ex.GetType().Name}: {ex.Message}";
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or TimeoutException or System.Net.Sockets.SocketException)
        {
            return ex.GetType().Name;
        }
    }

    private async Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? parameters, CancellationToken cancellationToken)
    {
        ReadOnlyGuard.EnsureSelectOnly(sql);
        await using DbConnection connection = _factory.Create();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var begin = ReadOnlyGuard.BeginReadOnly(_options.Provider);
        if (_options.Provider is DatabaseProvider.MySql)
        {
            // MySQL は、トランザクションの中で READ ONLY を設定できない。READ ONLY の開始そのものを発行する
            await connection.ExecuteAsync(new CommandDefinition(begin!, cancellationToken: cancellationToken)).ConfigureAwait(false);
            try
            {
                var found = await connection.QueryAsync<T>(new CommandDefinition(sql, parameters, cancellationToken: cancellationToken)).ConfigureAwait(false);
                return found.AsList();
            }
            finally
            {
                await connection.ExecuteAsync(new CommandDefinition("ROLLBACK", cancellationToken: CancellationToken.None)).ConfigureAwait(false);
            }
        }

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (begin is not null)
        {
            // 万一、SELECT 以外が混ざっても書き込めないよう、DB 側でも読み取り専用にする（SQL Server には、この仕組みがない）
            await connection.ExecuteAsync(new CommandDefinition(begin, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        var rows = await connection.QueryAsync<T>(new CommandDefinition(
            sql,
            parameters,
            transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.AsList();
    }
}
