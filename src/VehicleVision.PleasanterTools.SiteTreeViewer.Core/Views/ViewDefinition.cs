namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Views;

/// <summary>
/// 画面のビュー（ツリー以外の見え方）の定義。ビューも、レイヤーと同様に後から足せる。
/// <paramref name="Available"/> が <c>false</c> のものは、設計だけで画面に出さない。
/// </summary>
public sealed record ViewDefinition(string Id, string Name, string Icon, string Description, int Order, bool Available);

public static class ViewCatalog
{
    public static IReadOnlyList<ViewDefinition> All { get; } =
    [
        new("tree", "サイトツリー", "account_tree", "サイトの親子を樹形図で見せ、レイヤーを重ねる", 10, true),
        new("access", "アクセス", "manage_search", "利用者・組織・グループから、アクセスできるサイトを逆引きする（複数テナントの切り替えつき）", 30, true),
        new("inspection", "点検", "fact_check", "権限の異常（権限がない・承継元がない・循環・無効な対象）、親が見つからないサイト、リンク切れの一覧", 40, true),
        new("er", "ER ビュー", "schema", "テーブルサイトとリンク列の関係図。箱＝テーブルサイト、矢印＝リンク列。リンク切れ・ルックアップ・範囲の絞り込みに対応", 20, true),
    ];
}
