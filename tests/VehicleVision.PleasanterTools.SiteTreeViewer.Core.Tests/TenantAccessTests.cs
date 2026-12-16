using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

/// <summary>複数テナントの切り替えで、見てよいテナントの範囲。安全側（見せない）に倒す。</summary>
public sealed class TenantAccessTests
{
    private static PleasanterOptions Options(int? tenant = null, params int[] tenants) =>
        new(DatabaseProvider.PostgreSql, "Host=x", "s", tenant, tenants.Length == 0 ? null : tenants);

    [Fact]
    public void 方式1_Pleasanterのログインは_設定した1テナントだけで_切り替えられない()
    {
        var allowed = TenantAccess.Allowed(Options(1, 1, 2, 3), authEnabled: true, viaPleasanter: true);
        Assert.Equal([1], allowed);
        Assert.Equal(TenantChoiceStatus.Forbidden, TenantAccess.Resolve(Options(1, 1, 2, 3), allowed, "2").Status);
        Assert.Equal(new TenantChoice(TenantChoiceStatus.Ok, 1), TenantAccess.Resolve(Options(1, 1, 2, 3), allowed, null));
        Assert.Empty(TenantAccess.Allowed(Options(null, 1, 2), authEnabled: true, viaPleasanter: true)!); // 設定がなければ、何も見せない
    }

    [Fact]
    public void 方式2_3は_明示したテナントだけ_指定がなければ見せない()
    {
        Assert.Equal([1, 2], TenantAccess.Allowed(Options(1, 1, 2), authEnabled: true, viaPleasanter: false));
        Assert.Equal([5], TenantAccess.Allowed(Options(5), authEnabled: true, viaPleasanter: false));
        Assert.Empty(TenantAccess.Allowed(Options(), authEnabled: true, viaPleasanter: false)!);
        Assert.NotNull(TenantAccess.StartupError(Options(), authEnabled: true));
        Assert.Null(TenantAccess.StartupError(Options(1), authEnabled: true));
        Assert.Null(TenantAccess.StartupError(Options(null, 1, 2), authEnabled: true));
        Assert.Null(TenantAccess.StartupError(Options(), authEnabled: false));
    }

    [Fact]
    public void 認証なしの開発用は_指定がなければ制限しない()
    {
        Assert.Null(TenantAccess.Allowed(Options(), authEnabled: false, viaPleasanter: false));
        Assert.Equal([1, 2], TenantAccess.Allowed(Options(1, 1, 2), authEnabled: false, viaPleasanter: false));
    }

    [Fact]
    public void 要求されたテナントは_許可の範囲だけ_数値でなければ不正()
    {
        var options = Options(1, 1, 2);
        IReadOnlyList<int> allowed = [1, 2];
        Assert.Equal(new TenantChoice(TenantChoiceStatus.Ok, 2), TenantAccess.Resolve(options, allowed, "2"));
        Assert.Equal(TenantChoiceStatus.Forbidden, TenantAccess.Resolve(options, allowed, "3").Status);
        Assert.Equal(TenantChoiceStatus.Invalid, TenantAccess.Resolve(options, allowed, "x").Status);
        Assert.Equal(TenantChoiceStatus.Invalid, TenantAccess.Resolve(options, allowed, "-1").Status);
        Assert.Equal(new TenantChoice(TenantChoiceStatus.Ok, 1), TenantAccess.Resolve(options, allowed, string.Empty));
        Assert.Equal(new TenantChoice(TenantChoiceStatus.Ok, 7), TenantAccess.Resolve(Options(), null, "7"));
        Assert.Equal(new TenantChoice(TenantChoiceStatus.Ok, null), TenantAccess.Resolve(Options(), null, null));
        Assert.Equal(TenantChoiceStatus.Forbidden, TenantAccess.Resolve(Options(), [], null).Status);
        // 既定のテナントが許可の外なら、許可の先頭
        Assert.Equal(new TenantChoice(TenantChoiceStatus.Ok, 4), TenantAccess.Resolve(Options(1, 1, 4), [4], null));
    }

    [Fact]
    public void 設定の読み取り_テナントの一覧は数値だけで_既定は一覧に含める()
    {
        string? Get(Dictionary<string, string> map, string name) => map.GetValueOrDefault(name);
        var baseMap = new Dictionary<string, string> { ["SITETREEVIEWER_DB_CONNECTIONSTRING"] = "Host=localhost;Database=x;Username=u;Password=p", ["SITETREEVIEWER_ALLOW_INSECURE_DB"] = "true" };
        var db = SiteTreeViewerDatabase.Instance;
        var map = new Dictionary<string, string>(baseMap)
        {
            [db.ConnectionStringSetting] = "Host=localhost;Database=x;Username=u;Password=p",
            [db.AllowInsecureSetting] = "true",
            [PleasanterOptions.TenantsSetting] = "1, 2;3",
        };
        Assert.Equal([1, 2, 3], PleasanterOptions.FromSettings(n => Get(map, n), ".").TenantIds);

        map[PleasanterOptions.TenantSetting] = "9";
        Assert.Throws<InvalidOperationException>(() => PleasanterOptions.FromSettings(n => Get(map, n), "."));
        map[PleasanterOptions.TenantSetting] = "2";
        Assert.Equal(2, PleasanterOptions.FromSettings(n => Get(map, n), ".").TenantId);
        map[PleasanterOptions.TenantsSetting] = "1,a";
        Assert.Throws<InvalidOperationException>(() => PleasanterOptions.FromSettings(n => Get(map, n), "."));
    }
}
