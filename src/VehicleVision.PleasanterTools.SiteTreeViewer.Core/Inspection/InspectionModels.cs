using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Links;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Inspection;

/// <summary>点検の項目の ID（画面・API で使う）。</summary>
public static class InspectionKinds
{
    public const string NoPermission = "noPermission";
    public const string InheritMissing = "inheritMissing";
    public const string InheritCycle = "inheritCycle";
    public const string ParentMissing = "parentMissing";
    public const string InvalidPrincipal = "invalidPrincipal";
    public const string BrokenLink = "brokenLink";
}

/// <summary>所見の理由の符号。画面はこれでアイコンを選ぶ。</summary>
public static class InspectionReasons
{
    public const string Empty = "Empty";

    /// <summary>見つからない（<c>Sites</c> にも <c>Sites_deleted</c> にもない。物理的に削除済み、または存在しない）。</summary>
    public const string Missing = "Missing";

    /// <summary>ゴミ箱にある（<c>Sites_deleted</c> にある。ゴミ箱から戻せる）。符号は <c>Deleted</c> のまま。</summary>
    public const string Deleted = "Deleted";

    public const string ParentCycle = "ParentCycle";
    public const string InheritCycle = "InheritCycle";
    public const string Disabled = "Disabled";
    public const string NoTarget = "NoTarget";
    public const string Unreadable = "Unreadable";
}

/// <summary>点検で見つけた 1 件。<paramref name="RelatedSiteId"/> があれば、画面はそのサイトへのリンクも出す。</summary>
public sealed record InspectionFinding(long SiteId, string Title, string Reason, string Detail, long? RelatedSiteId = null);

/// <summary>点検の 1 項目と、その所見（0 件でも項目は出す）。</summary>
public sealed record InspectionItem(
    string Kind,
    string Name,
    string ShortName,
    string Icon,
    string Description,
    IReadOnlyList<InspectionFinding> Findings);

public sealed record InspectionSummary(int Sites, int Links, int Findings);

public sealed record InspectionReport(IReadOnlyList<InspectionItem> Items, InspectionSummary Summary);

/// <summary>点検の判定に渡す、読み取り済みのデータ。</summary>
public sealed record InspectionInput(
    IReadOnlyList<SiteNode> Sites,
    IReadOnlyList<SiteInheritance> Inheritances,
    IReadOnlyList<PermissionRow> Permissions,
    IReadOnlyList<DeptInfo> Depts,
    IReadOnlyList<GroupInfo> Groups,
    IReadOnlyList<UserInfo> Users,
    GoneSites Gone,
    LinkReport Links);
