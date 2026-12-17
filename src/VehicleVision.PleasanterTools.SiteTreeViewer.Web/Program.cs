using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Export;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Inspection;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Links;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Views;
using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.Core.Web;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Access;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Usage;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Org;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tenants;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Writing;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing.Operations;

// 既定は localhost にだけ待ち受ける。変えるとき（--urls か ASPNETCORE_URLS）は、認証が要る（Issue #3。起動の検査で、満たさなければ止まる）
const string DefaultUrl = "http://127.0.0.1:5280";

// 秘密の鍵の生成: dotnet VehicleVision.PleasanterTools.SiteTreeViewer.Web.dll secret-key [出力先のファイル]
if (args.Length > 0 && args[0] == "secret-key")
{
    return VehicleVision.PleasanterTools.Core.Security.SecretKeyCommand.Run(
        args.Length > 1 ? args[1] : null, Console.Out, Console.Error, "SITETREEVIEWER_AUTH_SECRETKEY") ? 0 : 1;
}

var builder = WebApplication.CreateBuilder(args);
try
{
    // Docker secrets などで、鍵・トークンをファイルから読む（SITETREEVIEWER_AUTH_SECRETKEY_FILE=/run/secrets/...）。環境変数に値を載せない
    builder.Configuration.AddInMemoryCollection(SecretFiles.ReadEnvironment(
        AuthSettings.Prefix,
        name => name is PasswordAuthOptions.SecretKeySetting or PasswordAuthOptions.SetupTokenSetting));
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine($"Configuration error: {ex.Message}");
    return 2;
}

if (string.IsNullOrEmpty(builder.Configuration["urls"]) && string.IsNullOrEmpty(builder.Configuration["ASPNETCORE_URLS"]))
{
    builder.WebHost.UseUrls(DefaultUrl);
}

PleasanterOptions options;
try
{
    options = PleasanterOptions.FromSettings(name => builder.Configuration[name], builder.Environment.ContentRootPath);
}
catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException)
{
    // 接続文字列は文言に含まれない
    Console.Error.WriteLine($"Configuration error: {ex.Message}");
    return 2;
}

AuthSettings auth;
try
{
    auth = AuthSettings.FromConfiguration(builder.Configuration);
}
catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
{
    Console.Error.WriteLine($"Configuration error: {ex.Message}");
    return 2;
}

// 安全側の起動検査: 認証を無効にできるのは localhost だけの待ち受けのときだけ。非 localhost は、認証・Host の許可リスト・HTTPS・転送ヘッダの設定がそろわなければ起動しない
var listenUrls = ListenUrls.Split(builder.Configuration["urls"] ?? builder.Configuration["ASPNETCORE_URLS"]);
if (listenUrls.Count == 0)
{
    listenUrls = [DefaultUrl];
}

auth = auth with { Exposed = !ListenUrls.IsLoopbackOnly(listenUrls) || auth.HasPublicHosts };
var authErrors = auth.Validate(listenUrls, options.TenantId);
if (authErrors.Count > 0)
{
    foreach (var error in authErrors)
    {
        Console.Error.WriteLine($"Configuration error: {error}");
    }

    return 2;
}

// 書き込み（Issue #29・#33）。既定は無効で、無効のあいだは、書き込みの経路・部品を一切登録しない。矛盾する設定は起動しない
WriteOptions writeOptions;
try
{
    writeOptions = WriteOptions.FromSettings(name => builder.Configuration[name]);
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine($"Configuration error: {ex.Message}");
    return 2;
}

var writeErrors = writeOptions.Validate(WriteServiceExtensions.EnvironmentOf(auth));
if (writeErrors.Count > 0)
{
    foreach (var error in writeErrors)
    {
        Console.Error.WriteLine($"Configuration error: {error}");
    }

    return 2;
}

// 複数テナント（Issue #9）: 認証が有効なら、見てよいテナントを明示しなければ起動しない（安全側）
if (TenantAccess.StartupError(options, auth.Enabled) is { } tenantError)
{
    Console.Error.WriteLine($"Configuration error: {tenantError}");
    return 2;
}

var loopbackOnly = ListenUrls.IsLoopbackOnly(listenUrls);

builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull);
builder.Services.AddSingleton(options);
// 読み取り専用の Pleasanter の DB。認証用の保存先（読み書きできる別の DB）とは別
builder.Services.AddSingleton(new PleasanterReader(options));
// 要求ごとの読み取り（IPleasanterReader・IPleasanterAccessReader）は、見てよいテナントを確かめてから渡す（Tenants/TenantScope.cs）
builder.Services.AddTenantScope();
builder.Services.AddSiteTreeViewerAuth(builder.Configuration, builder.Environment.ContentRootPath, auth);
builder.Services.AddLayer<VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers.ExposureLayer>();
builder.Services.AddSiteTreeViewerLayers();
builder.Services.AddLayer<InheritImpactLayer>();
builder.Services.AddLayer<VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers.InvalidPrincipalLayer>();
builder.Services.AddLayer<PermissionDiffLayer>();
builder.Services.AddLayer<VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers.RecordPermissionLayer>();
builder.Services.AddLayer<VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers.ScriptLayer>();
builder.Services.AddLayer<VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers.ApiCountLayer>();
builder.Services.AddLayer<VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers.StampLayer>();
builder.Services.AddLayer<VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers.SettingsPresenceLayer>();
builder.Services.AddLayer<VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers.ColumnAccessLayer>();
builder.Services.AddLayer<VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers.SiteStateLayer>();
builder.Services.AddLayer<VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers.AggregateLayer>();
builder.Services.AddLayer<VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers.VolumeLayer>();
builder.Services.AddSiteTreeViewerWrite(writeOptions, auth);
builder.Services.AddWriteOperation<VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing.Operations.SitePermissionsOperation>();
builder.Services.AddWriteOperation<VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing.Operations.InheritPermissionOperation>();
builder.Services.AddWriteOperation<MoveSiteOperation>();

var app = builder.Build();

if (auth.Enabled)
{
    // 認証用の保存先の表を作る（Core.Data の共有マイグレーション。複数台でも排他ロックで 1 回だけ）
    var authDb = app.Services.GetRequiredService<AuthServiceExtensions.AuthDatabaseInfo>();
    await AuthDatabase.Instance.Migrator.MigrateUpWithLockAsync(
        authDb.Provider, authDb.ConnectionString, AppDatabase.DefaultMigrationLockTimeout).ConfigureAwait(false);

    if (auth.Password.Enabled && await app.Services.GetRequiredService<IAdminUserStore>().CountAsync().ConfigureAwait(false) == 0)
    {
        // 最初の管理者がまだ存在しない。作るまで、アプリ専用のアカウントでは入れない
        app.Logger.LogWarning(
            auth.Exposed && auth.Password.SetupToken is null
                ? "No administrator exists yet, and {Setting} is not set, so the first administrator cannot be created. Set it, restart, and open the login page."
                : "No administrator exists yet. Open the login page to create the first administrator (it works only until one exists).",
            PasswordAuthOptions.SetupTokenSetting);
    }
}
else
{
    app.Logger.LogWarning("Authentication is disabled (localhost only). Do not use this setting for anything but local development.");
}

// 公開のサブパス（/sitetree など）の外は知らないものとして返す。元のパスを覚えておく（根の末尾スラッシュを揃えるため）
app.Use((context, next) =>
{
    context.Items["SiteTreeViewer.OriginalPath"] = context.Request.Path.Value;
    return next(context);
});
app.UseConfiguredForwardedHeaders(auth);
app.UseStrictPathBase(auth.PathBase);

app.Use(async (context, next) =>
{
    var probe = PathBaseMiddleware.IsProbe(context.Request.Path);
    var hostAllowed = probe || (auth.HasPublicHosts
        ? HostAllowList.IsAllowed(context.Request.Host.Value, auth.AllowedHosts)
        : !loopbackOnly || LoopbackHostPolicy.IsAllowed(context.Request.Host.Value));
    if (!hostAllowed)
    {
        context.Response.StatusCode = StatusCodes.Status421MisdirectedRequest;
        return;
    }

    // 相対 URL（js・css・api）が正しく解決されるよう、根は末尾スラッシュ付きへ揃える
    if (auth.PathBase.IsConfigured && context.Request.Path == "/" && HttpMethods.IsGet(context.Request.Method)
        && context.Items["SiteTreeViewer.OriginalPath"] is string original && !original.EndsWith('/'))
    {
        context.Response.Redirect(auth.PathBase.Value.Value + "/");
        return;
    }

    // /login は /login/ へ（静的ファイルの既定の文書が、末尾スラッシュ付きで効く。エンドポイントにすると静的ファイルが後回しになる）
    if (context.Request.Path.Equals("/login", StringComparison.OrdinalIgnoreCase) && HttpMethods.IsGet(context.Request.Method))
    {
        context.Response.Redirect((context.Request.PathBase.Value ?? string.Empty) + "/login/");
        return;
    }

    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    await next().ConfigureAwait(false);
});

// 生存確認（認証なし）。/ready は認証用の保存先に繋がるか（認証が無効なら、そのまま ok）
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));
app.MapGet("/ready", async (HttpContext http, CancellationToken ct) =>
{
    if (!auth.Enabled)
    {
        return Results.Ok(new { status = "ready" });
    }

    var authDb = http.RequestServices.GetRequiredService<AuthServiceExtensions.AuthDatabaseInfo>();
    var failure = await AuthDatabase.Instance.Migrator.WaitForDatabaseAsync(authDb.Provider, authDb.ConnectionString, TimeSpan.Zero, ct).ConfigureAwait(false);
    return failure is null ? Results.Ok(new { status = "ready" }) : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
});

// 認証が有効なら、ここから先（画面・静的ファイル・/api）はすべてセッションが要る
if (auth.Enabled)
{
    app.UseSessionGate(auth);
    app.MapAuth(auth);
}
else
{
    app.MapGet("/auth/methods", () => Results.Ok(new { enabled = false, methods = Array.Empty<object>() }));
    app.MapGet("/auth/me", () => Results.Ok(new { enabled = false }));
}

// /api の要求で、見てよいテナントを決める（認証の関門より後）
app.UseTenantScope(options, auth, app.Services.GetRequiredService<PleasanterReader>());

// ルーティングは、サブパスを剥がした後に行う（既定は先頭で行われ、サブパス付きの経路に当たらない）
app.UseRouting();
app.UseDefaultFiles();
app.UseStaticFiles();

var api = app.MapGroup("/api");

api.MapGet("/views", () => ViewCatalog.All.Where(v => v.Available && (auth.Enabled || !v.RequiresAuth)).OrderBy(v => v.Order));

api.MapGet("/layers", (LayerRegistry layers) => layers.Definitions);

// テナントの切り替え（見てよいテナントだけ）と、利用者のアクセスの逆引き（Issue #9）
api.MapGet("/tenants", (HttpContext http, PleasanterReader baseReader, CancellationToken ct) =>
    TenantScope.ListAsync(http, options, auth, baseReader, ct));
api.MapAccess();
if (auth.Enabled)
{
    // 利用者の使用状況は、個人の行動の情報なので、認証が有効なときだけ登録する（Issue #94）
    api.MapUsage();
}
api.MapOrg();

// 書き込みの共通の経路。有効なときだけ登録する（無効なら、下の MapFallback の 404 になり、既存の動作は変わらない）
if (writeOptions.Enabled)
{
    api.MapWrite(writeOptions, auth);
    api.MapSitePermissions();
    api.MapInheritPermission();
}

// サイトの一覧と、見つからない親（ゴミ箱にあるか、見つからないか）
api.MapGet("/tree", async (IPleasanterReader reader, CancellationToken ct) =>
    await VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash.SiteTreeData.LoadAsync(reader, ct).ConfigureAwait(false));

api.MapGet("/users", async (IPleasanterReader reader, CancellationToken ct) =>
{
    var users = await reader.GetUsersAsync(ct).ConfigureAwait(false);
    var depts = (await reader.GetDeptsAsync(ct).ConfigureAwait(false)).ToDictionary(d => d.DeptId);
    return users.Select(u => new
    {
        u.UserId,
        u.LoginId,
        u.Name,
        u.Disabled,
        DeptName = depts.TryGetValue(u.DeptId, out var d) ? d.DeptName : null,
    });
});

api.MapGet("/layers/{id}", async (string id, HttpRequest request, LayerRegistry layers, IPleasanterReader reader, CancellationToken ct) =>
{
    var layer = layers.Find(id);
    if (layer is null)
    {
        return Results.NotFound(new { error = "The layer was not found." });
    }

    var parameters = layer.Definition.Parameters
        .Where(p => request.Query.ContainsKey(p.Name))
        .ToDictionary(p => p.Name, p => request.Query[p.Name].ToString(), StringComparer.Ordinal);
    try
    {
        return Results.Ok(await layer.LoadAsync(new LayerContext(reader), parameters, ct).ConfigureAwait(false));
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message.Split('\n')[0] });
    }
});

api.MapGet("/links", async (IPleasanterReader reader, CancellationToken ct) =>
    await LinkInspector.InspectAsync(reader, ct).ConfigureAwait(false));

// 書き出し用の一覧（サイトごとの承継元と実効の権限の中身）。読み取りだけ。接続文字列・認証情報は持たない。範囲の絞り込みと CSV・JSON への整形は画面側
api.MapGet("/export/sites", async (HttpContext http, IPleasanterReader reader, CancellationToken ct) =>
{
    http.Response.Headers.CacheControl = "no-store";
    return Results.Ok(await SiteExportBuilder.LoadAsync(reader, ct).ConfigureAwait(false));
});
// 点検ビュー（権限の異常とリンク切れ）。読み取りだけ。認証が有効なら、/api の関門の対象
api.MapGet("/inspection", async (IPleasanterReader reader, CancellationToken ct) =>
    await SiteInspector.InspectAsync(reader, ct).ConfigureAwait(false));

api.MapFallback(() => Results.NotFound(new { error = "Not found." }));

app.UseExceptionHandler(handler => handler.Run(async context =>
{
    // 例外の文言（接続先など）は返さない
    context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
    await context.Response.WriteAsJsonAsync(new { error = "Failed to read the Pleasanter database. Check the connection settings and the server log." }).ConfigureAwait(false);
}));

// 起動時に Pleasanter の DB へ接続できるかを確かめる。DB が後から起動することもあるため、失敗しても止めず、案内だけを出す（接続文字列・パスワードは出さない）
using (var probeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
{
    var probeFailure = await app.Services.GetRequiredService<PleasanterReader>().CheckConnectionAsync(probeTimeout.Token).ConfigureAwait(false);
    if (probeFailure is not null)
    {
        app.Logger.LogWarning(
            "Cannot connect to the Pleasanter database ({Provider}). Check {Setting}, the network and the credentials. Reason: {Reason}",
            options.Provider,
            SiteTreeViewerDatabase.Instance.ConnectionStringSetting,
            probeFailure);
    }
}

await app.RunAsync().ConfigureAwait(false);
return 0;

/// <summary>統合テストなどから参照するための印。</summary>
public partial class Program;
