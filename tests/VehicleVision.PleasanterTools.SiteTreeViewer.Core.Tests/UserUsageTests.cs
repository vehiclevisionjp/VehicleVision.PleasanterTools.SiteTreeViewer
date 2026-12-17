using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Usage;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class UserUsageTests
{
    private static readonly DateTime Now = new(2026, 6, 30, 12, 0, 0);

    private static UserUsageRow Row(
        int id,
        DateTime? last,
        int deptId = 10,
        bool disabled = false,
        bool lockout = false,
        DateTime? expiration = null,
        bool second = false,
        int logins = 1) =>
        new(id, $"u{id}", $"利用者{id}", deptId, disabled, lockout, 0, 0, last, logins, expiration, second);

    private static readonly DeptInfo[] Depts = [new(10, "D10", "営業部", false), new(20, "D20", "開発部", false)];

    [Fact]
    public void 日数のしきい値は_現在時刻から遡って判定する()
    {
        var rows = new[]
        {
            Row(1, Now.AddDays(-5)),
            Row(2, Now.AddDays(-60)),
            Row(3, Now.AddDays(-200)),
        };

        var report = UserUsageBuilder.Build(rows, Depts, Now, 30, 90);

        Assert.Equal(1, report.Metrics.RecentLogins);
        Assert.Equal(2, report.Metrics.LongLogins);
        Assert.Equal(0, report.Metrics.NeverLoggedIn);
        Assert.Equal([1, 2, 3], report.Users.Select(u => u.UserId));
    }

    [Theory]
    [MemberData(nameof(UnsetTimes))]
    public void 範囲外の時刻は_未設定として_ログインの記録がないに数える(DateTime? value)
    {
        var report = UserUsageBuilder.Build([Row(1, value, expiration: value)], Depts, Now, 30, 90);

        var user = Assert.Single(report.Users);
        Assert.True(user.NeverLoggedIn);
        Assert.Null(user.LastLoginTime);
        Assert.Null(user.PasswordExpirationTime);
        Assert.False(user.PasswordExpired);
        Assert.Equal(1, report.Metrics.NeverLoggedIn);
    }

    public static TheoryData<DateTime?> UnsetTimes() => new() { null, new DateTime(1899, 12, 31), new DateTime(2100, 1, 2) };

    [Fact]
    public void 指標は_無効な利用者を除いた有効な利用者で数える_無効は別に数える()
    {
        var rows = new[]
        {
            Row(1, Now.AddDays(-1), lockout: true, second: true),
            Row(2, null, expiration: Now.AddDays(-1)),
            Row(3, Now.AddDays(-1), disabled: true, lockout: true),
            Row(4, Now.AddDays(-1), expiration: Now.AddDays(1)),
        };

        var m = UserUsageBuilder.Build(rows, Depts, Now, 30, 90).Metrics;

        Assert.Equal(4, m.Total);
        Assert.Equal(3, m.Active);
        Assert.Equal(1, m.Disabled);
        Assert.Equal(1, m.Locked);
        Assert.Equal(1, m.PasswordExpired);
        Assert.Equal(1, m.SecondaryAuthentication);
        Assert.Equal(1, m.NeverLoggedIn);
    }

    [Fact]
    public void 記録がない利用者は末尾_ほかは最終ログインの新しい順()
    {
        var rows = new[] { Row(1, null), Row(2, Now.AddDays(-10)), Row(3, Now.AddDays(-1)) };

        var ids = UserUsageBuilder.Build(rows, Depts, Now, 30, 90).Users.Select(u => u.UserId);

        Assert.Equal([3, 2, 1], ids);
    }

    [Fact]
    public void 組織別は_有効な利用者だけを数え_組織なしを末尾に置く()
    {
        var rows = new[]
        {
            Row(1, Now.AddDays(-1), deptId: 20),
            Row(2, null, deptId: 10),
            Row(3, Now.AddDays(-1), deptId: 10, disabled: true),
            Row(4, Now.AddDays(-1), deptId: 0),
            Row(5, Now.AddDays(-1), deptId: 99),
        };

        var depts = UserUsageBuilder.Build(rows, Depts, Now, 30, 90).Depts;

        Assert.Equal(["営業部", "開発部", "（組織 99）", "（組織なし）"], depts.Select(d => d.DeptName));
        Assert.Equal(1, depts[0].Active);
        Assert.Equal(1, depts[0].NeverLoggedIn);
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(30, 0)]
    [InlineData(3651, 30)]
    public void 日数の範囲外は拒否する(int recent, int @long) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => UserUsageBuilder.Build([], Depts, Now, recent, @long));

    [Fact]
    public void 使用状況のSQLは_列を明示し_秘密の列を読まず_ガードを通る()
    {
        foreach (var provider in new[] { DatabaseProvider.PostgreSql, DatabaseProvider.SqlServer, DatabaseProvider.MySql })
        {
            var sql = new PleasanterSql(new PleasanterOptions(provider, "x", "pleasanter", 1)).UserUsages;

            Assert.DoesNotContain("*", sql, StringComparison.Ordinal);
            foreach (var secret in new[] { "Password", "ApiKey", "SecretKey", "SecondaryAuthenticationCode", "SessionGuid", "Comments", "Body" })
            {
                Assert.DoesNotMatch($@"\b{secret}\b", sql);
            }

            Assert.Contains("LastLoginTime", sql, StringComparison.Ordinal);
            ReadOnlyGuard.EnsureSelectOnly(sql);
        }
    }
}
