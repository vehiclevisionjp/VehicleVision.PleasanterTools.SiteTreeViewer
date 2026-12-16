using VehicleVision.PleasanterTools.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>ログインに成功した要求の持ち主。<see cref="HttpContext.Items"/> に載せる。</summary>
internal sealed record SignedInAdmin(Guid UserId, string LoginId, string Via, string SessionId, string Role = "");

/// <summary>ログイン画面へ出す方式 1 つ分。方式が増えても画面は変えない（有効なものだけを返す）。</summary>
/// <param name="Id">方式の名前（<c>pleasanter</c>）。</param>
/// <param name="Label">ボタンの文言。</param>
/// <param name="StartPath">開始の経路（アプリの根からの相対）。</param>
/// <param name="ReturnSupported">Pleasanter から本アプリへ戻れるか（同じドメインの配下）。<c>false</c> なら画面は別窓で開き、完了を確かめる。</param>
public sealed record AuthMethodInfo(string Id, string Label, string StartPath, bool ReturnSupported);

internal static class AuthItems
{
    public const string SignedIn = "SiteTreeViewer.SignedIn";

    public static SignedInAdmin? Get(HttpContext http) =>
        http.Items.TryGetValue(SignedIn, out var value) ? value as SignedInAdmin : null;
}

/// <summary>監査ログの操作名。</summary>
internal static class AuditActions
{
    public const string PleasanterSignIn = "auth.pleasanter.signin";
    public const string PleasanterRejected = "auth.pleasanter.rejected";
    public const string PleasanterRegistered = "auth.pleasanter.registered";
    public const string SamlSignIn = "auth.saml.signin";
    public const string SamlRejected = "auth.saml.rejected";
    public const string SamlRegistered = "auth.saml.registered";
    public const string SamlLogout = "auth.saml.logout";
    public const string SamlLogoutRejected = "auth.saml.logout.rejected";
    public const string SignOut = "auth.signout";
    public const string SessionEnded = "auth.session.ended";
    public const string PasswordTotpReset = "auth.password.totp.reset";
    public const string PasswordSetup = "auth.password.setup";
    public const string PasswordSignIn = "auth.password.sign.in";
    public const string PasswordFailed = "auth.password.failed";
    public const string PasswordLocked = "auth.password.locked";
    public const string PasswordTotpFailed = "auth.password.totp.failed";
    public const string PasswordRecoveryUsed = "auth.password.recovery.used";
    public const string PasswordRecoveryFailed = "auth.password.recovery.failed";
    public const string PasswordChanged = "auth.password.changed";
    public const string PasswordChangeFailed = "auth.password.change.failed";
    public const string PasswordTotpEnrolled = "auth.password.totp.enrolled";
    public const string PasswordTotpEnrollFailed = "auth.password.totp.enroll.failed";
    public const string PasswordTotpDisabled = "auth.password.totp.disabled";
    public const string PasswordTotpDisableFailed = "auth.password.totp.disable.failed";
    public const string PasswordUserInvited = "auth.password.user.invited";
    public const string PasswordUserDisabled = "auth.password.user.disabled";
    public const string PasswordUserEnabled = "auth.password.user.enabled";
    public const string PasswordUserUnlocked = "auth.password.user.unlocked";
    public const string PasswordInvitationAccepted = "auth.password.invitation.accepted";
    public const string PasswordInvitationFailed = "auth.password.invitation.failed";
    public const string PasswordSessionRevoked = "auth.password.session.revoked";

    /// <summary>書き込みの実行の結果（成功・Pleasanter に拒否された）。操作の種類・対象・変更前後は、詳細に入る。</summary>
    public const string WriteExecuted = "write.executed";

    /// <summary>書き込みの実行を、Pleasanter へ送る前に断った（確認の不一致・止める理由・資格情報なし・権限なし）。</summary>
    public const string WriteRejected = "write.rejected";
}

