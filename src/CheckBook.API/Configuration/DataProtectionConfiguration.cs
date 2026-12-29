using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using CheckBook.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;

namespace CheckBook.API.Configuration
{
    /// <summary>
    /// 256-bit master key material derived from DATA_PROTECTION_KEY for encrypting DataProtection XML keys at rest.
    /// </summary>
    public sealed class AesGcmKeyMaterial
    {
        public byte[] Key { get; }

        private AesGcmKeyMaterial(byte[] key)
        {
            Key = key;
        }

        public static AesGcmKeyMaterial FromSecret(string secret)
        {
            if (string.IsNullOrWhiteSpace(secret))
            {
                throw new ArgumentException("DATA_PROTECTION_KEY must not be empty.", nameof(secret));
            }

            var keyBytes = SHA256.HashData(Encoding.UTF8.GetBytes(secret.Trim()));
            return new AesGcmKeyMaterial(keyBytes);
        }
    }

    /// <summary>
    /// Encrypts ASP.NET Core DataProtection key XML payloads using AES-256-GCM before persisting them to PostgreSQL.
    /// </summary>
    public sealed class AesGcmXmlEncryptor(AesGcmKeyMaterial keyMaterial) : IXmlEncryptor
    {
        private readonly AesGcmKeyMaterial _keyMaterial = keyMaterial;

        public EncryptedXmlInfo Encrypt(XElement plaintextElement)
        {
            ArgumentNullException.ThrowIfNull(plaintextElement);

            var plaintextBytes = Encoding.UTF8.GetBytes(plaintextElement.ToString(SaveOptions.DisableFormatting));
            var nonce = new byte[AesGcm.NonceByteSizes.MaxSize];
            var tag = new byte[AesGcm.TagByteSizes.MaxSize];
            var ciphertext = new byte[plaintextBytes.Length];

            try
            {
                RandomNumberGenerator.Fill(nonce);
                using var aes = new AesGcm(_keyMaterial.Key, AesGcm.TagByteSizes.MaxSize);
                aes.Encrypt(nonce, plaintextBytes, ciphertext, tag);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintextBytes);
            }

            var encryptedElement = new XElement(
                "encryptedKey",
                new XAttribute("algorithm", "AES-256-GCM"),
                new XAttribute("version", "1"),
                new XElement("nonce", Convert.ToBase64String(nonce)),
                new XElement("tag", Convert.ToBase64String(tag)),
                new XElement("ciphertext", Convert.ToBase64String(ciphertext)));

            return new EncryptedXmlInfo(encryptedElement, typeof(AesGcmXmlDecryptor));
        }
    }

    /// <summary>
    /// Decrypts AES-256-GCM DataProtection key XML payloads stored in PostgreSQL.
    /// </summary>
    public sealed class AesGcmXmlDecryptor : IXmlDecryptor
    {
        private readonly AesGcmKeyMaterial _keyMaterial;

        public AesGcmXmlDecryptor(IServiceProvider services)
        {
            ArgumentNullException.ThrowIfNull(services);
            _keyMaterial = services.GetRequiredService<AesGcmKeyMaterial>();
        }

        public AesGcmXmlDecryptor(AesGcmKeyMaterial keyMaterial)
        {
            ArgumentNullException.ThrowIfNull(keyMaterial);
            _keyMaterial = keyMaterial;
        }

        public XElement Decrypt(XElement encryptedElement)
        {
            ArgumentNullException.ThrowIfNull(encryptedElement);

            var nonceText = encryptedElement.Element("nonce")?.Value
                ?? throw new InvalidOperationException("Encrypted DataProtection XML is missing nonce.");
            var tagText = encryptedElement.Element("tag")?.Value
                ?? throw new InvalidOperationException("Encrypted DataProtection XML is missing tag.");
            var cipherText = encryptedElement.Element("ciphertext")?.Value
                ?? throw new InvalidOperationException("Encrypted DataProtection XML is missing ciphertext.");

            var nonce = Convert.FromBase64String(nonceText);
            var tag = Convert.FromBase64String(tagText);
            var ciphertext = Convert.FromBase64String(cipherText);
            var plaintextBytes = new byte[ciphertext.Length];

            try
            {
                using var aes = new AesGcm(_keyMaterial.Key, tag.Length);
                aes.Decrypt(nonce, ciphertext, tag, plaintextBytes);
                var xmlText = Encoding.UTF8.GetString(plaintextBytes);
                return XElement.Parse(xmlText);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintextBytes);
            }
        }
    }

    public static class DataProtectionConfiguration
    {
        public const int MinimumProductionKeyLength = 24;

        public static bool Configure(
            IServiceCollection services,
            IConfiguration configuration,
            IHostEnvironment environment)
        {
            var dpBuilder = services.AddDataProtection()
                .SetApplicationName("CheckBookERP")
                .PersistKeysToDbContext<ApplicationDbContext>();

            var secret = configuration["DATA_PROTECTION_KEY"]
                ?? configuration["DataProtection:Key"];

            var requiresEncryption = !environment.IsDevelopment() && !environment.IsEnvironment("Testing");

            if (string.IsNullOrWhiteSpace(secret))
            {
                if (requiresEncryption)
                {
                    throw new InvalidOperationException(
                        $"DATA_PROTECTION_KEY environment variable is required in {environment.EnvironmentName} and must be at least {MinimumProductionKeyLength} characters long.");
                }
                return false;
            }

            if (requiresEncryption && secret.Trim().Length < MinimumProductionKeyLength)
            {
                throw new InvalidOperationException(
                    $"DATA_PROTECTION_KEY must be at least {MinimumProductionKeyLength} characters long in {environment.EnvironmentName}.");
            }

            var keyMaterial = AesGcmKeyMaterial.FromSecret(secret);
            services.AddSingleton(keyMaterial);
            services.AddTransient(sp => new AesGcmXmlDecryptor(sp));
            services.Configure<KeyManagementOptions>(options =>
            {
                options.XmlEncryptor = new AesGcmXmlEncryptor(keyMaterial);
            });

            _ = dpBuilder;
            return true;
        }
    }
}
