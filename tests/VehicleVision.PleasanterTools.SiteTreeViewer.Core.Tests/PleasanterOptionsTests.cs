using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class PleasanterOptionsTests
{
    private const string Connection = "Host=db.example;Database=pleasanter;Username=reader;Password=x;SSL Mode=VerifyFull";

    private static PleasanterOptions Load(Dictionary<string, string> settings) =>
        PleasanterOptions.FromSettings(name => settings.GetValueOrDefault(name), Path.GetTempPath());

    [Fact]
    public void 設定名は_ツールIDから導かれる()
    {
        var db = SiteTreeViewerDatabase.Instance;
        Assert.Equal("SITETREEVIEWER_DB_PROVIDER", db.ProviderSetting);
        Assert.Equal("SITETREEVIEWER_DB_CONNECTIONSTRING", db.ConnectionStringSetting);
        Assert.Equal("SITETREEVIEWER_DB_ALLOW_INSECURE", db.AllowInsecureSetting);
    }

    [Fact]
    public void 既定は_PostgreSQLとPleasanterの既定のスキーマ()
    {
        var options = Load(new() { ["SITETREEVIEWER_DB_CONNECTIONSTRING"] = Connection });
        Assert.Equal(DatabaseProvider.PostgreSql, options.Provider);
        Assert.Equal(PleasanterOptions.DefaultSchema, options.Schema);
        Assert.Null(options.TenantId);
    }

    [Fact]
    public void スキーマとテナントを指定できる()
    {
        var options = Load(new()
        {
            ["SITETREEVIEWER_DB_CONNECTIONSTRING"] = Connection,
            ["SITETREEVIEWER_PLEASANTER_SCHEMA"] = "pleasanter",
            ["SITETREEVIEWER_PLEASANTER_TENANT_ID"] = "2",
        });
        Assert.Equal("pleasanter", options.Schema);
        Assert.Equal(2, options.TenantId);
    }

    [Fact]
    public void 接続文字列が無い_暗号化されていない_テナントが数字でない_SQLiteは_止める()
    {
        Assert.Throws<InvalidOperationException>(() => Load([]));
        Assert.Throws<InvalidOperationException>(() => Load(new() { ["SITETREEVIEWER_DB_CONNECTIONSTRING"] = "Host=db;Username=u;Password=p;SSL Mode=Disable" }));
        Assert.Throws<InvalidOperationException>(() => Load(new() { ["SITETREEVIEWER_DB_CONNECTIONSTRING"] = Connection, ["SITETREEVIEWER_PLEASANTER_TENANT_ID"] = "x" }));
        Assert.Throws<InvalidOperationException>(() => Load(new() { ["SITETREEVIEWER_DB_PROVIDER"] = "Sqlite", ["SITETREEVIEWER_DB_CONNECTIONSTRING"] = "Data Source=x.db" }));
    }

    [Fact]
    public void 暗号化の検査は_明示した時だけ緩められる()
    {
        var options = Load(new()
        {
            ["SITETREEVIEWER_DB_CONNECTIONSTRING"] = "Host=localhost;Username=u;Password=p;SSL Mode=Disable",
            ["SITETREEVIEWER_DB_ALLOW_INSECURE"] = "true",
        });
        Assert.Equal(DatabaseProvider.PostgreSql, options.Provider);
    }
}
