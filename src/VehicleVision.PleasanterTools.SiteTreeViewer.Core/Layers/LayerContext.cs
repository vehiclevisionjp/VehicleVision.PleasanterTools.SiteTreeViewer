using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>
/// 1 回の要求のあいだ、読んだデータを使い回す（同じ要求の中で、複数の部品が同じ表を読み直さないため）。
/// 読むのは、実際に求められた時だけ。
/// </summary>
public sealed class LayerContext
{
    private readonly IPleasanterReader _reader;
    private readonly Dictionary<string, Task> _cache = new(StringComparer.Ordinal);

    public LayerContext(IPleasanterReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        _reader = reader;
    }

    /// <summary>この要求の読み取り（複数テナントでは、要求したテナントだけを読むもの）。</summary>
    public IPleasanterReader Reader => _reader;

    public Task<IReadOnlyList<SiteNode>> SitesAsync(CancellationToken ct) => Once("sites", () => _reader.GetSitesAsync(ct));

    public Task<IReadOnlyList<SiteInheritance>> InheritancesAsync(CancellationToken ct) => Once("inheritances", () => _reader.GetInheritancesAsync(ct));

    public Task<IReadOnlyList<PermissionRow>> PermissionsAsync(CancellationToken ct) => Once("permissions", () => _reader.GetSitePermissionsAsync(ct));

    public Task<IReadOnlyList<SitePublish>> PublishAsync(CancellationToken ct) => Once("publish", () => PublishReader().GetSitePublishAsync(ct));

    public Task<IReadOnlyList<SiteApiCount>> SiteApiCountsAsync(CancellationToken ct) =>
        Once("apicounts", () => (_reader as ISiteApiCountReader ?? throw new InvalidOperationException("The reader cannot read the API counts.")).GetSiteApiCountsAsync(ct));

    public Task<IReadOnlyList<SiteSettingsRaw>> ScriptCandidatesAsync(CancellationToken ct) =>
        Once("scripts", () => (_reader as ISiteScriptReader ?? throw new InvalidOperationException("The reader cannot read the scripts.")).GetScriptCandidatesAsync(ct));

    public Task<IReadOnlyList<SiteStateRow>> SiteStatesAsync(CancellationToken ct) =>
        Once("sitestates", () => StateReader().GetSiteStatesAsync(ct));

    public Task<IReadOnlyList<SiteSettingsRaw>> SiteStateSettingsAsync(CancellationToken ct) =>
        Once("sitestatesettings", () => StateReader().GetSiteStateSettingsCandidatesAsync(ct));

    private ISiteStateReader StateReader() =>
        _reader as ISiteStateReader ?? throw new InvalidOperationException("The reader cannot read the site states.");
    public Task<IReadOnlyList<SiteStamp>> SiteStampsAsync(CancellationToken ct) =>
        Once("stamps", () => (_reader as ISiteStampReader ?? throw new InvalidOperationException("The reader cannot read the creators.")).GetSiteStampsAsync(ct));
    public Task<IReadOnlyList<SiteSettingsRaw>> SettingsPresenceCandidatesAsync(CancellationToken ct) =>
        Once("settingspresence", () => (_reader as ISiteSettingsPresenceReader ?? throw new InvalidOperationException("The reader cannot read the settings presence.")).GetSettingsPresenceCandidatesAsync(ct));
    public Task<IReadOnlyList<SiteSettingsRaw>> AggregateCandidatesAsync(CancellationToken ct) =>
        Once("aggregate", () => (_reader as ISiteAggregateReader ?? throw new InvalidOperationException("The reader cannot read the aggregates.")).GetAggregateCandidatesAsync(ct));

    public Task<IReadOnlyList<DeptInfo>> DeptsAsync(CancellationToken ct) => Once("depts", () => _reader.GetDeptsAsync(ct));

    public Task<IReadOnlyList<GroupInfo>> GroupsAsync(CancellationToken ct) => Once("groups", () => _reader.GetGroupsAsync(ct));

    public Task<IReadOnlyList<UserInfo>> UsersAsync(CancellationToken ct) => Once("users", () => _reader.GetUsersAsync(ct));

    public Task<IReadOnlyList<GroupMember>> GroupMembersAsync(CancellationToken ct) => Once("members", () => _reader.GetGroupMembersAsync(ct));

    private ISitePublishReader PublishReader() =>
        _reader as ISitePublishReader ?? throw new InvalidOperationException("The reader cannot read the publish setting.");

    private Task<T> Once<T>(string key, Func<Task<T>> load)
    {
        lock (_cache)
        {
            if (!_cache.TryGetValue(key, out var task))
            {
                task = load();
                _cache[key] = task;
            }

            return (Task<T>)task;
        }
    }
}
