using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.Core.Web;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>認証の部品を DI へ登録する。</summary>
internal static class AuthServiceExtensions
{
    public static IServiceCollection AddSiteTreeViewerAuth(
        this IServiceCollection services, IConfiguration configuration, string contentRootPath, AuthSettings settings)
    {
        services.AddSingleton(settings);
        services.AddSingleton(TimeProvider.System);
        if (!settings.Enabled)
        {
            // 認証を無効にしている間（localhost だけの開発用）は、保存先へ接続しない
            return services;
        }

        // ---- 認証用の保存先（Pleasanter の DB とは別。読み書きできる）。認証を無効にしている間は、接続しない ----
        var database = AuthDatabase.Instance;
        var provider = database.ParseProvider(configuration[database.ProviderSetting], DatabaseProvider.Sqlite);
        var connectionString = database.ResolveConnectionString(provider, configuration[database.ConnectionStringSetting], contentRootPath);
        var allowInsecure = bool.TryParse(configuration[database.AllowInsecureSetting], out var parsed) && parsed;
        database.EnsureSecure(provider, connectionString, allowInsecure);
        services.AddSingleton(new AuthDatabaseInfo(provider, connectionString));
        services.AddSingleton<IDbConnectionFactory>(new DbConnectionFactory(provider, connectionString));

        services.AddSingleton<ISecretCipher, UnconfiguredSecretCipher>();
        services.AddSingleton<IAdminUserStore>(sp => new AdminUserStore(
            sp.GetRequiredService<IDbConnectionFactory>(),
            sp.GetRequiredService<ISecretCipher>(),
            sp.GetRequiredService<TimeProvider>(),
            database.AppId));
        services.AddSingleton<IAdminSessionStore, AdminSessionStore>();
        services.AddSingleton<IAuditLogStore, AuditLogStore>();
        services.AddSingleton<IRateLimitStore, RateLimitStore>();
        services.AddSingleton<IRateLimitCounter, RateLimitCounter>();
        services.AddSharedRateLimiter();
        services.AddHostedService<RateLimitPurgeService>();
        services.AddSingleton<AuditWriter>();

        // ---- 方式 1: Pleasanter のログイン（cookie の転送による本人確認。HttpClient は cookie を覚えない・転送を追わない） ----
        services.AddSingleton<IPleasanterApiConnectionSource, NoApiKeyConnectionSource>();
        services.AddPleasanterSessionVerifier(new PleasanterSessionVerifierSettings
        {
            SessionProbeKey = "VehicleVision.SiteTreeViewer.SsoProbe",
            BaseUrlSettingName = "(not used: this app holds no Pleasanter API key)",
            ApiKeySettingName = "(not used: this app holds no Pleasanter API key)",
            LoggerCategory = "VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth.PleasanterSessionVerifier",
        });
        services.AddSingleton<PleasanterSignIn>();

        // ---- 方式 3: SAML（SP）。有効なときだけ使う ----
        services.AddSingleton<SamlSignIn>();
        return services;
    }

    /// <summary>認証用の保存先の接続情報。</summary>
    public sealed record AuthDatabaseInfo(DatabaseProvider Provider, string ConnectionString);
}

/// <summary>本アプリは Pleasanter の API キーを持たない（読み取りは DB 接続だけ）。利用者の API 利用が禁止された Pleasanter では、本人を読めずに拒否する。</summary>
internal sealed class NoApiKeyConnectionSource : IPleasanterApiConnectionSource
{
    public Task<PleasanterApiConnectionSettings> GetAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new PleasanterApiConnectionSettings(null, null));
}

/// <summary>TOTP の共有鍵を暗号化する鍵は、方式 2 で要る。まだ設定が無いのに使われたら、止める。</summary>
internal sealed class UnconfiguredSecretCipher : ISecretCipher
{
    public string Protect(string plaintext, string context) => throw new InvalidOperationException("The secret key is not configured.");

    public string Unprotect(string protectedValue, string context) => throw new InvalidOperationException("The secret key is not configured.");
}
