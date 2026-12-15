using Microsoft.Extensions.Configuration;
using VehicleVision.PleasanterTools.Core.Web;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>2 要素（TOTP）の方針。CalendarFeed・Questionnaire と同じ値（既定は <see cref="Optional"/>）。</summary>
public enum TwoFactorMode
{
    /// <summary>必須。未登録の人は、ログインの途中で登録させる。</summary>
    Required,

    /// <summary>任意（既定）。登録した人だけ、ログインで求める。</summary>
    Optional,

    /// <summary>登録の口を閉じる（すでに登録した人には、引き続き求める）。</summary>
    Disabled,
}

/// <summary>
/// 方式 2: アプリ専用の管理者アカウント（Core 標準の <c>Core_AdminUsers</c>）の設定。
/// 秘密（鍵・初期設定のトークン）は<b>ログ・文字列化に出さない</b>。
/// </summary>
public sealed class PasswordAuthOptions
{
    public const string EnabledSetting = AuthSettings.Prefix + "PASSWORD_ENABLED";
    public const string TwoFactorSetting = AuthSettings.Prefix + "PASSWORD_TWOFACTOR";
    public const string SecretKeySetting = AuthSettings.Prefix + "AUTH_SECRETKEY";
    public const string SetupTokenSetting = AuthSettings.Prefix + "PASSWORD_SETUP_TOKEN";

    /// <summary>初期設定のトークンの最短の長さ（推測されない長さ）。</summary>
    public const int MinimumSetupTokenLength = 16;

    /// <summary>方式 2 を有効にするか。</summary>
    public bool Enabled { get; init; }

    /// <summary>2 要素の方針。</summary>
    public TwoFactorMode TwoFactor { get; init; } = TwoFactorMode.Optional;

    /// <summary>TOTP の共有鍵を暗号化する鍵（Base64・32 バイト）。方式 2 では必須。</summary>
    public string? SecretKey { get; init; }

    /// <summary>最初の管理者を作るときに要るトークン（空なら、localhost だけの待ち受けのときに限り、トークンなしで作れる）。</summary>
    public string? SetupToken { get; init; }

    /// <summary>パスキー（WebAuthn）の設定。</summary>
    public AdminPasskeyOptions Passkey { get; init; } = AdminPasskeyOptions.Disabled;

    /// <summary>ログインの失敗がこの回数に達したら締め出す。</summary>
    public int LockoutThreshold { get; init; } = 5;

    /// <summary>締め出しの長さ。</summary>
    public TimeSpan Lockout { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>2 要素の途中（Pending）の寿命。</summary>
    public TimeSpan PendingLifetime { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>2 要素の登録し直しの途中の寿命。</summary>
    public TimeSpan ReenrollLifetime { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>招待の寿命。</summary>
    public TimeSpan InvitationLifetime { get; init; } = TimeSpan.FromHours(48);

    /// <summary>認証アプリへ出す発行者の名前。</summary>
    public string Issuer { get; init; } = "SiteTreeViewer";

    public static PasswordAuthOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var enabled = ParseBool(configuration[EnabledSetting], EnabledSetting);
        var mode = TwoFactorMode.Optional;
        var modeText = configuration[TwoFactorSetting]?.Trim();
        if (!string.IsNullOrEmpty(modeText) && !Enum.TryParse(modeText, ignoreCase: true, out mode))
        {
            throw new InvalidOperationException($"{TwoFactorSetting} must be Required, Optional or Disabled.");
        }

        return new PasswordAuthOptions
        {
            Enabled = enabled,
            TwoFactor = mode,
            SecretKey = Normalize(configuration[SecretKeySetting]),
            SetupToken = Normalize(configuration[SetupTokenSetting]),
            Passkey = AdminPasskeyOptions.FromConfiguration(configuration, AuthSettings.Prefix, "サイトツリービューア"),
        };
    }

    /// <summary>起動の検査（英語の文言。秘密は含めない）。</summary>
    public IReadOnlyList<string> Validate(bool exposed)
    {
        var errors = new List<string>();
        if (!Enabled)
        {
            if (Passkey.Enabled)
            {
                errors.Add($"Passkeys (the ADMIN_PASSKEY setting) require {EnabledSetting}=true.");
            }

            return errors;
        }

        if (SecretKey is null)
        {
            errors.Add(
                $"{EnabledSetting}=true requires {SecretKeySetting} (a base64 32-byte key that encrypts the TOTP secrets). "
                + "Generate one with: dotnet VehicleVision.PleasanterTools.SiteTreeViewer.Web.dll secret-key");
        }
        else
        {
            try
            {
                _ = VehicleVision.PleasanterTools.Core.Security.SecretProtector.DecodeKey(SecretKey);
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
            {
                errors.Add($"{SecretKeySetting} is not a valid key (a base64 string that decodes to 32 bytes).");
            }
        }

        if (SetupToken is { Length: < MinimumSetupTokenLength })
        {
            errors.Add($"{SetupTokenSetting} must be at least {MinimumSetupTokenLength} characters.");
        }

        if (Passkey.Enabled && exposed && (Passkey.RpId is null || Passkey.Origins.Count == 0))
        {
            errors.Add($"Passkeys beyond localhost require {AuthSettings.Prefix}ADMIN_PASSKEY_RPID and {AuthSettings.Prefix}ADMIN_PASSKEY_ORIGINS.");
        }

        return errors;
    }

    public override string ToString() => $"PasswordAuthOptions {{ Enabled = {Enabled}, TwoFactor = {TwoFactor}, Passkey = {Passkey.Enabled} }}";

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool ParseBool(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return bool.TryParse(value.Trim(), out var parsed)
            ? parsed
            : throw new InvalidOperationException($"{name} must be true or false.");
    }
}

/// <summary>パスワードの方針（最初の管理者・パスワードの変更・招待の受け取りで同じ条件）。</summary>
internal static class PasswordPolicy
{
    public const int MinimumLength = 12;
    public const int MaximumLength = 128;

    /// <summary>満たさなければ、画面が日本語へ直す短い印を返す。</summary>
    public static string? Validate(string loginId, string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinimumLength)
        {
            return "password-too-short";
        }

        if (password.Length > MaximumLength)
        {
            return "password-too-long";
        }

        if (password.Contains(loginId, StringComparison.OrdinalIgnoreCase) || password.Distinct().Count() < 4)
        {
            return "password-too-weak";
        }

        return null;
    }

    public static string? ValidateLoginId(string? loginId)
    {
        var trimmed = loginId?.Trim();
        return string.IsNullOrEmpty(trimmed) || trimmed.Length > 100 || trimmed.Any(char.IsControl) ? "login-id-invalid" : null;
    }
}
