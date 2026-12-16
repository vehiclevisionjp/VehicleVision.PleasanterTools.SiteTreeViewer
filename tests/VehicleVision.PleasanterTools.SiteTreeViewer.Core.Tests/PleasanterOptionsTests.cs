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

    [Theory]
    [InlineData("postgresql", "Host=db.example;Database=pleasanter;Username=reader;Password=x;SSL Mode=VerifyFull", DatabaseProvider.PostgreSql, "")]
    [InlineData("sqlserver", "Server=db.example;Database=Pleasanter;User Id=reader;Password=x", DatabaseProvider.SqlServer, "dbo")]
    [InlineData("MySql", "Server=db.example;Database=pleasanter_db;User=reader;Password=x;SslMode=VerifyFull", DatabaseProvider.MySql, "pleasanter_db")]
    public void プロバイダ名で_3つのDBを選べ_スキーマの既定は方言ごと(string name, string connection, DatabaseProvider expected, string schema)
    {
        var options = Load(new() { ["SITETREEVIEWER_DB_PROVIDER"] = name, ["SITETREEVIEWER_DB_CONNECTIONSTRING"] = connection });
        Assert.Equal(expected, options.Provider);
        Assert.Equal(schema.Length == 0 ? PleasanterOptions.DefaultSchema : schema, options.Schema);
    }

    [Fact]
    public void スキーマの設定は_既定より優先し_MySQLでDB名が無ければ分かりやすく止める()
    {
        var withSchema = Load(new()
        {
            ["SITETREEVIEWER_DB_PROVIDER"] = "mysql",
            ["SITETREEVIEWER_DB_CONNECTIONSTRING"] = "Server=db.example;User=reader;Password=secret-x;SslMode=VerifyFull",
            ["SITETREEVIEWER_PLEASANTER_SCHEMA"] = "other",
        });
        Assert.Equal("other", withSchema.Schema);

        var ex = Assert.Throws<InvalidOperationException>(() => Load(new()
        {
            ["SITETREEVIEWER_DB_PROVIDER"] = "mysql",
            ["SITETREEVIEWER_DB_CONNECTIONSTRING"] = "Server=db.example;User=reader;Password=secret-x;SslMode=VerifyFull",
        }));
        Assert.DoesNotContain("secret-x", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 他の方言にも_暗号化の検査とALLOW_INSECUREの意味が同じに効く()
    {
        Assert.Throws<InvalidOperationException>(() => Load(new() { ["SITETREEVIEWER_DB_PROVIDER"] = "sqlserver", ["SITETREEVIEWER_DB_CONNECTIONSTRING"] = "Server=db;Database=p;User Id=u;Password=x;TrustServerCertificate=True" }));
        Assert.Throws<InvalidOperationException>(() => Load(new() { ["SITETREEVIEWER_DB_PROVIDER"] = "mysql", ["SITETREEVIEWER_DB_CONNECTIONSTRING"] = "Server=db;Database=p;User=u;Password=x;SslMode=None" }));
        var relaxed = Load(new()
        {
            ["SITETREEVIEWER_DB_PROVIDER"] = "sqlserver",
            ["SITETREEVIEWER_DB_CONNECTIONSTRING"] = "Server=localhost;Database=p;User Id=u;Password=x;TrustServerCertificate=True",
            ["SITETREEVIEWER_DB_ALLOW_INSECURE"] = "true",
        });
        Assert.Equal(DatabaseProvider.SqlServer, relaxed.Provider);
    }

    [Fact]
    public void 対応しないプロバイダ名は_対応する名前を示して止める()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Load(new() { ["SITETREEVIEWER_DB_PROVIDER"] = "oracle", ["SITETREEVIEWER_DB_CONNECTIONSTRING"] = "x" }));
        Assert.Contains("SITETREEVIEWER_DB_PROVIDER", ex.Message, StringComparison.Ordinal);
    }
}
