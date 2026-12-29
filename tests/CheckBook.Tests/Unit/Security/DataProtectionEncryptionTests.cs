using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Xml.Linq;
using CheckBook.API.Configuration;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace CheckBook.Tests.Unit.Security
{
    public class DataProtectionEncryptionTests
    {
        [Fact]
        public void AesGcmXmlEncryptor_RoundTripsXml_AndDetectsTampering()
        {
            var keyMaterial = AesGcmKeyMaterial.FromSecret("test-secret-data-protection-key-32bytes");
            Assert.Equal(32, keyMaterial.Key.Length);

            var encryptor = new AesGcmXmlEncryptor(keyMaterial);
            var decryptor = new AesGcmXmlDecryptor(keyMaterial);

            var plainXml = new XElement("key",
                new XAttribute("id", Guid.NewGuid()),
                new XElement("masterKey", new XElement("value", "super-secret-ring-material")));

            var encrypted = encryptor.Encrypt(plainXml);
            Assert.Equal(typeof(AesGcmXmlDecryptor), encrypted.DecryptorType);
            Assert.Equal("encryptedKey", encrypted.EncryptedElement.Name.LocalName);
            Assert.Equal("AES-256-GCM", encrypted.EncryptedElement.Attribute("algorithm")?.Value);
            Assert.DoesNotContain("super-secret-ring-material", encrypted.EncryptedElement.ToString());

            var decrypted = decryptor.Decrypt(encrypted.EncryptedElement);
            Assert.Equal(plainXml.ToString(SaveOptions.DisableFormatting), decrypted.ToString(SaveOptions.DisableFormatting));

            // Tampering with ciphertext fails GCM tag verification
            var tampered = new XElement(encrypted.EncryptedElement);
            var cipherEl = tampered.Element("ciphertext")!;
            var rawCipher = Convert.FromBase64String(cipherEl.Value);
            rawCipher[0] ^= 0xFF;
            cipherEl.Value = Convert.ToBase64String(rawCipher);

            Assert.ThrowsAny<CryptographicException>(() => decryptor.Decrypt(tampered));

            // Wrong master key also fails
            var wrongDecryptor = new AesGcmXmlDecryptor(AesGcmKeyMaterial.FromSecret("completely-different-secret-key"));
            Assert.ThrowsAny<CryptographicException>(() => wrongDecryptor.Decrypt(encrypted.EncryptedElement));
        }

        [Fact]
        public void DataProtectionConfiguration_WithKey_EnablesAesGcmEncryptorAndProtectsPayloads()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            var execCtx = new Mock<IExecutionContext>();
            services.AddSingleton(execCtx.Object);
            services.AddDbContext<ApplicationDbContext>(opt => opt
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["DATA_PROTECTION_KEY"] = "integration-test-data-protection-secret-key-2026"
                })
                .Build();

            var env = new Mock<IHostEnvironment>();
            env.Setup(e => e.EnvironmentName).Returns(Environments.Production);

            var configured = DataProtectionConfiguration.Configure(services, config, env.Object);
            Assert.True(configured);

            using var sp = services.BuildServiceProvider();
            var kmOptions = sp.GetRequiredService<IOptions<KeyManagementOptions>>().Value;
            Assert.IsType<AesGcmXmlEncryptor>(kmOptions.XmlEncryptor);

            var dpProvider = sp.GetRequiredService<IDataProtectionProvider>();
            var protector = dpProvider.CreateProtector("CheckBook.Test.Purpose");
            var cipher = protector.Protect("sensitive-byok-api-key");
            Assert.Equal("sensitive-byok-api-key", protector.Unprotect(cipher));
        }

        [Fact]
        public void DataProtectionConfiguration_WithoutKey_FallsBackGracefully()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<ApplicationDbContext>(opt => opt
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

            var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
            var env = new Mock<IHostEnvironment>();
            env.Setup(e => e.EnvironmentName).Returns(Environments.Development);

            var configured = DataProtectionConfiguration.Configure(services, config, env.Object);
            Assert.False(configured);
        }

        [Fact]
        public void DataProtectionConfiguration_SurvivesProcessRestart_ViaIServiceProviderXmlDecryptor()
        {
            var dbName = $"dp-restart-{Guid.NewGuid():N}";
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["DATA_PROTECTION_KEY"] = "restart-roundtrip-data-protection-key-2026"
                })
                .Build();

            var env = new Mock<IHostEnvironment>();
            env.Setup(e => e.EnvironmentName).Returns(Environments.Production);

            string protectedPayload;

            // Provider #1: generates and persists AES-256-GCM encrypted key ring to DB, then protects secret
            {
                var services1 = new ServiceCollection();
                services1.AddLogging();
                var execCtx1 = new Mock<IExecutionContext>();
                services1.AddSingleton(execCtx1.Object);
                services1.AddDbContext<ApplicationDbContext>(opt => opt
                    .UseInMemoryDatabase(dbName)
                    .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

                Assert.True(DataProtectionConfiguration.Configure(services1, config, env.Object));

                using var sp1 = services1.BuildServiceProvider();
                var protector1 = sp1.GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector("CheckBook.Restart.Purpose");
                protectedPayload = protector1.Protect("secret-api-key");

                using var scope1 = sp1.CreateScope();
                var db1 = scope1.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                Assert.NotEmpty(db1.DataProtectionKeys);
            }

            // Provider #2 (fresh DI container): loads encrypted key XML from DB via TypeForwardingActivator -> AesGcmXmlDecryptor(IServiceProvider)
            {
                var services2 = new ServiceCollection();
                services2.AddLogging();
                var execCtx2 = new Mock<IExecutionContext>();
                services2.AddSingleton(execCtx2.Object);
                services2.AddDbContext<ApplicationDbContext>(opt => opt
                    .UseInMemoryDatabase(dbName)
                    .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

                Assert.True(DataProtectionConfiguration.Configure(services2, config, env.Object));

                using var sp2 = services2.BuildServiceProvider();
                var keyManager = sp2.GetRequiredService<IKeyManager>();
                Assert.NotEmpty(keyManager.GetAllKeys());

                var protector2 = sp2.GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector("CheckBook.Restart.Purpose");
                Assert.Equal("secret-api-key", protector2.Unprotect(protectedPayload));
            }
        }
    }
}
