using Microsoft.Extensions.Configuration;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

/// <summary>起動の検査。安全側に倒れること（満たさない設定は、起動を失敗させる）。</summary>
public sealed class AuthSettingsValidationTests
{
    private static readonly string[] Loopback = ["http://127.0.0.1:5280"];
    private static readonly string[] Wildcard = ["http://*:5280"];
    private static readonly string[] WildcardHttps = ["https://*:443"];

    private static AuthSettings Settings(params (string Key, string Value)[] values)
    {
        var data = new Dictionary<string, string?>
        {
            ["SITETREEVIEWER_PLEASANTERSSO_INTERNALBASEURL"] = "http://pleasanter:8080/",
            ["SITETREEVIEWER_PLEASANTERSSO_LOGINURL"] = "/users/login",
        };
        foreach (var (key, value) in values)
        {
            data[key] = value;
        }

        return AuthSettings.FromConfiguration(new ConfigurationBuilder().AddInMemoryCollection(data).Build());
    }

    private static readonly (string, string)[] PublicProxy =
    [
        ("SITETREEVIEWER_AUTH_ENABLED", "true"),
        ("SITETREEVIEWER_PLEASANTERSSO_ENABLED", "true"),
        ("SITETREEVIEWER_ALLOWED_HOSTS", "tools.example.test"),
        ("SITETREEVIEWER_PUBLIC_BASEURL", "https://tools.example.test/sitetree"),
        ("SITETREEVIEWER_FORWARDED_PROXY_NETWORKS", "10.0.0.0/8"),
    ];

    [Fact]
    public void Authentication_may_be_disabled_only_on_localhost()
    {
        Assert.Empty(Settings().Validate(Loopback, null));
        Assert.Empty(Settings().Validate([], null));
        Assert.NotEmpty(Settings().Validate(Wildcard, null));
        Assert.NotEmpty(Settings(("SITETREEVIEWER_ALLOWED_HOSTS", "tools.example.test")).Validate(Loopback, null));
    }

    [Fact]
    public void Enabled_authentication_needs_a_method_and_the_pleasanter_method_needs_a_tenant()
    {
        Assert.NotEmpty(Settings(("SITETREEVIEWER_AUTH_ENABLED", "true")).Validate(Loopback, null));
        var sso = Settings(("SITETREEVIEWER_AUTH_ENABLED", "true"), ("SITETREEVIEWER_PLEASANTERSSO_ENABLED", "true"));
        Assert.Contains(sso.Validate(Loopback, null), e => e.Contains("PLEASANTER_TENANT_ID", StringComparison.Ordinal));
        Assert.Empty(sso.Validate(Loopback, 1));
    }

    [Fact]
    public void A_complete_public_setup_behind_a_proxy_is_accepted()
    {
        Assert.Empty(Settings(PublicProxy).Validate(Wildcard, 1));
        Assert.Empty(Settings(PublicProxy).Validate(Loopback, 1));
    }

    [Theory]
    [InlineData("SITETREEVIEWER_AUTH_ENABLED", "false")]
    [InlineData("SITETREEVIEWER_PLEASANTERSSO_ENABLED", "false")]
    [InlineData("SITETREEVIEWER_PASSWORD_ENABLED", "true")]
    public void Pleasanter_only_mode_requires_authentication_and_excludes_other_methods(string key, string value)
    {
        var ssoOnly = Settings([.. PublicProxy, (AuthSettings.RequirePleasanterSsoSetting, "true")]);
        Assert.Empty(ssoOnly.Validate(Wildcard, 1));
        var invalid = Settings([.. PublicProxy, (AuthSettings.RequirePleasanterSsoSetting, "true"), (key, value)]);
        Assert.Contains(invalid.Validate(Wildcard, 1), error => error.Contains(AuthSettings.RequirePleasanterSsoSetting, StringComparison.Ordinal));
    }

    [Fact]
    public void A_public_setup_without_https_or_forwarded_headers_fails()
    {
        // 転送ヘッダの設定が無い（HTTPS の終端がどこか分からない）
        var noProxy = PublicProxy.Where(p => p.Item1 != "SITETREEVIEWER_FORWARDED_PROXY_NETWORKS").ToArray();
        Assert.Contains(Settings(noProxy).Validate(Wildcard, 1), e => e.Contains("HTTPS", StringComparison.Ordinal));

        // 公開 URL が HTTP
        var http = PublicProxy.Select(p => p.Item1 == "SITETREEVIEWER_PUBLIC_BASEURL" ? (p.Item1, "http://tools.example.test") : p).ToArray();
        Assert.Contains(Settings(http).Validate(Wildcard, 1), e => e.Contains("HTTPS", StringComparison.Ordinal));

        // Kestrel 自身が HTTPS なら、プロキシの設定は要らない
        Assert.Empty(Settings(noProxy).Validate(WildcardHttps, 1));

        // 危険な逃げ道は、明示したときだけ
        Assert.Empty(Settings([.. noProxy, ("SITETREEVIEWER_ALLOW_INSECURE_TRANSPORT", "true")]).Validate(Wildcard, 1));
    }

    [Fact]
    public void A_public_setup_needs_the_host_allow_list_and_the_public_url()
    {
        var noHosts = PublicProxy.Where(p => p.Item1 != "SITETREEVIEWER_ALLOWED_HOSTS").ToArray();
        Assert.Contains(Settings(noHosts).Validate(Wildcard, 1), e => e.Contains("ALLOWED_HOSTS", StringComparison.Ordinal));

        var noUrl = PublicProxy.Where(p => p.Item1 != "SITETREEVIEWER_PUBLIC_BASEURL").ToArray();
        Assert.Contains(Settings(noUrl).Validate(Wildcard, 1), e => e.Contains("PUBLIC_BASEURL", StringComparison.Ordinal));

        var mismatch = PublicProxy.Select(p => p.Item1 == "SITETREEVIEWER_PUBLIC_BASEURL" ? (p.Item1, "https://other.example.test") : p).ToArray();
        Assert.NotEmpty(Settings(mismatch).Validate(Wildcard, 1));
    }

    [Theory]
    [InlineData("SITETREEVIEWER_AUTH_ENABLED", "yes")]
    [InlineData("SITETREEVIEWER_AUTH_SESSION_HOURS", "0")]
    [InlineData("SITETREEVIEWER_AUTH_SESSION_HOURS", "1000")]
    [InlineData("SITETREEVIEWER_PATH_BASE", "sitetree")]
    [InlineData("SITETREEVIEWER_PUBLIC_BASEURL", "ftp://x/")]
    [InlineData("SITETREEVIEWER_FORWARDED_PROXY_NETWORKS", "not-a-cidr")]
    public void Unreadable_values_stop_the_start(string key, string value) =>
        Assert.Throws<InvalidOperationException>(() => Settings((key, value)));
}
