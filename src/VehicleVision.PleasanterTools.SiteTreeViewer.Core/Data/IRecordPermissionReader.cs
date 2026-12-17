namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>レコード単位の権限（<c>Permissions.ReferenceId</c> がレコードを指す行）の、サイトごとの集計の読み取り。読み取りだけで、書き込みはしない。<see cref="PleasanterReader"/> が実装する。</summary>
public interface IRecordPermissionReader
{
    /// <summary>生きているレコード（<c>Items</c> にあるもの）の権限を、サイトごとに集計する。</summary>
    Task<IReadOnlyList<RecordPermissionSummary>> GetRecordPermissionSummariesAsync(CancellationToken cancellationToken);

    /// <summary>ゴミ箱にあるレコード（<c>Items_deleted</c> にあるもの）の権限を、サイトごとに集計する。レコードを削除しても、権限の行は残る。</summary>
    Task<IReadOnlyList<RecordPermissionSummary>> GetTrashedRecordPermissionSummariesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// 1 サイトの、レコード単位の権限の集計。<paramref name="RecordCount"/> は権限の行を持つレコードの数、
/// <paramref name="PermissionCount"/> はその権限の行の数、<paramref name="AllUsersCount"/> はそのうち全ユーザー（<c>UserId = -1</c>）の行の数。
/// </summary>
public sealed record RecordPermissionSummary(long SiteId, long RecordCount, long PermissionCount, long AllUsersCount);
