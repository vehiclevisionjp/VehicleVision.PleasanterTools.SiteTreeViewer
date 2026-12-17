using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tenants;

/// <summary>
/// 複数テナントの切り替え（Issue #9）。<b>要求ごとに、見てよいテナントかを確かめてから</b>、そのテナントだけを読む読み取りを渡す。
/// 見てよいテナントの範囲は <see cref="TenantAccess"/>（認証の方式ごと。方式 1 は設定した 1 テナントだけ）。許可されなければ 403 で、テナントが在るかも明かさない。
/// </summary>
internal static class TenantScope
{
    private const string ReaderKey = "SiteTreeViewer.TenantReader";
    private const string TenantKey = "SiteTreeViewer.TenantId";

    /// <summary>この要求で決まったテナント（<see cref="UseTenantScope"/> の後）。絞らないなら <c>null</c>。</summary>
    internal static int? TenantIdOf(HttpContext http) => http.Items[TenantKey] as int?;

    /// <summary>切り替えの指定（<c>tenantId</c> クエリ）。</summary>
    public const string QueryName = "tenantId";

    /// <summary>要求ごとの、テナントを絞った読み取りを登録する（<c>/api</c> の要求だけ。<see cref="UseTenantScope"/> が決める）。</summary>
    public static IServiceCollection AddTenantScope(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<IPleasanterReader>(sp => Current(sp));
        services.AddScoped<IPleasanterAccessReader>(sp => Current(sp));
        services.AddScoped<IUserUsageReader>(sp => Current(sp));
        services.AddScoped<IOrgTreeReader>(sp => Current(sp));
        // 操作用の利用者の API キーの読み取り（書き込みが有効なときだけ使う。読むのは Users.ApiKey の 1 行 1 列。ReadOnlyGuard の唯一の例外）
        services.AddScoped<IOperatorKeyReader>(sp => Current(sp));
        return services;
    }

    private static PleasanterReader Current(IServiceProvider sp) =>
        sp.GetRequiredService<IHttpContextAccessor>().HttpContext?.Items[ReaderKey] as PleasanterReader
        ?? throw new InvalidOperationException("The tenant was not resolved for this request.");

    /// <summary>方式 1（Pleasanter のログイン）で入った本人か。</summary>
    internal static bool ViaPleasanter(HttpContext http) =>
        AuthItems.Get(http)?.Via == SessionVia.Pleasanter;

    internal static IReadOnlyList<int>? AllowedFor(HttpContext http, PleasanterOptions options, AuthSettings auth) =>
        TenantAccess.Allowed(options, auth.Enabled, ViaPleasanter(http));

    /// <summary>
    /// <c>/api</c> の要求で、テナントを決める。<b>認証の関門より後</b>に置く（誰が入ったかが要る）。
    /// 決められない・許可されないなら、ここで断る（読み取りを渡さない）。
    /// </summary>
    public static IApplicationBuilder UseTenantScope(this IApplicationBuilder app, PleasanterOptions options, AuthSettings auth, PleasanterReader baseReader) =>
        app.Use(async (http, next) =>
        {
            // 一覧の取得（/api/tenants）は、自分で許可の範囲を絞る
            if (!http.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
                || http.Request.Path.Equals("/api/tenants", StringComparison.OrdinalIgnoreCase))
            {
                await next(http).ConfigureAwait(false);
                return;
            }

            var choice = TenantAccess.Resolve(options, AllowedFor(http, options, auth), http.Request.Query[QueryName].ToString());
            switch (choice.Status)
            {
                case TenantChoiceStatus.Invalid:
                    http.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await http.Response.WriteAsJsonAsync(new { error = "The tenantId is not a number." }).ConfigureAwait(false);
                    return;
                case TenantChoiceStatus.Forbidden:
                    http.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await http.Response.WriteAsJsonAsync(new { error = "The tenant cannot be shown." }).ConfigureAwait(false);
                    return;
            }

            http.Items[ReaderKey] = baseReader.ForTenant(choice.TenantId);
            http.Items[TenantKey] = choice.TenantId;
            await next(http).ConfigureAwait(false);
        });

    /// <summary>切り替えの一覧。見てよいテナントのうち、DB にあるものだけ。</summary>
    public static async Task<IResult> ListAsync(HttpContext http, PleasanterOptions options, AuthSettings auth, PleasanterReader baseReader, CancellationToken ct)
    {
        var allowed = AllowedFor(http, options, auth);
        var choice = TenantAccess.Resolve(options, allowed, http.Request.Query[QueryName].ToString());
        if (choice.Status != TenantChoiceStatus.Ok)
        {
            return choice.Status == TenantChoiceStatus.Invalid
                ? Results.BadRequest(new { error = "The tenantId is not a number." })
                : Results.Json(new { error = "The tenant cannot be shown." }, statusCode: StatusCodes.Status403Forbidden);
        }

        var tenants = (await baseReader.GetTenantsAsync(ct).ConfigureAwait(false))
            .Where(t => allowed is null || allowed.Contains(t.TenantId))
            .Select(t => new { t.TenantId, Name = string.IsNullOrWhiteSpace(t.TenantName) ? $"テナント {t.TenantId}" : t.TenantName })
            .ToList();
        return Results.Ok(new
        {
            tenants,
            current = choice.TenantId,
            switchable = tenants.Count > 1,
        });
    }
}
