using System.Security.Cryptography.X509Certificates;
using ITfoxtec.Identity.Saml2;
using ITfoxtec.Identity.Saml2.Schemas;
using Microsoft.IdentityModel.Tokens;
using VehicleVision.PleasanterTools.Core.Web;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>Core の設定（<see cref="SamlOptions"/>）を、ITfoxtec の照合設定へ変換する。</summary>
internal static class SamlConfigurationExtensions
{
    /// <summary>設定の証明書だけを信頼し、発行者・受信者・署名の種類を固定する。</summary>
    public static Saml2Configuration ToSaml2Configuration(this SamlOptions options)
    {
        if (!options.Enabled)
        {
            throw new InvalidOperationException("SAML is disabled.");
        }

        var configuration = new Saml2Configuration
        {
            Issuer = options.EntityId,
            SingleSignOnDestination = options.SingleSignOnUrl,
            SingleLogoutDestination = options.SingleLogoutUrl,
            AllowedIssuer = options.IdpEntityId,
            AudienceRestricted = true,
            // 信頼の起点は設定の証明書そのもの。自己署名の IdP も使うため、証明書の連鎖は検証しない
            CertificateValidationMode = System.ServiceModel.Security.X509CertificateValidationMode.None,
            RevocationMode = X509RevocationMode.NoCheck,
        };

        configuration.AllowedAudienceUris.Add(options.EntityId);
        configuration.SignatureValidationCertificates.AddRange(options.IdpCertificates);
        configuration.SignatureValidationAlgorithms.Add(Saml2SecurityAlgorithms.RsaSha256Signature);
        configuration.SignatureValidationAlgorithms.Add(SecurityAlgorithms.RsaSha384Signature);
        configuration.SignatureValidationAlgorithms.Add(SecurityAlgorithms.RsaSha512Signature);
        return configuration;
    }
}
