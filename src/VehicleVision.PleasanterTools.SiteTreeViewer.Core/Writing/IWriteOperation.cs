using System.Text.Json;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;

/// <summary>プレビューを作るときの文脈。DB の読み取りだけ（資格情報・書き込みの窓口は持たない）。</summary>
/// <param name="Reader">テナントを絞った読み取り。</param>
/// <param name="TenantId">対象のテナント。</param>
/// <param name="OperatorLoginId">書き込みを行う Pleasanter 利用者のログイン ID。方式 1（本人のクッキー）では、ログインした本人。それ以外は、設定した操作用の利用者。締め出しの検査に使う。分からなければ <c>null</c>。</param>
public sealed record WritePlanContext(IPleasanterReader Reader, int? TenantId, string? OperatorLoginId = null);

/// <summary>実行するときの文脈。</summary>
/// <param name="Reader">テナントを絞った読み取り（実行の直前の再取得に使う）。</param>
/// <param name="Client">Pleasanter の Web API の窓口。</param>
/// <param name="Credential">この要求の資格情報（値は記録しない）。</param>
/// <param name="TenantId">対象のテナント。</param>
/// <param name="OperatorLoginId"><see cref="WritePlanContext.OperatorLoginId"/> と同じ。</param>
public sealed record WriteExecuteContext(IPleasanterReader Reader, IPleasanterWriteClient Client, WriteCredential Credential, int? TenantId, string? OperatorLoginId = null);

/// <summary>
/// 書き込みの操作 1 種類（移動・承継・権限）。<b>これを実装して DI へ登録する</b>（<c>services.AddWriteOperation&lt;T&gt;()</c>）と、
/// 共通のエンドポイント <c>/api/write/{Key}/preview</c>・<c>/api/write/{Key}/execute</c> に載る。
/// 認証の門・同一オリジンの検査・テナント範囲・確認（プレビューの指紋）・監査ログは、共通の部品が行う。
/// </summary>
public interface IWriteOperation
{
    /// <summary>操作の識別子（小文字・数字・ハイフン。経路・監査ログの操作名になる）。</summary>
    string Key { get; }

    /// <summary>操作の表示名（利用者向け。書き言葉。ER ビューの「箱」は「サイト」と呼ぶ）。</summary>
    string DisplayName { get; }

    /// <summary>
    /// 要求からプレビューを作る。<b>読み取りだけ</b>で、Pleasanter へは書かない。
    /// 要求が不正なら <see cref="ArgumentException"/>（文言は利用者向け。画面へ出る）。
    /// 実行を止める条件（権限の全削除・管理側の権限が 1 つも無い置き換え・自分を締め出す承継の変更など）は、<see cref="WritePlan.Blockers"/> に入れる。
    /// </summary>
    Task<WritePlan> PlanAsync(WritePlanContext context, JsonElement request, CancellationToken cancellationToken);

    /// <summary>
    /// プレビューを実行する。<paramref name="plan"/> は、実行の直前に作り直し、確認された指紋と一致したもの。
    /// <see cref="IPleasanterWriteClient"/> の結果をそのまま返す（例外にしない）。
    /// </summary>
    Task<WriteResult> ExecuteAsync(WriteExecuteContext context, WritePlan plan, CancellationToken cancellationToken);
}
