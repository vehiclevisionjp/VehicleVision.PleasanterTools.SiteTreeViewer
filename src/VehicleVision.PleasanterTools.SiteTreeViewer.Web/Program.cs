using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Links;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Views;

// 既定は localhost にだけ待ち受ける。認証は第 2 段階（Issue #3）。変えるときは --urls か ASPNETCORE_URLS
const string DefaultUrl = "http://127.0.0.1:5280";

var builder = WebApplication.CreateBuilder(args);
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

builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull);
builder.Services.AddSingleton(options);
builder.Services.AddSingleton<IPleasanterReader>(_ => new PleasanterReader(options));
builder.Services.AddSiteTreeViewerLayers();

var app = builder.Build();

var urls = app.Urls.Count > 0 ? app.Urls : [DefaultUrl];
var loopbackOnly = urls.All(url => Uri.TryCreate(url.Replace("*", "localhost", StringComparison.Ordinal), UriKind.Absolute, out var uri) && (uri.IsLoopback));
if (!loopbackOnly)
{
    app.Logger.LogWarning("Listening on a non-loopback address. This app has no authentication yet and shows the permission structure of Pleasanter.");
}

app.Use(async (context, next) =>
{
    if (loopbackOnly && !LoopbackHostPolicy.IsAllowed(context.Request.Host.Value))
    {
        context.Response.StatusCode = StatusCodes.Status421MisdirectedRequest;
        return;
    }

    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
    await next().ConfigureAwait(false);
});

app.UseDefaultFiles();
app.UseStaticFiles();

var api = app.MapGroup("/api");

api.MapGet("/views", () => ViewCatalog.All.Where(v => v.Available).OrderBy(v => v.Order));

api.MapGet("/layers", (LayerRegistry layers) => layers.Definitions);

api.MapGet("/tree", async (IPleasanterReader reader, CancellationToken ct) =>
    new { sites = await reader.GetSitesAsync(ct).ConfigureAwait(false) });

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

api.MapFallback(() => Results.NotFound(new { error = "Not found." }));

app.UseExceptionHandler(handler => handler.Run(async context =>
{
    // 例外の文言（接続先など）は返さない
    context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
    await context.Response.WriteAsJsonAsync(new { error = "Failed to read the Pleasanter database. Check the connection settings and the server log." }).ConfigureAwait(false);
}));

await app.RunAsync().ConfigureAwait(false);
return 0;

/// <summary>統合テストなどから参照するための印。</summary>
public partial class Program;
