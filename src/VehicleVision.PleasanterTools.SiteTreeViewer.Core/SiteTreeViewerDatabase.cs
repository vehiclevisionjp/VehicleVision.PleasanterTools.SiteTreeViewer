using System.Runtime.CompilerServices;
using VehicleVision.PleasanterTools.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core;

/// <summary>
/// このツールの DB 設定名を導く。設定名は ID <c>sitetreeviewer</c> から決まる
/// （<c>SITETREEVIEWER_DB_PROVIDER</c> / <c>SITETREEVIEWER_DB_CONNECTIONSTRING</c> / <c>SITETREEVIEWER_DB_ALLOW_INSECURE</c>）。
/// 本ツールは Pleasanter の DB を読むだけで、自前のテーブルもマイグレーションも持たない。
/// </summary>
public static class SiteTreeViewerDatabase
{
    public static AppDatabase Instance { get; } = new("sitetreeviewer", typeof(SiteTreeViewerDatabase).Assembly);

    // CA2255 は「ライブラリでの [ModuleInitializer]」への注意。ここは再利用するライブラリではなく、このツールのデータ層
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Initialize() => _ = Instance;
}
