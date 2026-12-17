using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Org;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

/// <summary>組織・グループ・利用者のツリー（Issue #96）。</summary>
public sealed class OrgTreeTests
{
    // 組織 1・2（2 は無効）。グループ 10（親）→ 11（子）→ 12（孫）。13 ↔ 14 は循環。15 は無効。
    private static OrgTree Tree(
        IEnumerable<GroupMemberRow>? members = null,
        IEnumerable<GroupChild>? children = null,
        IEnumerable<PermissionRow>? permissions = null) =>
        new(new OrgData(
            [new DeptInfo(1, "d1", "営業", false), new DeptInfo(2, "d2", "開発", true)],
            [
                new GroupInfo(10, "全社", false),
                new GroupInfo(11, "東日本", false),
                new GroupInfo(12, "東京", false),
                new GroupInfo(13, "循環A", false),
                new GroupInfo(14, "循環B", false),
                new GroupInfo(15, "旧グループ", true),
            ],
            [
                new UserInfo(1, "alice", "アリス", 1, false),
                new UserInfo(2, "bob", "ボブ", 1, true),
                new UserInfo(3, "carol", "キャロル", 0, false),
                new UserInfo(4, "dave", "デイブ", 99, false),
            ],
            [.. members ?? []],
            [.. children ?? [new GroupChild(10, 11), new GroupChild(11, 12), new GroupChild(13, 14), new GroupChild(14, 13)]],
            [.. permissions ?? []]));

    [Fact]
    public void 組織は階層がなく_所属なしと_見つからない組織を_最後に分けて並べる()
    {
        var tree = Tree().Depts();

        Assert.Equal(["dept", "dept", "none", "missing"], tree.Nodes.Select(n => n.Kind));
        var sales = tree.Nodes[0];
        Assert.Equal((1, 2, 1), (sales.Id, sales.Users, sales.ActiveUsers));
        Assert.Equal((2, 0, 0), (tree.Nodes[1].Id, tree.Nodes[1].Users, tree.Nodes[1].ActiveUsers));
        Assert.True(tree.Nodes[1].Disabled);
        Assert.Equal(1, tree.Nodes[2].Users);
        Assert.Equal(1, tree.Nodes[3].Users);
        Assert.Equal(4, tree.Users);
    }

    [Fact]
    public void 組織の下の利用者は_無効の別を保つ_存在しない組織は見つからない扱い()
    {
        var tree = Tree();

        var users = tree.UsersOfDept(1);
        Assert.Equal(["アリス", "ボブ"], users.Users.Select(u => u.Name));
        Assert.Equal([false, true], users.Users.Select(u => u.Disabled));
        Assert.Equal("carol", tree.UsersOfDept(0).Users.Single().LoginId);
        Assert.Equal("dave", tree.UsersOfDept(-1).Users.Single().LoginId);
        Assert.Throws<ArgumentException>(() => tree.UsersOfDept(500));
    }

    [Fact]
    public void グループの1段目は_親のないものと_循環でどこからも辿れないものだけ()
    {
        var roots = Tree().Groups().Roots;

        Assert.Equal([10, 13, 15], roots.Select(r => r.GroupId).Order());
        Assert.True(roots.Single(r => r.GroupId == 13).InCycle);
        Assert.False(roots.Single(r => r.GroupId == 10).InCycle);
        Assert.True(roots.Single(r => r.GroupId == 15).Disabled);
    }

    [Fact]
    public void 循環のグループは_1段ずつ開き_子に自分の親が現れる()
    {
        var expansion = Tree().ExpandGroup(13);

        Assert.Equal(14, expansion.Children.Single().GroupId);
        Assert.True(expansion.Children.Single().InCycle);
        Assert.Equal(13, Tree().ExpandGroup(14).Children.Single().GroupId);
    }

    [Fact]
    public void グループの直接の構成員と_入れ子から複製された行は_分ける_管理者の印も保つ()
    {
        var tree = Tree(
            members:
            [
                new GroupMemberRow(10, 0, 1, false, true),
                new GroupMemberRow(10, 1, 0, false, false),
                new GroupMemberRow(10, 0, 2, true, false),
                new GroupMemberRow(10, 0, 77, false, false),
                new GroupMemberRow(11, 0, 2, false, false),
            ]);

        var expansion = tree.ExpandGroup(10);

        Assert.Equal([1, 77], expansion.Users.Select(u => u.UserId).Order());
        Assert.True(expansion.Users.Single(u => u.UserId == 1).Admin);
        Assert.True(expansion.Users.Single(u => u.UserId == 77).Missing);
        Assert.Equal([1], expansion.Depts.Select(d => d.DeptId));
        Assert.Equal([2], expansion.CopyUsers.Select(u => u.UserId));
        Assert.True(expansion.CopyUsers.Single().Disabled);
        Assert.Equal([11], expansion.Children.Select(c => c.GroupId));
        Assert.Equal(1, expansion.Group.NestedCopies);
        Assert.Equal(1, expansion.Group.Admins);
        Assert.Equal((2, 1), (expansion.Group.DirectUsers, expansion.Group.DirectDepts));
    }

    [Fact]
    public void 入れ子を含む構成員は_子グループが2つの親を持っても_複数の経路の利用者を1人と数え_組織は有効な利用者に展開する()
    {
        // 12 は、10 と 11 の両方の子（ひし形）。無効な 15 は、10 の子だが、構成員を渡さない
        var tree = Tree(
            children: [new GroupChild(10, 11), new GroupChild(10, 12), new GroupChild(11, 12), new GroupChild(10, 15)],
            members:
            [
                new GroupMemberRow(12, 0, 1, false, false),
                new GroupMemberRow(12, 1, 0, false, false),
                new GroupMemberRow(11, 0, 3, false, false),
                new GroupMemberRow(11, 0, 1, false, false),
                new GroupMemberRow(15, 0, 4, false, false),
                new GroupMemberRow(10, 0, 3, true, false),
                new GroupMemberRow(10, 0, 1, true, false),
                new GroupMemberRow(10, 1, 0, true, false),
            ]);

        var top = tree.ExpandGroup(10).Group;
        var mid = tree.ExpandGroup(11).Group;

        Assert.Equal((0, 2, 2), (top.DirectUsers, top.NestedGroups, top.NestedUsers));
        Assert.False(top.CopiesStale);
        Assert.Equal((2, 1, 2), (mid.DirectUsers, mid.NestedGroups, mid.NestedUsers));
        Assert.Equal(2, tree.ExpandGroup(12).Group.ParentGroups);
        Assert.Equal(3, tree.ExpandGroup(10).CopyUsersTotal + tree.ExpandGroup(10).CopyDeptsTotal);
        Assert.Empty(tree.ExpandGroup(10).Users);
    }

    [Fact]
    public void 構成員が0人のグループと_無効なグループの入れ子は_件数が0で_保存された複製が定義と違えば不一致()
    {
        var tree = Tree(
            children: [new GroupChild(15, 11), new GroupChild(10, 11)],
            members: [new GroupMemberRow(11, 0, 1, false, false), new GroupMemberRow(10, 0, 2, true, false)]);

        Assert.Equal((0, 0, 0), (tree.ExpandGroup(12).Group.DirectUsers, tree.ExpandGroup(12).Group.NestedGroups, tree.ExpandGroup(12).Group.NestedUsers));
        var disabled = tree.ExpandGroup(15).Group;
        Assert.Equal((0, 0, false), (disabled.NestedGroups, disabled.NestedUsers, disabled.CopiesStale));
        var stale = tree.ExpandGroup(10).Group;
        Assert.Equal((1, 1, true), (stale.NestedGroups, stale.NestedUsers, stale.CopiesStale));
    }

    [Fact]
    public void 循環のグループの入れ子を含む件数は_無限に数えず_自分も子孫に入る()
    {
        var node = Tree(members: [new GroupMemberRow(13, 0, 1, false, false), new GroupMemberRow(14, 0, 3, false, false)]).ExpandGroup(13).Group;

        Assert.True(node.InCycle);
        Assert.Equal((2, 2), (node.NestedGroups, node.NestedUsers));
    }

    [Fact]
    public void 入れ子の定義に有るが_見つからない子グループは_見つからない印で返す()
    {
        var expansion = Tree(children: [new GroupChild(10, 999)]).ExpandGroup(10);

        Assert.True(expansion.Children.Single().Missing);
    }

    [Fact]
    public void 詳細は_直接の構成員のグループと_権限の行があるサイトの数を返す_ゴミ箱は呼び出し側で除かれる()
    {
        var tree = Tree(
            members: [new GroupMemberRow(10, 0, 1, false, true), new GroupMemberRow(11, 0, 1, true, false)],
            permissions:
            [
                new PermissionRow(100, 0, 0, 1, 1),
                new PermissionRow(100, 0, 0, 1, 3),
                new PermissionRow(101, 0, 0, 1, 1),
                new PermissionRow(102, 0, 10, 0, 1),
                new PermissionRow(103, 1, 0, 0, 1),
            ]);

        var user = tree.Detail("user", 1);
        Assert.Equal(2, user.PermissionSites);
        Assert.Equal("営業", user.DeptName);
        var membership = Assert.Single(user.Memberships);
        Assert.Equal((10, true), (membership.GroupId, membership.Admin));
        Assert.Equal(1, tree.Detail("group", 10).PermissionSites);
        Assert.Equal(1, tree.Detail("dept", 1).PermissionSites);
        Assert.Equal(["全社"], tree.Detail("group", 11).ParentGroups);
        Assert.Contains(tree.Detail("group", 10).Notes, n => n.Contains("サイトの権限には効かない", StringComparison.Ordinal));
        Assert.Throws<ArgumentException>(() => tree.Detail("site", 1));
        Assert.Throws<ArgumentException>(() => tree.Detail("user", 500));
    }

    [Fact]
    public void 大量の構成員は_上限までを返し_合計は正しい()
    {
        var rows = Enumerable.Range(1000, OrgTree.Limit + 20).Select(i => new GroupMemberRow(10, 0, i, false, false));

        var expansion = Tree(members: rows).ExpandGroup(10);

        Assert.Equal(OrgTree.Limit, expansion.Users.Count);
        Assert.Equal(OrgTree.Limit + 20, expansion.UsersTotal);
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql)]
    [InlineData(DatabaseProvider.SqlServer)]
    [InlineData(DatabaseProvider.MySql)]
    public void 構成員の行のSQLは_SELECTだけ_Groupsに結合してテナントで絞る_秘密の列は読まない(DatabaseProvider provider)
    {
        var sql = new PleasanterSql(new PleasanterOptions(provider, "x", "a", 4));

        ReadOnlyGuard.EnsureSelectOnly(sql.GroupMemberRows);
        Assert.Contains("Admin", sql.GroupMemberRows, StringComparison.Ordinal);
        Assert.Matches(@"g\.\W?TenantId\W? = 4", sql.GroupMemberRows);
        Assert.Contains(" ORDER BY ", sql.GroupMemberRows, StringComparison.Ordinal);
        foreach (var query in new[] { sql.Users, sql.Depts, sql.Groups, sql.GroupMemberRows, sql.GroupChildren })
        {
            foreach (var secret in new[] { "Password", "ApiKey", "SecretKey", "SecondaryAuthenticationCode", "LastLoginTime", "Mail" })
            {
                Assert.DoesNotContain(secret, query, StringComparison.Ordinal);
            }
        }
    }
}
