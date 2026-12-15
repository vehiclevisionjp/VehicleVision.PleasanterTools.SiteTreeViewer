using VehicleVision.PleasanterTools.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>ログインに成功した要求の持ち主。<see cref="HttpContext.Items"/> に載せる。</summary>
internal sealed record SignedInAdmin(Guid UserId, string LoginId, string Via, string SessionId);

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
}

