using Microsoft.Extensions.Configuration;
using VehicleVision.PleasanterTools.Core.Security;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

/// <summary>方式 2 の起動の検査。鍵が無い・壊れている設定は、起動を失敗させる。</summary>
public sealed class PasswordAuthSettingsTests
{
    private static readonly string[] Loopback = ["http://127.0.0.1:5280"];

    private static AuthSettings Settings(params (string Key, string Value)[] values)
    {
        var data = new Dictionary<string, string?> { ["SITETREEVIEWER_AUTH_ENABLED"] = "true" };
        foreach (var (key, value) in values)
        {
            data[key] = value;
        }

        return AuthSettings.FromConfiguration(new ConfigurationBuilder().AddInMemoryCollection(data).Build());
    }

    [Fact]
    public void Method_2_without_a_secret_key_fails_the_startup()
    {
        var errors = Settings(("SITETREEVIEWER_PASSWORD_ENABLED", "true")).Validate(Loopback, null);

        Assert.Contains(errors, e => e.Contains("SITETREEVIEWER_AUTH_SECRETKEY", StringComparison.Ordinal));
    }

    [Fact]
    public void A_broken_secret_key_fails_the_startup_without_echoing_it()
    {
        var errors = Settings(("SITETREEVIEWER_PASSWORD_ENABLED", "true"), ("SITETREEVIEWER_AUTH_SECRETKEY", "not-a-key-value")).Validate(Loopback, null);

        Assert.Contains(errors, e => e.Contains("not a valid key", StringComparison.Ordinal));
        Assert.DoesNotContain(errors, e => e.Contains("not-a-key-value", StringComparison.Ordinal));
    }

    [Fact]
    public void Method_2_alone_counts_as_a_sign_in_method_and_a_valid_key_passes()
    {
        var settings = Settings(("SITETREEVIEWER_PASSWORD_ENABLED", "true"), ("SITETREEVIEWER_AUTH_SECRETKEY", SecretProtector.GenerateKey()));

        Assert.Empty(settings.Validate(Loopback, null));
        Assert.True(settings.AnyMethodEnabled);
    }

    [Fact]
    public void Method_2_requires_authentication_to_be_enabled()
    {
        var errors = AuthSettings.FromConfiguration(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SITETREEVIEWER_PASSWORD_ENABLED"] = "true",
            ["SITETREEVIEWER_AUTH_SECRETKEY"] = SecretProtector.GenerateKey(),
        }).Build()).Validate(Loopback, null);

        Assert.Contains(errors, e => e.Contains("SITETREEVIEWER_AUTH_ENABLED", StringComparison.Ordinal));
    }

    [Fact]
    public void Passkeys_require_method_2_and_an_explicit_relying_party_beyond_localhost()
    {
        var withoutMethod = Settings(("SITETREEVIEWER_ADMIN_PASSKEY", "true")).Validate(Loopback, null);
        Assert.Contains(withoutMethod, e => e.Contains("Passkeys", StringComparison.Ordinal));

        var key = SecretProtector.GenerateKey();
        var exposed = Settings(
            ("SITETREEVIEWER_PASSWORD_ENABLED", "true"), ("SITETREEVIEWER_AUTH_SECRETKEY", key), ("SITETREEVIEWER_ADMIN_PASSKEY", "true"))
            with { Exposed = true };
        Assert.Contains(exposed.Password.Validate(exposed: true), e => e.Contains("ADMIN_PASSKEY_RPID", StringComparison.Ordinal));

        var configured = Settings(
            ("SITETREEVIEWER_PASSWORD_ENABLED", "true"), ("SITETREEVIEWER_AUTH_SECRETKEY", key), ("SITETREEVIEWER_ADMIN_PASSKEY", "true"),
            ("SITETREEVIEWER_ADMIN_PASSKEY_RPID", "tools.example.test"), ("SITETREEVIEWER_ADMIN_PASSKEY_ORIGINS", "https://tools.example.test"));
        Assert.Empty(configured.Password.Validate(exposed: true));
    }

    [Fact]
    public void A_short_setup_token_is_refused_and_secrets_are_not_printed()
    {
        var key = SecretProtector.GenerateKey();
        var settings = Settings(
            ("SITETREEVIEWER_PASSWORD_ENABLED", "true"), ("SITETREEVIEWER_AUTH_SECRETKEY", key), ("SITETREEVIEWER_PASSWORD_SETUP_TOKEN", "short"));

        Assert.Contains(settings.Validate(Loopback, null), e => e.Contains("SETUP_TOKEN", StringComparison.Ordinal));
        Assert.DoesNotContain(key, settings.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("short", settings.Password.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_two_factor_mode_is_a_configuration_error()
    {
        Assert.Throws<InvalidOperationException>(() => Settings(("SITETREEVIEWER_PASSWORD_TWOFACTOR", "Sometimes")));
    }
}
