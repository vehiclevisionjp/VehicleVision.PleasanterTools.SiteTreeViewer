namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Views;

/// <summary>
/// 画面のビュー（ツリー以外の見え方）の定義。ビューも、レイヤーと同様に後から足せる。
/// <paramref name="Available"/> が <c>false</c> のものは、設計だけで画面に出さない（ER ビューは第 2 段階）。
/// </summary>
public sealed record ViewDefinition(string Id, string Name, string Icon, string Description, int Order, bool Available);

public static class ViewCatalog
{
    public static IReadOnlyList<ViewDefinition> All { get; } =
    [
        new("tree", "サイトツリー", "account_tree", "サイトの親子を樹形図で見せ、レイヤーを重ねる", 10, true),
        new("inspection", "点検", "fact_check", "リンク切れ（リンク先が存在しない・削除済み）の一覧", 20, true),
        new("er", "ER ビュー", "schema", "テーブルサイトとリンク列の関係図（第 2 段階）", 30, false),
    ];
}
