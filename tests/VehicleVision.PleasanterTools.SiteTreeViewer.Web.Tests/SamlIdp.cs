using System.IO.Compression;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using ITfoxtec.Identity.Saml2;
using ITfoxtec.Identity.Saml2.Claims;
using ITfoxtec.Identity.Saml2.Schemas;
using Microsoft.IdentityModel.Tokens.Saml2;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

/// <summary>
/// テスト用の IdP（SAML 2.0）。自己署名の証明書で、SP（本アプリ）へ返す応答に署名する。
/// 署名・宛先・受信者・発行者・期限・InResponseTo の検証を、本物の IdP なしで機械で確かめる。
/// </summary>
internal sealed class SamlIdp : IDisposable
{
    public const string EntityId = "https://idp.test/entity";
    public const string SingleSignOnUrl = "https://idp.test/sso";
    public const string SingleLogoutUrl = "https://idp.test/slo";
    public const string SpEntityId = "http://localhost/auth/saml/metadata";
    public static readonly Uri AcsUrl = new("http://localhost/auth/saml/acs");
    public static readonly Uri SloUrl = new("http://localhost/auth/saml/slo");

    public SamlIdp()
    {
        Key = RSA.Create(2048);
        Certificate = new CertificateRequest("CN=fake-idp", Key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
    }

    public RSA Key { get; }

    public X509Certificate2 Certificate { get; }

    public string CertificatePem => Certificate.ExportCertificatePem();

    public void Dispose()
    {
        Certificate.Dispose();
        Key.Dispose();
    }

    /// <summary>SP が出した AuthnRequest（リダイレクト結合）から、要求の ID を読む。</summary>
    public static string RequestIdOf(string redirectLocation)
    {
        var query = HttpUtility.ParseQueryString(new Uri(redirectLocation).Query);
        using var inflater = new DeflateStream(new MemoryStream(Convert.FromBase64String(query["SAMLRequest"]!)), CompressionMode.Decompress);
        using var reader = new StreamReader(inflater, Encoding.UTF8);
        return Regex.Match(reader.ReadToEnd(), "ID=\"([^\"]+)\"").Groups[1].Value;
    }

    private Saml2Configuration Configuration(X509Certificate2? signWith, string? issuer = null) => new()
    {
        Issuer = issuer ?? EntityId,
        SigningCertificate = signWith ?? Certificate,
        SignatureAlgorithm = Saml2SecurityAlgorithms.RsaSha256Signature,
        CertificateValidationMode = System.ServiceModel.Security.X509CertificateValidationMode.None,
        RevocationMode = X509RevocationMode.NoCheck,
    };

    /// <summary>署名した応答（POST 結合の SAMLResponse）を作る。</summary>
    public string Response(
        string inResponseTo,
        string nameId,
        string? sessionIndex = "session-1",
        string? audience = null,
        string? issuer = null,
        Uri? destination = null,
        X509Certificate2? signWith = null,
        bool success = true,
        int lifetimeMinutes = 60,
        IEnumerable<Claim>? extraClaims = null)
    {
        var claims = new List<Claim> { new(Saml2ClaimTypes.NameId, nameId) };
        if (sessionIndex is not null)
        {
            claims.Add(new Claim(Saml2ClaimTypes.SessionIndex, sessionIndex));
        }

        claims.AddRange(extraClaims ?? []);
        var response = new Saml2AuthnResponse(Configuration(signWith, issuer))
        {
            Status = success ? Saml2StatusCodes.Success : Saml2StatusCodes.Responder,
            InResponseTo = new Saml2Id(inResponseTo),
            Destination = destination ?? AcsUrl,
            NameId = new Saml2NameIdentifier(nameId),
            ClaimsIdentity = new ClaimsIdentity(claims),
        };
        if (success)
        {
            response.CreateSecurityToken(audience ?? SpEntityId, subjectConfirmationLifetime: 5, issuedTokenLifetime: lifetimeMinutes);
        }

        var binding = new Saml2PostBinding();
        binding.Bind(response);
        return Regex.Match(binding.PostContent, "name=\"SAMLResponse\" value=\"([^\"]+)\"").Groups[1].Value;
    }

    /// <summary>LogoutRequest（POST 結合の SAMLRequest）を作る。</summary>
    public string LogoutRequest(string nameId, string? sessionIndex, X509Certificate2? signWith = null, bool sign = true)
    {
        var configuration = Configuration(signWith);
        if (!sign)
        {
            configuration.SigningCertificate = null;
        }

        var request = new Saml2LogoutRequest(configuration)
        {
            Destination = SloUrl,
            NameId = new Saml2NameIdentifier(nameId),
            SessionIndex = sessionIndex,
        };
        var binding = new Saml2PostBinding();
        binding.Bind(request);
        return Regex.Match(binding.PostContent, "name=\"SAMLRequest\" value=\"([^\"]+)\"").Groups[1].Value;
    }
}
