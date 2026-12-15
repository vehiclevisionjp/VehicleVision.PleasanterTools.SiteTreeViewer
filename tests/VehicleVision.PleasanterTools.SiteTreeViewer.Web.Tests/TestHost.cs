using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using VehicleVision.PleasanterTools.Core.Web;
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

/// <summary>Pleasanter への問い合わせの代役。cookie は覚えておく（転送した内容を確かめるため）。</summary>
public sealed class FakeVerifier : IPleasanterSessionVerifier
{
    public PleasanterSessionResult Result { get; set; } = PleasanterSessionResult.Unauthenticated("no-cookie");

    public int Calls { get; private set; }

    public string? LastCookieHeader { get; private set; }

    public Task<PleasanterSessionResult> VerifyAsync(StringValues cookieHeaders, IPleasanterSsoVerificationOptions options, CancellationToken cancellationToken = default)
    {
        Calls++;
        LastCookieHeader = PleasanterSessionVerifier.BuildCookieHeader(cookieHeaders, options).Header;
        return Task.FromResult(Result);
    }

    public static PleasanterSessionResult Admin(int tenant = 1, int userId = 2, string loginId = "stv-admin") =>
        new(PleasanterSessionStatus.Authenticated, new PleasanterIdentity(tenant, userId, loginId, "Name"));
}

/// <summary>Pleasanter の利用者の行の代役。</summary>
public sealed class FakeAdminLookup : IPleasanterAdminLookup
{
    public Dictionary<int, UserAdminInfo> Rows { get; } = new()
    {
        [2] = new(1, 2, "stv-admin", false, true),
        [3] = new(1, 3, "stv-user", false, false),
    };

    public bool Throw { get; set; }

    public Task<UserAdminInfo?> FindUserAdminAsync(int userId, CancellationToken cancellationToken)
    {
        if (Throw)
        {
            throw new InvalidOperationException("db down");
        }

        return Task.FromResult(Rows.GetValueOrDefault(userId));
    }
}

public sealed class AppFixture : IDisposable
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
        Lookup = new FakeAdminLookup();
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(Time);
                services.AddSingleton<IPleasanterSessionVerifier>(Verifier);
                services.AddSingleton<IPleasanterAdminLookup>(Lookup);
            }));
    }

    public WebApplicationFactory<Program> Factory { get; }

    public ManualTime Time { get; }

    public FakeVerifier Verifier { get; }

    public FakeAdminLookup Lookup { get; }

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
