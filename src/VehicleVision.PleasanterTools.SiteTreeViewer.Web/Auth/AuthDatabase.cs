using System.Runtime.CompilerServices;
using VehicleVision.PleasanterTools.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>
/// 認証用の保存先（アプリ自身の書き込める DB）。<b>Pleasanter の DB とは別</b>で、Pleasanter の DB は読み取り専用のまま変えない。
/// 設定名は ID <c>sitetreeviewer-auth</c> から決まる
/// （<c>SITETREEVIEWER_AUTH_DB_PROVIDER</c>・<c>SITETREEVIEWER_AUTH_DB_CONNECTIONSTRING</c>・<c>SITETREEVIEWER_AUTH_DB_ALLOW_INSECURE</c>）。
/// 既定は SQLite（<c>App_Data/sitetreeviewer-auth.db</c>）。表は Core.Data の共有マイグレーション（<c>Core_*</c>）だけで、本アプリ固有のマイグレーションは持たない。
/// </summary>
public static class AuthDatabase
{
    public static AppDatabase Instance { get; } = new("sitetreeviewer-auth", typeof(AuthDatabase).Assembly);

    // CA2255 は「ライブラリでの [ModuleInitializer]」への注意。ここは再利用するライブラリではなく、このツールのデータ層
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Initialize() => _ = Instance;
}
