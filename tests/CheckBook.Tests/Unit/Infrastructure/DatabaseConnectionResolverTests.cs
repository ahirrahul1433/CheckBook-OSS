using System;
using System.Collections.Generic;
using CheckBook.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace CheckBook.Tests.Unit.Infrastructure
{
    public class DatabaseConnectionResolverTests
    {
        [Fact]
        public void NormalizeConnectionString_StandardPostgresUri_ParsesCorrectly()
        {
            var result = DatabaseConnectionResolver.NormalizeConnectionString(
                "postgres://erp_user:secret123@db.example.com:5433/checkbook_prod");

            var builder = new NpgsqlConnectionStringBuilder(result);
            Assert.Equal("db.example.com", builder.Host);
            Assert.Equal(5433, builder.Port);
            Assert.Equal("checkbook_prod", builder.Database);
            Assert.Equal("erp_user", builder.Username);
            Assert.Equal("secret123", builder.Password);
            Assert.DoesNotContain("Trust Server Certificate=true", result, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("TrustServerCertificate=true", result, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void NormalizeConnectionString_NeonPostgresqlUriWithSslAndChannelBinding_PreservesSslDefaults()
        {
            var result = DatabaseConnectionResolver.NormalizeConnectionString(
                "postgresql://neondb_owner:npg_Secret99@ep-demo-pooler.us-east-1.aws.neon.tech/neondb?sslmode=require&channel_binding=require");

            var builder = new NpgsqlConnectionStringBuilder(result);
            Assert.Equal("ep-demo-pooler.us-east-1.aws.neon.tech", builder.Host);
            Assert.Equal(5432, builder.Port);
            Assert.Equal("neondb", builder.Database);
            Assert.Equal("neondb_owner", builder.Username);
            Assert.Equal("npg_Secret99", builder.Password);
            Assert.Equal(SslMode.Require, builder.SslMode);
            Assert.Equal(ChannelBinding.Require, builder.ChannelBinding);
            Assert.DoesNotContain("Trust Server Certificate=true", result, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void NormalizeConnectionString_PercentEncodedCredentials_DecodesCorrectly()
        {
            var result = DatabaseConnectionResolver.NormalizeConnectionString(
                "postgresql://admin%40demo:p%40ss%3Aword%2F%2B123%3D@ep-demo.neon.tech/checkbook_erp?sslmode=verify-full");

            var builder = new NpgsqlConnectionStringBuilder(result);
            Assert.Equal("admin@demo", builder.Username);
            Assert.Equal("p@ss:word/+123=", builder.Password);
            Assert.Equal("checkbook_erp", builder.Database);
            Assert.Equal(SslMode.VerifyFull, builder.SslMode);
            Assert.DoesNotContain("Trust Server Certificate=true", result, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void NormalizeConnectionString_MissingPort_DefaultsTo5432()
        {
            var result = DatabaseConnectionResolver.NormalizeConnectionString(
                "postgresql://user:pass@ep-demo.neon.tech/neondb?sslmode=require");

            var builder = new NpgsqlConnectionStringBuilder(result);
            Assert.Equal(5432, builder.Port);
        }

        [Theory]
        [InlineData("not-a-uri")]
        [InlineData("postgresql://user:supersecret@ep-demo.neon.tech/")]
        [InlineData("postgresql://user:supersecret@ep-demo.neon.tech")]
        [InlineData("postgresql://user:supersecret@ep-demo.neon.tech/neondb?sslmode=bogus")]
        [InlineData("")]
        [InlineData("   ")]
        public void NormalizeConnectionString_MalformedUri_ThrowsWithoutLeakingCredentials(string input)
        {
            var ex = Assert.Throws<ArgumentException>(() =>
                DatabaseConnectionResolver.NormalizeConnectionString(input));

            Assert.DoesNotContain("supersecret", ex.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void NormalizeConnectionString_StandardNpgsqlConnectionString_PreservesSettings()
        {
            var result = DatabaseConnectionResolver.NormalizeConnectionString(
                "Host=127.0.0.1;Port=5432;Database=checkbook_db_test;Username=postgres;Password=localpass");

            var builder = new NpgsqlConnectionStringBuilder(result);
            Assert.Equal("127.0.0.1", builder.Host);
            Assert.Equal(5432, builder.Port);
            Assert.Equal("checkbook_db_test", builder.Database);
            Assert.Equal("postgres", builder.Username);
            Assert.DoesNotContain("Trust Server Certificate=true", result, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void ResolveConnectionString_PrefersDatabaseUrlOverDefaultConnection()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["DATABASE_URL"] = "postgresql://clouduser:cloudpass@ep-cloud.neon.tech/neondb?sslmode=require",
                    ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Port=5432;Database=LocalDB;Username=postgres;Password=localpass"
                })
                .Build();

            var resolved = DatabaseConnectionResolver.ResolveConnectionString(config);
            var builder = new NpgsqlConnectionStringBuilder(resolved);
            Assert.Equal("ep-cloud.neon.tech", builder.Host);
            Assert.Equal("neondb", builder.Database);
            Assert.Equal(SslMode.Require, builder.SslMode);
        }

        [Fact]
        public void ResolveConnectionString_FallsBackToDefaultConnectionWhenDatabaseUrlAbsent()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Port=5432;Database=LocalDB;Username=postgres;Password=localpass"
                })
                .Build();

            var resolved = DatabaseConnectionResolver.ResolveConnectionString(config);
            var builder = new NpgsqlConnectionStringBuilder(resolved);
            Assert.Equal("localhost", builder.Host);
            Assert.Equal("LocalDB", builder.Database);
        }

        [Theory]
        [InlineData(null, true, true)]
        [InlineData(null, false, false)]
        [InlineData("", false, false)]
        [InlineData("true", false, true)]
        [InlineData("false", true, false)]
        public void ShouldRunMigrationsOnStartup_RespectsEnvironmentDefaultsAndOverrides(
            string? envValue, bool isDevelopment, bool expected)
        {
            var data = new Dictionary<string, string?>();
            if (envValue != null)
            {
                data["RUN_MIGRATIONS_ON_STARTUP"] = envValue;
            }

            var config = new ConfigurationBuilder().AddInMemoryCollection(data).Build();
            Assert.Equal(expected, DatabaseConnectionResolver.ShouldRunMigrationsOnStartup(config, isDevelopment));
        }

        [Fact]
        public void ShouldRunMigrationsOnStartup_InvalidValue_Throws()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["RUN_MIGRATIONS_ON_STARTUP"] = "maybe"
                })
                .Build();

            Assert.Throws<InvalidOperationException>(() =>
                DatabaseConnectionResolver.ShouldRunMigrationsOnStartup(config, isDevelopment: false));
        }

        [Fact]
        public void ResolveDirectConnectionString_PrefersUnpooledOverDatabaseUrl_AndMapsVerifyFull()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["DATABASE_URL"] = "postgresql://user:pass@ep-demo-pooler.us-east-1.aws.neon.tech/neondb?sslmode=require",
                    ["DATABASE_URL_UNPOOLED"] = "postgresql://user:pass@ep-demo.us-east-1.aws.neon.tech/neondb?sslmode=verify-full"
                })
                .Build();

            var direct = DatabaseConnectionResolver.ResolveDirectConnectionString(config);
            var builder = new NpgsqlConnectionStringBuilder(direct);

            Assert.Equal("ep-demo.us-east-1.aws.neon.tech", builder.Host);
            Assert.Equal(SslMode.VerifyFull, builder.SslMode);
            Assert.False(DatabaseConnectionResolver.IsPoolerConnection(direct));
            Assert.True(DatabaseConnectionResolver.IsPoolerConnection(
                DatabaseConnectionResolver.ResolveConnectionString(config)));
        }
    }
}
