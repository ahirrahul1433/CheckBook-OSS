using System;
using CheckBook.Tests.Safety;
using Xunit;

namespace CheckBook.Tests.Unit.Infrastructure
{
    public class TestDatabaseGuardTests
    {
        [Fact]
        public void AssertIsolatedTestDatabase_AllowsCheckBookDbTest()
        {
            var result = TestDatabaseGuard.AssertIsolatedTestDatabase(
                "Host=127.0.0.1;Port=5432;Database=checkbook_db_test;Username=postgres;Password=secret");

            Assert.Contains("checkbook_db_test", result, StringComparison.OrdinalIgnoreCase);
        }

        [Theory]
        [InlineData("Host=127.0.0.1;Port=5432;Database=checkbook_db;Username=postgres;Password=supersecret")]
        [InlineData("Host=127.0.0.1;Port=5432;Database=checkbook_prod;Username=postgres;Password=supersecret")]
        [InlineData("Host=ep-demo.neon.tech;Database=neondb;Username=user;Password=supersecret")]
        [InlineData("")]
        [InlineData(null)]
        public void AssertIsolatedTestDatabase_BlocksNonTestDatabase_AndRedactsSecret(string? conn)
        {
            var ex = Assert.Throws<InvalidOperationException>(() =>
                TestDatabaseGuard.AssertIsolatedTestDatabase(conn));

            Assert.DoesNotContain("supersecret", ex.Message, StringComparison.Ordinal);
        }
    }
}
