using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

/// <summary>DB を使わないテスト用の読み取り。何を読んだかを記録する。</summary>
internal sealed class FakeReader : IPleasanterReader, ISitePublishReader
{
    public List<string> Calls { get; } = [];

    private Task<IReadOnlyList<T>> Rec<T>(string name, IReadOnlyList<T> value)
    {
        lock (Calls)
        {
            Calls.Add(name);
        }

        return Task.FromResult(value);
    }

    public Task<IReadOnlyList<SiteNode>> GetSitesAsync(CancellationToken cancellationToken) =>
        Rec<SiteNode>("sites", [new(1, 0, "a", "Sites")]);

    public Task<IReadOnlyList<SiteInheritance>> GetInheritancesAsync(CancellationToken cancellationToken) =>
        Rec<SiteInheritance>("inheritances", [new(1, 1)]);

    public Task<IReadOnlyList<PermissionRow>> GetSitePermissionsAsync(CancellationToken cancellationToken) =>
        Rec<PermissionRow>("permissions", []);

    public Task<IReadOnlyList<DeptInfo>> GetDeptsAsync(CancellationToken cancellationToken) => Rec<DeptInfo>("depts", []);

    public Task<IReadOnlyList<GroupInfo>> GetGroupsAsync(CancellationToken cancellationToken) => Rec<GroupInfo>("groups", []);

    public Task<IReadOnlyList<UserInfo>> GetUsersAsync(CancellationToken cancellationToken) => Rec<UserInfo>("users", []);

    public Task<IReadOnlyList<GroupMember>> GetGroupMembersAsync(CancellationToken cancellationToken) => Rec<GroupMember>("members", []);

    public Task<IReadOnlyList<SiteSettingsRaw>> GetLinkCandidatesAsync(CancellationToken cancellationToken) => Rec<SiteSettingsRaw>("links", []);

    public Task<IReadOnlyList<SitePublish>> GetSitePublishAsync(CancellationToken cancellationToken) => Rec<SitePublish>("publish", []);

    public Task<IReadOnlySet<long>> GetDeletedSiteIdsAsync(IReadOnlyCollection<long> siteIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlySet<long>>(new HashSet<long>());
}
