using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ITfoxtec.Identity.Saml2;
using ITfoxtec.Identity.Saml2.Claims;
using ITfoxtec.Identity.Saml2.MvcCore;
using ITfoxtec.Identity.Saml2.Schemas;
using ITfoxtec.Identity.Saml2.Schemas.Metadata;
using Microsoft.IdentityModel.Tokens.Saml2;
using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.Core.Web;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>SAML のログインの結果。<see cref="Error"/> が <c>null</c> なら成功。</summary>
internal sealed record SamlSignInResult(string? Error, string Next)
{
    public bool Succeeded => Error is null;
}

/// <summary>
/// 方式 3: SAML 2.0（SP。SP 起点のログインだけ。IdP 起点のログイン応答は受けない）。
/// </summary>
/// <remarks>
/// <para>
/// IdP が証明するのは「その人が誰か」だけ。<b>認可は本アプリの管理者の登録で行う</b>（登録のない人は既定で拒否）。
/// 応答は<b>必ず署名を検証し</b>、宛先・発行者・受信者・有効期間・<c>InResponseTo</c>（こちらの出した要求か）を確かめる。
/// 同じ応答は 2 回受け付けない（共有のレート制限表に、使った応答の ID を残す）。
/// </para>
/// <para>
/// Core の決定 U8: 管理者が 0 人のとき、締め出し中の人は通さない。自動登録（JIT）は、許可する所属の指定があるときだけで、
/// 役割は管理者（Administrator）にならない。U13: 署名のない単一ログアウトの要求では、何も失効させない。
/// </para>
/// </remarks>
internal sealed class SamlSignIn(
    AuthSettings settings,
    IAdminUserStore users,
    IAdminSessionStore sessions,
    IRateLimitCounter replay,
    AuditWriter audit,
    TimeProvider time,
    ILogger<SamlSignIn> logger)
{
    public const string RelayCookieName = AuthSettings.OwnCookiePrefix + "_saml";
    private const string AuthnPrefix = "in";
    private const string LogoutPrefix = "out";
    private static readonly TimeSpan RelayLifetime = TimeSpan.FromMinutes(15);
    private static readonly PasswordHasher Hasher = new();

    private SamlOptions Options => settings.Saml;

    public Uri AcsUrl => new(settings.SamlPublicUrl("/auth/saml/acs"));

    public Uri SloUrl => new(settings.SamlPublicUrl("/auth/saml/slo"));

    public Uri MetadataUrl => new(settings.SamlPublicUrl("/auth/saml/metadata"));

    public string MetadataXml()
    {
        var descriptor = new EntityDescriptor(Options.ToSaml2Configuration())
        {
            ValidUntil = 365,
            SPSsoDescriptor = new SPSsoDescriptor
            {
                AuthnRequestsSigned = false,
                WantAssertionsSigned = true,
                NameIDFormats = [NameIdentifierFormats.Unspecified],
                AssertionConsumerServices =
                [
                    new AssertionConsumerService { Binding = ProtocolBindings.HttpPost, Location = AcsUrl },
                ],
            },
        };
        if (Options.SingleLogoutEnabled)
        {
            descriptor.SPSsoDescriptor.SingleLogoutServices =
            [
                new SingleLogoutService { Binding = ProtocolBindings.HttpRedirect, Location = SloUrl },
                new SingleLogoutService { Binding = ProtocolBindings.HttpPost, Location = SloUrl },
            ];
        }

        return new Saml2Metadata(descriptor).CreateMetadata().ToXml();
    }

    /// <summary>ログインの開始。IdP へ渡す URL を返し、相関 cookie に要求の ID を預ける。</summary>
    public string StartLogin(HttpContext http, string? next)
    {
        var request = new Saml2AuthnRequest(Options.ToSaml2Configuration())
        {
            Destination = Options.SingleSignOnUrl,
            AssertionConsumerServiceUrl = AcsUrl,
            ProtocolBinding = ProtocolBindings.HttpPost,
        };
        var binding = new Saml2RedirectBinding();
        binding.Bind(request);
        SaveRelay(http, $"{AuthnPrefix}|{Uri.EscapeDataString(request.IdAsString)}|{Uri.EscapeDataString(SessionCookies.SafeNext(next) ?? string.Empty)}");
        return binding.RedirectLocation.OriginalString;
    }

    /// <summary>IdP からの応答を受けて、検証し、通ればセッションを発行する。</summary>
    public async Task<SamlSignInResult> CompleteAsync(HttpContext http, CancellationToken cancellationToken)
    {
        var relay = ReadRelay(http, AuthnPrefix);
        ClearRelay(http);
        if (relay is null)
        {
            return await RejectAsync(http, "invalid", null, "no-relay").ConfigureAwait(false);
        }

        var next = SessionCookies.SafeNext(relay.Value.Next) ?? "/";
        var response = new Saml2AuthnResponse(Options.ToSaml2Configuration());
        try
        {
            var generic = http.Request.ToGenericHttpRequest(validate: true);
            generic.Binding.ReadSamlResponse(generic, response);
            if (response.Status != Saml2StatusCodes.Success)
            {
                return await RejectAsync(http, "invalid", null, "idp-status=" + response.Status).ConfigureAwait(false);
            }

            // 署名・発行者・受信者・有効期間の検証は、ここで行われる
            generic.Binding.Unbind(generic, response);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 検証の失敗は種類が多い。中断以外は、すべて「受け付けない」へ倒す
            logger.LogWarning(ex, "A SAML response was rejected.");
            return await RejectAsync(http, "invalid", null, "invalid-response").ConfigureAwait(false);
        }

        // ライブラリは宛先（Destination）を見ない。別のサービス宛ての応答を持ち込ませない
        if (response.Destination is null
            || Uri.Compare(response.Destination, AcsUrl, UriComponents.AbsoluteUri, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) != 0)
        {
            return await RejectAsync(http, "invalid", null, "destination-mismatch").ConfigureAwait(false);
        }

        // こちらの出した要求への応答か（他人の応答・古い応答の使い回しを断つ）
        if (!string.Equals(response.InResponseToAsString, relay.Value.RequestId, StringComparison.Ordinal))
        {
            return await RejectAsync(http, "invalid", null, "in-response-to-mismatch").ConfigureAwait(false);
        }

        // 同じ応答は 1 回だけ。窓は応答の期限（同じ応答なら同じ値になる）。複数台でも共有の表で数える
        if (response.Saml2SecurityToken is null || response.ClaimsIdentity is null)
        {
            return await RejectAsync(http, "invalid", null, "no-token").ConfigureAwait(false);
        }

        var expiry = new DateTimeOffset(DateTime.SpecifyKind(response.Saml2SecurityToken.ValidTo, DateTimeKind.Utc)).ToUnixTimeSeconds();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(response.IdAsString)));
        if (await replay.HitAsync("saml-assertion:" + hash, expiry, cancellationToken).ConfigureAwait(false) > 1)
        {
            return await RejectAsync(http, "invalid", null, "replay").ConfigureAwait(false);
        }

        var identity = response.ClaimsIdentity;
        var loginId = (Options.LoginIdSource == SamlLoginIdSource.Claim
            ? identity.FindFirst(Options.LoginIdClaim)?.Value
            : NameIdOf(identity))?.Trim();
        if (string.IsNullOrEmpty(loginId) || loginId.Length > 256 || loginId.Any(char.IsControl))
        {
            return await RejectAsync(http, "invalid", null, "no-login-id").ConfigureAwait(false);
        }

        var now = time.GetUtcNow();
        // 管理者が 0 人のとき、SAML では誰も入れない（最初の管理者を SAML で作らせない。U8）
        var all = await users.ListAsync(cancellationToken).ConfigureAwait(false);
        if (!all.Any(u => u.Role == "Administrator" && !u.IsDisabled))
        {
            return await RejectAsync(http, "forbidden", loginId, "no-administrator").ConfigureAwait(false);
        }

        var user = (await users.FindForLoginAsync(loginId, cancellationToken).ConfigureAwait(false))?.User;
        var registered = false;
        if (user is null)
        {
            if (Options.UnknownUser != SamlUnknownUserPolicy.Register)
            {
                return await RejectAsync(http, "unknown-user", loginId, "unknown-user").ConfigureAwait(false);
            }

            if (!IsInAllowedGroup(identity))
            {
                return await RejectAsync(http, "forbidden", loginId, "not-in-allowed-group").ConfigureAwait(false);
            }

            var unknowable = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            user = await users.CreateAsync(loginId, Hasher.Hash(unknowable), Options.RegisterRole, "ja", cancellationToken).ConfigureAwait(false);
            if (user is null)
            {
                user = (await users.FindForLoginAsync(loginId, cancellationToken).ConfigureAwait(false))?.User;
            }
            else
            {
                registered = true;
            }
        }

        if (user is null)
        {
            return await RejectAsync(http, "unknown-user", loginId, "unknown-user").ConfigureAwait(false);
        }

        if (user.IsDisabled)
        {
            return await RejectAsync(http, "disabled", loginId, "disabled").ConfigureAwait(false);
        }

        if (user.IsLocked(now))
        {
            return await RejectAsync(http, "forbidden", loginId, "locked").ConfigureAwait(false);
        }

        if (registered)
        {
            await audit.WriteAsync(http, AuditActions.SamlRegistered, true, loginId, "role=" + user.Role).ConfigureAwait(false);
        }

        // ログインし直したら、前のセッションは使えない
        if (SessionCookies.Read(http) is { } previous)
        {
            await sessions.DeleteAsync(previous, cancellationToken).ConfigureAwait(false);
        }

        var nameId = NameIdOf(identity);
        var keys = string.IsNullOrWhiteSpace(nameId) ? null : new SamlSessionKeys(nameId, identity.FindFirst(Saml2ClaimTypes.SessionIndex)?.Value);
        var sessionId = await sessions.CreateWithViaAsync(
            user.Id,
            AdminSessionKinds.Session,
            settings.SessionLifetime,
            SessionVia.Saml,
            cancellationToken,
            http.Connection.RemoteIpAddress?.ToString(),
            Truncate(http.Request.Headers.UserAgent.ToString(), 512),
            new SessionSso(Saml: keys)).ConfigureAwait(false);
        SessionCookies.Set(http, settings, sessionId);
        await users.RecordSuccessAsync(user.Id, cancellationToken).ConfigureAwait(false);
        await audit.WriteAsync(http, AuditActions.SamlSignIn, true, user.LoginId).ConfigureAwait(false);
        logger.LogInformation("A SAML sign-in succeeded.");
        return new SamlSignInResult(null, next);
    }

    /// <summary>
    /// 自分からのログアウトで、IdP へ頼む URL（単一ログアウトが有効で、SAML で入ったときだけ）。
    /// 先に本アプリのセッションを捨てる呼び出し側が、捨てる前に取った鍵を渡す。
    /// </summary>
    public string? StartLogout(HttpContext http, SamlSessionKeys? keys)
    {
        if (!Options.SingleLogoutEnabled || keys is null)
        {
            return null;
        }

        var request = new Saml2LogoutRequest(Options.ToSaml2Configuration())
        {
            Destination = Options.SingleLogoutUrl,
            NameId = new Saml2NameIdentifier(keys.NameId),
            SessionIndex = keys.SessionIndex,
        };
        var binding = new Saml2RedirectBinding();
        binding.Bind(request);
        SaveRelay(http, $"{LogoutPrefix}|{Uri.EscapeDataString(request.IdAsString)}|");
        return binding.RedirectLocation.OriginalString;
    }

    /// <summary>IdP からの単一ログアウト（要求と、こちらが頼んだ応答）。戻り先の URL を返す。</summary>
    public async Task<string> HandleSloAsync(HttpContext http, CancellationToken cancellationToken)
    {
        var configuration = Options.ToSaml2Configuration();
        var pathBase = http.Request.PathBase.Value ?? string.Empty;
        var login = pathBase + "/login/";
        var generic = http.Request.ToGenericHttpRequest(validate: true);
        var isResponse = http.Request.Query.ContainsKey("SAMLResponse")
            || (http.Request.HasFormContentType && http.Request.Form.ContainsKey("SAMLResponse"));
        if (isResponse)
        {
            // こちらが頼んだ単一ログアウトへの応答。確かめるだけで、画面へ戻す
            var relay = ReadRelay(http, LogoutPrefix);
            ClearRelay(http);
            try
            {
                var logoutResponse = new Saml2LogoutResponse(configuration);
                generic.Binding.Unbind(generic, logoutResponse);
                if (relay is null || !string.Equals(logoutResponse.InResponseToAsString, relay.Value.RequestId, StringComparison.Ordinal))
                {
                    logger.LogWarning("A SAML logout response did not match a request this app sent.");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "A SAML logout response was rejected.");
            }

            return login;
        }

        try
        {
            // 署名のない要求では、何も失効させない（NameID は推測できる。他人を締め出す道にしない）
            if (!HasSignature(http))
            {
                logger.LogWarning("An unsigned SAML logout request was ignored.");
                await audit.WriteAsync(http, AuditActions.SamlLogoutRejected, false, detail: "unsigned").ConfigureAwait(false);
                return login;
            }

            // 署名と発行者を検証してから、NameID・セッション索引で該当のセッションを失効させる。
            // IdP からの他サイトの要求では SameSite=Strict の cookie は届かないので、cookie ではなく鍵で探す
            var logoutRequest = new Saml2LogoutRequest(configuration);
            generic.Binding.Unbind(generic, logoutRequest);
            var nameId = logoutRequest.NameId?.Value;
            if (!string.IsNullOrEmpty(nameId))
            {
                var revoked = await sessions.DeleteBySamlKeysAsync(nameId, logoutRequest.SessionIndex, cancellationToken).ConfigureAwait(false);
                logger.LogInformation("A SAML single logout request ended {Count} session(s).", revoked);
                await audit.WriteAsync(http, AuditActions.SamlLogout, true, detail: "sessions=" + revoked).ConfigureAwait(false);
            }

            var answer = new Saml2LogoutResponse(configuration)
            {
                InResponseTo = logoutRequest.Id,
                Status = Saml2StatusCodes.Success,
                Destination = Options.SingleLogoutUrl,
            };
            var binding = new Saml2RedirectBinding();
            binding.Bind(answer);
            return binding.RedirectLocation.OriginalString;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "A SAML logout request was rejected.");
            await audit.WriteAsync(http, AuditActions.SamlLogoutRejected, false, detail: "invalid").ConfigureAwait(false);
            return login;
        }
    }

    private static bool HasSignature(HttpContext http)
    {
        var request = http.Request;
        if (request.Query.ContainsKey("Signature") && request.Query.ContainsKey("SigAlg"))
        {
            return true;
        }

        if (request.HasFormContentType && request.Form.TryGetValue("SAMLRequest", out var body))
        {
            try
            {
                return Encoding.UTF8.GetString(Convert.FromBase64String(body.ToString())).Contains("Signature", StringComparison.Ordinal);
            }
            catch (FormatException)
            {
                return false;
            }
        }

        return false;
    }

    private bool IsInAllowedGroup(ClaimsIdentity identity)
    {
        if (settings.SamlAllowedClaim.Length == 0 || settings.SamlAllowedValues.Count == 0)
        {
            return false;
        }

        return identity.FindAll(settings.SamlAllowedClaim)
            .Any(c => settings.SamlAllowedValues.Contains(c.Value, StringComparer.OrdinalIgnoreCase));
    }

    private async Task<SamlSignInResult> RejectAsync(HttpContext http, string error, string? loginId, string reason)
    {
        logger.LogWarning("A SAML sign-in was rejected ({Reason}; login id {LoginId}).", LogText.Safe(reason), LogText.Safe(loginId));
        await audit.WriteAsync(http, AuditActions.SamlRejected, false, loginId, reason).ConfigureAwait(false);
        return new SamlSignInResult(error, "/");
    }

    private static string? NameIdOf(ClaimsIdentity identity) =>
        identity.FindFirst(Saml2ClaimTypes.NameId)?.Value ?? identity.FindFirst(ClaimTypes.NameIdentifier)?.Value;

    private static string? Truncate(string value, int max) =>
        value.Length == 0 ? null : value.Length <= max ? value : value[..max];

    // ---- 相関 cookie（要求の ID と戻り先を預ける。要求の ID は秘密ではない。IdP からの他サイトの POST で戻るので SameSite=None） ----

    private readonly record struct Relay(string RequestId, string Next);

    private void SaveRelay(HttpContext http, string value) =>
        http.Response.Cookies.Append(RelayCookieName, value, RelayCookieOptions(http, RelayLifetime));

    private Relay? ReadRelay(HttpContext http, string prefix)
    {
        if (!http.Request.Cookies.TryGetValue(RelayCookieName, out var value) || string.IsNullOrEmpty(value))
        {
            return null;
        }

        var parts = value.Split('|');
        if (parts.Length != 3 || parts[0] != prefix || parts[1].Length == 0)
        {
            return null;
        }

        return new Relay(Uri.UnescapeDataString(parts[1]), Uri.UnescapeDataString(parts[2]));
    }

    private void ClearRelay(HttpContext http) =>
        http.Response.Cookies.Delete(RelayCookieName, RelayCookieOptions(http, null));

    private CookieOptions RelayCookieOptions(HttpContext http, TimeSpan? lifetime)
    {
        var secure = SessionCookies.IsSecure(http, settings);
        return new CookieOptions
        {
            HttpOnly = true,
            // HTTPS なら SameSite=None（他サイトの IdP からの POST に付く）。HTTP（localhost の開発）では、ブラウザの既定（Lax＋POST の猶予）に任せる
            SameSite = secure ? SameSiteMode.None : SameSiteMode.Unspecified,
            Secure = secure,
            IsEssential = true,
            Path = (settings.PathBase.IsConfigured ? settings.PathBase.Value.Value! : string.Empty) + "/auth/saml",
            MaxAge = lifetime,
        };
    }
}
