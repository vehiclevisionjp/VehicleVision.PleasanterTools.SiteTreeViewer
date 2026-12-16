namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core;

/// <summary>権限種別のビット（<c>Permissions.Types</c>）の読み方。</summary>
public static class PermissionBits
{
    public const long Read = 1;
    public const long Create = 2;
    public const long Update = 4;
    public const long Delete = 8;
    public const long Import = 64;
    public const long ManageSite = 128;
    public const long ManagePermission = 256;
    public const long ManageTenant = 1073741824;
    public const long ManageService = 2147483648;

    private static readonly (long Bit, string Key, string Label)[] Bits =
    [
        (1, "Read", "読み取り"),
        (2, "Create", "作成"),
        (4, "Update", "更新"),
        (8, "Delete", "削除"),
        (16, "SendMail", "メール送信"),
        (32, "Export", "エクスポート"),
        (64, "Import", "インポート"),
        (128, "ManageSite", "サイト管理"),
        (256, "ManagePermission", "権限管理"),
    ];

    // 既定のパターン（App_Data/Parameters/Permissions.json の Pattern）
    private static readonly (long Value, string Name)[] Patterns =
    [
        (1, "読み取りのみ"),
        (31, "読み書き"),
        (255, "リーダー"),
        (511, "管理者"),
    ];

    public static IReadOnlyList<string> Names(long type) =>
        Bits.Where(b => (type & b.Bit) == b.Bit).Select(b => b.Label).ToList();

    /// <summary>立っているビットの識別子（<c>Read</c>・<c>Create</c> …。書き出しの JSON の値。表記は Pleasanter の権限種別の名前）。</summary>
    public static IReadOnlyList<string> Keys(long type) =>
        Bits.Where(b => (type & b.Bit) == b.Bit).Select(b => b.Key).ToList();

    /// <summary>既定のパターンに一致すれば、その名前（読み取りのみ・読み書き・リーダー・管理者）。</summary>
    public static string? PatternName(long type) =>
        Patterns.Where(p => p.Value == type).Select(p => p.Name).FirstOrDefault();

    /// <summary>画面に出す 1 行（例: 読み書き: 読み取り・作成・更新・削除・メール送信）。</summary>
    public static string Describe(long type)
    {
        if (type == 0)
        {
            return "権限なし";
        }

        var names = string.Join("・", Names(type));
        var pattern = PatternName(type);
        return pattern is null ? names : $"{pattern}: {names}";
    }
}
