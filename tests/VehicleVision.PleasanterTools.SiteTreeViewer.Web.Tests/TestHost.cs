using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using VehicleVision.PleasanterTools.Core.Web;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;
using SessionLink = VehicleVision.PleasanterTools.SessionLink;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

/// <summary>設定は環境変数で渡す（本物の入口と同じ）。環境変数を使うので、テストは並列にしない（<see cref="WebCollection"/>）。</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WebCollection
{
    public const string Name = "web";
}

/// <summary>進められる時計。</summary>
public sealed class ManualTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan span) => _now += span;
}

/// <summary>Pleasanter への問い合わせの代役。クッキーの選別は、本物（SessionLink の <c>GetForwardingCookie</c>）と同じ。転送した内容を覚えておく。</summary>
internal sealed class FakeVerifier : IPleasanterIdentityVerifier
{
    private readonly SessionLink.PleasanterSsoClient _cookies = new(new SessionLink.PleasanterSsoOptions { BaseUrl = new Uri("https://pleasanter.invalid/") });

    public PleasanterVerification Result { get; set; } = PleasanterVerification.Unauthenticated("no-cookie");

    /// <summary>所属の確認の結果（許可した組織・グループの指定があるときだけ使われる）。</summary>
    public PleasanterMembershipVerdict Membership { get; set; } = new(PleasanterMembershipStatus.Allowed, "ok");

    public int Calls { get; private set; }

    public string? LastCookieHeader { get; private set; }

    public string? GetForwardingCookie(IEnumerable<string> cookieHeaders) => _cookies.GetForwardingCookie(cookieHeaders);

    public Task<PleasanterVerification> VerifyAsync(IEnumerable<string> cookieHeaders, System.Net.IPAddress? trustedClientIp, CancellationToken cancellationToken)
    {
        Calls++;
        LastCookieHeader = _cookies.GetForwardingCookie(cookieHeaders);
        return Task.FromResult(Result);
    }

    public Task<PleasanterMembershipVerdict> CheckMembershipAsync(
        IEnumerable<string> cookieHeaders, int tenantId, VerifiedPleasanterUser identity, System.Net.IPAddress? trustedClientIp, CancellationToken cancellationToken) =>
        Task.FromResult(Membership);

    public static PleasanterVerification Admin(int tenant = 1, int userId = 2, string loginId = "stv-admin", bool? tenantManager = true) =>
        PleasanterVerification.Admin(tenant, userId, loginId, tenantManager);
}

internal sealed class AppFixture : IDisposable
{
    private readonly Dictionary<string, string?> _previous = [];
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), "stv-test-" + Guid.NewGuid().ToString("N") + ".db");

    public AppFixture(Dictionary<string, string>? extra = null, bool authEnabled = true)
    {
        var settings = new Dictionary<string, string>
        {
            ["SITETREEVIEWER_DB_PROVIDER"] = "PostgreSql",
            ["SITETREEVIEWER_DB_CONNECTIONSTRING"] = "Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x",
            ["SITETREEVIEWER_DB_ALLOW_INSECURE"] = "true",
            ["SITETREEVIEWER_PLEASANTER_TENANT_ID"] = "1",
            ["SITETREEVIEWER_AUTH_ENABLED"] = authEnabled ? "true" : "false",
            ["SITETREEVIEWER_AUTH_DB_CONNECTIONSTRING"] = "Data Source=" + _dbFile,
            ["SITETREEVIEWER_PLEASANTERSSO_ENABLED"] = authEnabled ? "true" : "false",
            ["SITETREEVIEWER_PLEASANTERSSO_INTERNALBASEURL"] = "http://pleasanter.invalid/",
            ["SITETREEVIEWER_PLEASANTERSSO_LOGINURL"] = "/users/login",
        };
        foreach (var pair in extra ?? [])
        {
            settings[pair.Key] = pair.Value;
        }

        foreach (var pair in settings)
        {
            _previous[pair.Key] = Environment.GetEnvironmentVariable(pair.Key);
            Environment.SetEnvironmentVariable(pair.Key, pair.Value);
        }

        Time = new ManualTime();
        Verifier = new FakeVerifier();
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(Time);
                services.AddSingleton<IPleasanterIdentityVerifier>(Verifier);
            }));
    }

    public WebApplicationFactory<Program> Factory { get; }

    public ManualTime Time { get; }

    public FakeVerifier Verifier { get; }

    /// <summary>リダイレクトを追わず、cookie を自動で管理しない（Set-Cookie を自分で見るため）。</summary>
    public HttpClient NewClient(string host = "localhost") =>
        Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false, BaseAddress = new Uri($"http://{host}") });

    public static string? SessionCookie(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.FirstOrDefault(v => v.StartsWith("sitetreeviewer_session=", StringComparison.Ordinal))
            : null;

    /// <summary>管理者としてログインし、以降の要求に付ける cookie の値を返す。</summary>
    public async Task<string> SignInAsync(HttpClient client)
    {
        Verifier.Result = FakeVerifier.Admin();
        var response = await client.GetAsync("/auth/pleasanter/callback");
        var cookie = SessionCookie(response) ?? throw new InvalidOperationException("no session cookie: " + response.Headers.Location);
        return cookie.Split(';')[0];
    }

    public void Dispose()
    {
        Factory.Dispose();
        foreach (var pair in _previous)
        {
            Environment.SetEnvironmentVariable(pair.Key, pair.Value);
        }

        foreach (var file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(_dbFile) + "*"))
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // 使用中なら残す（一時ファイル）
            }
        }
    }
}

internal static class RequestExtensions
{
    public static HttpRequestMessage With(this HttpRequestMessage request, string name, string value)
    {
        request.Headers.TryAddWithoutValidation(name, value);
        return request;
    }
}
