using VehicleVision.PleasanterTools.DotNetClient;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Writing;

/// <summary>書き込み機能（Issue #29・#33）の DI の登録。<b>無効なら、何も登録しない</b>（書き込みの経路が一切開かない）。</summary>
public static class WriteServiceExtensions
{
    /// <summary>書き込みの設定と、起動時の検査に使う前提を、認証の設定から作る。</summary>
    internal static WriteEnvironment EnvironmentOf(AuthSettings auth) =>
        new(
            auth.Enabled,
            auth.Pleasanter.Enabled,
            auth.Password.Enabled || auth.Saml.Enabled,
            auth.Pleasanter.InternalBaseUrl?.ToString().TrimEnd('/'));

    /// <summary>
    /// 書き込みの部品を登録する。有効なときだけ、窓口・資格情報の決定・操作の登録簿・共通の流れを足す。
    /// 各操作（移動・承継・権限）は、<see cref="AddWriteOperation{T}"/> で足す（<see cref="IWriteOperation"/> を実装する）。
    /// </summary>
    internal static IServiceCollection AddSiteTreeViewerWrite(this IServiceCollection services, WriteOptions options, AuthSettings auth)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(auth);
        services.AddSingleton(options);
        if (!options.Enabled)
        {
            return services;
        }

        var baseUrl = options.EffectiveBaseUrl(EnvironmentOf(auth))
            ?? throw new InvalidOperationException("The Pleasanter URL for writing is not set.");
        services.AddSingleton<IPleasanterWriteClient>(_ => new DotNetWriteClient(PleasanterHttp.CreateClient(), baseUrl, options.AllowInsecureHttp));
        services.AddSingleton<WriteOperationRegistry>(sp => new WriteOperationRegistry(sp.GetServices<IWriteOperation>()));
        services.AddSingleton<WriteRunner>();
        return services;
    }

    /// <summary>書き込みの操作 1 種類を登録する。書き込みが無効でも呼んでよい（登録簿・経路は、有効なときだけ使われる）。</summary>
    public static IServiceCollection AddWriteOperation<T>(this IServiceCollection services)
        where T : class, IWriteOperation
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton<IWriteOperation, T>();
        return services;
    }
}
