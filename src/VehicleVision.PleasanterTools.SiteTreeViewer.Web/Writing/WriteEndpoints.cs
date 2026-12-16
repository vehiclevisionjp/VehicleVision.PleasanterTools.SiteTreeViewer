using System.Text.Json;
using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.Core.Web;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tenants;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Writing;

/// <summary>プレビューの要求。<c>request</c> は、操作ごとの内容。</summary>
public sealed record WritePreviewRequest(JsonElement Request);

/// <summary>実行の要求。<c>digest</c> は、プレビューが返した指紋（確認の操作）。</summary>
public sealed record WriteExecuteRequest(JsonElement Request, string? Digest);

/// <summary>
/// 書き込みの共通のエンドポイント（<c>/api/write/*</c>）。<b>書き込みが有効なときだけ登録する</b>（無効なら、<c>/api</c> の既定の 404 になる）。
/// 認証の門・同一オリジンの検査・テナント範囲（<c>/api</c> の共通の部品）の内側で、さらに次を行う。
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>管理者の役割（Administrator）だけ。閲覧者（SAML の自動登録など）は 403。</item>
/// <item>本文は JSON だけ（他所の form からは送れない）。状態を変えるのは POST だけ。</item>
/// <item>資格情報が決まらなければ、プレビューも実行も断る（理由の文言つき）。</item>
/// <item>実行は、プレビューの指紋の一致（確認）が要る。実行・断りのどちらも、監査ログへ残す（API キーは記録しない）。</item>
/// <item>共有のレート制限（実行は特に低く）。</item>
/// </list>
/// </remarks>
internal static class WriteEndpoints
{
    public const string PreviewPolicy = "write-preview";
    public const string ExecutePolicy = "write-execute";
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    public static RouteGroupBuilder MapWrite(this RouteGroupBuilder api, WriteOptions options, AuthSettings auth)
    {
        var write = api.MapGroup("/write");

        write.MapGet("/status", async (HttpContext http, WriteOperationRegistry registry, IOperatorKeyReader keys, CancellationToken ct) =>
        {
            if (Forbidden(http) is { } denied)
            {
                return denied;
            }

            var resolved = await ResolveAsync(http, options, auth, keys, ct).ConfigureAwait(false);
            return Results.Ok(new
            {
                enabled = true,
                available = resolved.Available,
                reason = resolved.Available ? null : resolved.Reason.ToString(),
                message = resolved.Available ? null : WriteMessages.ForUnavailable(resolved.Reason),
                credential = resolved.Credential?.Kind,
                operations = registry.All.Select(o => new { key = o.Key, name = o.DisplayName }).OrderBy(o => o.key, StringComparer.Ordinal),
            });
        });

        write.MapPost("/{operation}/preview", async (
            string operation, WritePreviewRequest body, HttpContext http, WriteRunner runner, IPleasanterReader reader, IOperatorKeyReader keys, CancellationToken ct) =>
        {
            if (Forbidden(http) is { } denied)
            {
                return denied;
            }

            var resolved = await ResolveAsync(http, options, auth, keys, ct).ConfigureAwait(false);
            if (!resolved.Available)
            {
                return Unavailable(resolved);
            }

            var outcome = await runner.PreviewAsync(
                operation, body.Request, new WritePlanContext(reader, TenantOf(http), OperatorLoginOf(http, resolved.Credential!)), ct).ConfigureAwait(false);
            return outcome.Status switch
            {
                WriteRunStatus.Ok => Results.Ok(new
                {
                    operation = outcome.Plan!.Operation,
                    summary = outcome.Plan.Summary,
                    siteIds = outcome.Plan.SiteIds,
                    changes = outcome.Plan.Changes,
                    notices = outcome.Plan.Notices,
                    blockers = outcome.Plan.Blockers,
                    executable = outcome.Plan.Executable,
                    digest = outcome.Digest,
                }),
                WriteRunStatus.UnknownOperation => Results.NotFound(new { error = outcome.Error }),
                _ => Results.BadRequest(new { error = outcome.Error }),
            };
        }).RequireSharedRateLimit(PreviewPolicy, 120, Window);

        write.MapPost("/{operation}/execute", async (
            string operation, WriteExecuteRequest body, HttpContext http, WriteRunner runner, IPleasanterReader reader,
            IPleasanterWriteClient client, IOperatorKeyReader keys, AuditWriter audit, CancellationToken ct) =>
        {
            if (Forbidden(http) is { } denied)
            {
                return denied;
            }

            var admin = AuthItems.Get(http)!;
            var resolved = await ResolveAsync(http, options, auth, keys, ct).ConfigureAwait(false);
            if (!resolved.Available)
            {
                await AuditRejectedAsync(http, audit, admin, operation, resolved.Reason.ToString(), null).ConfigureAwait(false);
                return Unavailable(resolved);
            }

            var tenant = TenantOf(http);
            var credential = resolved.Credential!;
            var outcome = await runner.ExecuteAsync(
                operation, body.Request, body.Digest, new WriteExecuteContext(reader, client, credential, tenant, OperatorLoginOf(http, credential)), ct).ConfigureAwait(false);
            switch (outcome.Status)
            {
                case WriteRunStatus.Ok:
                    var result = outcome.Result!;
                    await audit.WriteDetailAsync(
                        http,
                        AuditActions.WriteExecuted,
                        result.Succeeded,
                        admin.LoginId,
                        WriteAuditDetail.Executed(admin, credential, operation, tenant, outcome.Plan!, result),
                        result.StatusCode,
                        "site",
                        string.Join(",", outcome.Plan!.SiteIds)).ConfigureAwait(false);
                    return result.Succeeded
                        ? Results.Ok(new { succeeded = true, message = result.Message })
                        : Results.Json(
                            new { succeeded = false, failure = result.Failure.ToString(), message = result.Message },
                            statusCode: StatusCodes.Status502BadGateway);
                case WriteRunStatus.UnknownOperation:
                    return Results.NotFound(new { error = outcome.Error });
                default:
                    await AuditRejectedAsync(http, audit, admin, operation, outcome.Status.ToString(), outcome.Plan).ConfigureAwait(false);
                    return outcome.Status switch
                    {
                        WriteRunStatus.ConfirmationMismatch => Results.Conflict(new { error = outcome.Error }),
                        WriteRunStatus.Blocked => Results.UnprocessableEntity(new { error = outcome.Error }),
                        _ => Results.BadRequest(new { error = outcome.Error }),
                    };
            }
        }).RequireSharedRateLimit(ExecutePolicy, 30, Window);

        return api;
    }

    /// <summary>書き込みを行う Pleasanter 利用者のログイン ID。方式 1（本人のクッキー）はログインした本人、それ以外は操作用の利用者。</summary>
    private static string? OperatorLoginOf(HttpContext http, WriteCredential credential) =>
        credential.Kind == WriteCredentialKinds.PleasanterCookie ? AuthItems.Get(http)?.LoginId : credential.OperatorLoginId;

    private static int? TenantOf(HttpContext http) => TenantScope.TenantIdOf(http);

    /// <summary>ログイン済みの管理者（Administrator）だけ。違えば、断る応答を返す。</summary>
    private static IResult? Forbidden(HttpContext http)
    {
        var admin = AuthItems.Get(http);
        if (admin is null)
        {
            return Results.Json(new { error = "Authentication required." }, statusCode: StatusCodes.Status401Unauthorized);
        }

        return string.Equals(admin.Role, AdminRoleNames.Administrator, StringComparison.Ordinal)
            ? null
            : Results.Json(new { error = "書き込みは管理者の役割だけに許されている。" }, statusCode: StatusCodes.Status403Forbidden);
    }

    private static Task<WriteCredentialResult> ResolveAsync(HttpContext http, WriteOptions options, AuthSettings auth, IOperatorKeyReader keys, CancellationToken ct) =>
        WriteCredentialResolver.ResolveAsync(
            options,
            TenantScope.ViaPleasanter(http),
            // 方式 1 の確認と同じ転送の規則（SessionLink の GetForwardingCookie。認証クッキーと分割だけ。本アプリの cookie は渡さない）
            http.RequestServices.GetRequiredService<IPleasanterIdentityVerifier>().GetForwardingCookie(http.Request.Headers.Cookie),
            keys,
            ct);

    private static IResult Unavailable(WriteCredentialResult resolved) =>
        Results.Json(
            new { error = WriteMessages.ForUnavailable(resolved.Reason), reason = resolved.Reason.ToString() },
            statusCode: StatusCodes.Status409Conflict);

    private static Task AuditRejectedAsync(HttpContext http, AuditWriter audit, SignedInAdmin admin, string operation, string reason, WritePlan? plan) =>
        audit.WriteDetailAsync(
            http, AuditActions.WriteRejected, false, admin.LoginId, WriteAuditDetail.Rejected(admin, operation, reason, plan));
}
