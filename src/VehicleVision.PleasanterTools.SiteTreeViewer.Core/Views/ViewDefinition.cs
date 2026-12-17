namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Views;

/// <summary>
/// 画面のビュー（ツリー以外の見え方）の定義。ビューも、レイヤーと同様に後から足せる。
/// <paramref name="Available"/> が <c>false</c> のものは、設計だけで画面に出さない。
/// </summary>
public sealed record ViewDefinition(string Id, string Name, string Icon, string Description, int Order, bool Available, bool RequiresAuth = false);

public static class ViewCatalog
{
    public static IReadOnlyList<ViewDefinition> All { get; } =
    [
        new("tree", "サイトツリー", "account_tree", "サイトの親子を樹形図で見せ、レイヤーを重ねる", 10, true),
        new("access", "アクセス", "manage_search", "利用者・組織・グループから、アクセスできるサイトを逆引きする（複数テナントの切り替えつき）", 30, true),
        new("inspection", "点検", "fact_check", "権限の異常（権限がない・承継元がない・循環・無効な対象）、親が見つからないサイト、リンク切れの一覧", 40, true),
        new("er", "ER ビュー", "schema", "テーブルサイトとリンク列の関係図。矢印＝リンク列。リンク切れ・ルックアップ・範囲の絞り込みに対応", 20, true),
        new("org", "組織・グループ", "groups", "テナント → 組織 → 所属する利用者と、グループ → 構成員（入れ子）を、ツリーで見る。無効なもの・グループの入れ子・循環に対応", 35, true),
        new("snapshot", "スナップショット", "difference", "現在の状態をスナップショット（JSON）として自分で保存し、2 つの時点の差分（追加・削除・承継の切断と復活・権限の増減）を見る。保存・読み込み・比較はブラウザの中だけで行う", 50, true),
        new("usage", "利用者", "groups", "利用者の使用状況（最終ログインの記録・ロック・無効・二要素認証）を、全体の指標・組織別・表で見る。個人の行動の情報になるため、認証が有効なときだけ出す", 60, true, RequiresAuth: true),
    ];
}
