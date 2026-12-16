using System.Text.Json;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;

/// <summary>プレビュー・実行の結果の種類。</summary>
public enum WriteRunStatus
{
    /// <summary>成功（プレビューを作れた、または実行の結果を得た。実行の成否は <see cref="WriteExecuteOutcome.Result"/>）。</summary>
    Ok,

    /// <summary>その操作は無い。</summary>
    UnknownOperation,

    /// <summary>要求が不正（<see cref="WriteExecuteOutcome.Error"/> に利用者向けの文言）。</summary>
    BadRequest,

    /// <summary>実行を止める理由がある、または変更が無い。</summary>
    Blocked,

    /// <summary>確認の指紋が無い、または、プレビューの後に状態が変わって合わない。プレビューからやり直す。</summary>
    ConfirmationMismatch,
}

/// <summary>プレビューの結果。</summary>
public sealed record WritePreviewOutcome(WriteRunStatus Status, WritePlan? Plan, string? Digest, string? Error);

/// <summary>実行の結果。</summary>
public sealed record WriteExecuteOutcome(WriteRunStatus Status, WritePlan? Plan, WriteResult? Result, string? Error);

/// <summary>
/// 書き込みの共通の流れ。<b>プレビュー → 確認（指紋の一致）→ 実行</b>。実行の直前に、プレビューを作り直して、確認された指紋と突き合わせる。
/// HTTP・認証には依存しない（Web 側が、門・監査ログを付けて呼ぶ）。
/// </summary>
public sealed class WriteRunner(WriteOperationRegistry registry)
{
    public async Task<WritePreviewOutcome> PreviewAsync(string operation, JsonElement request, WritePlanContext context, CancellationToken cancellationToken)
    {
        if (registry.Find(operation) is not { } op)
        {
            return new(WriteRunStatus.UnknownOperation, null, null, "その操作は無い。");
        }

        try
        {
            var plan = await op.PlanAsync(context, request, cancellationToken).ConfigureAwait(false);
            return new(WriteRunStatus.Ok, plan, plan.Digest(), null);
        }
        catch (ArgumentException ex)
        {
            return new(WriteRunStatus.BadRequest, null, null, FirstLine(ex.Message));
        }
    }

    public async Task<WriteExecuteOutcome> ExecuteAsync(
        string operation,
        JsonElement request,
        string? confirmedDigest,
        WriteExecuteContext context,
        CancellationToken cancellationToken)
    {
        if (registry.Find(operation) is not { } op)
        {
            return new(WriteRunStatus.UnknownOperation, null, null, "その操作は無い。");
        }

        WritePlan plan;
        try
        {
            plan = await op.PlanAsync(new WritePlanContext(context.Reader, context.TenantId, context.OperatorLoginId), request, cancellationToken).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            return new(WriteRunStatus.BadRequest, null, null, FirstLine(ex.Message));
        }

        if (!plan.Executable)
        {
            return new(WriteRunStatus.Blocked, plan, null, plan.Blockers.Count > 0 ? string.Join(" ", plan.Blockers) : "変更が無い。");
        }

        if (string.IsNullOrEmpty(confirmedDigest)
            || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.ASCII.GetBytes(confirmedDigest), System.Text.Encoding.ASCII.GetBytes(plan.Digest())))
        {
            return new(WriteRunStatus.ConfirmationMismatch, plan, null, "プレビューの後に状態が変わった、または確認されていない。プレビューからやり直すこと。");
        }

        var result = await op.ExecuteAsync(context, plan, cancellationToken).ConfigureAwait(false);
        return new(WriteRunStatus.Ok, plan, result, null);
    }

    private static string FirstLine(string message) => message.Split('\n')[0];
}
