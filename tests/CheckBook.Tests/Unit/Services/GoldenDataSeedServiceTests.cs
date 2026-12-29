using System;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Infrastructure.Common.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Domain.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Tests;

namespace CheckBook.Tests.Unit.Services
{
    public class GoldenDataSeedServiceTests
    {
        private ApplicationDbContext CreateInMemoryDbContext()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            return new ApplicationDbContext(options, new MockCurrentUserService());
        }

        private IConfiguration CreateConfiguration(string? adminPassword)
        {
            var dict = new System.Collections.Generic.Dictionary<string, string?>();
            if (adminPassword != null)
            {
                dict["SeedData:AdminPassword"] = adminPassword;
            }
            return new ConfigurationBuilder()
                .AddInMemoryCollection(dict)
                .Build();
        }

        [Fact]
        public async Task SeedGoldenDataAsync_ShouldCreateAdminUser_WhenPasswordIsConfigured_InDevelopment()
        {
            // Arrange
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");
            var dbContext = CreateInMemoryDbContext();
            
            var configuration = CreateConfiguration("dummy_dev_password");

            var service = new GoldenDataSeedService(dbContext, configuration);

            // Act
            await service.SeedGoldenDataAsync(1);

            // Assert
            var adminUser = await dbContext.Users.FirstOrDefaultAsync(u => u.UserName == "admin");
            Assert.NotNull(adminUser);
            Assert.Equal("System Administrator", adminUser.FullName);
            Assert.Equal("SuperAdmin", adminUser.Role);
            Assert.True(adminUser.IsActive);
            Assert.True(BCrypt.Net.BCrypt.Verify("dummy_dev_password", adminUser.PasswordHash));
        }

        [Fact]
        public async Task SeedGoldenDataAsync_ShouldNotCreateAdminUser_WhenPasswordIsNotConfigured()
        {
            // Arrange
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");
            var dbContext = CreateInMemoryDbContext();
            
            var configuration = CreateConfiguration(null);

            var service = new GoldenDataSeedService(dbContext, configuration);

            // Act
            await service.SeedGoldenDataAsync(1);

            // Assert
            var adminUser = await dbContext.Users.FirstOrDefaultAsync(u => u.UserName == "admin");
            Assert.Null(adminUser);
        }

        [Fact]
        public async Task SeedGoldenDataAsync_ShouldSyncPassword_WhenExistingAdminPasswordDiffers_InDevelopment()
        {
            // Arrange
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");
            var dbContext = CreateInMemoryDbContext();
            
            // Seed company and existing admin with old password
            var company = new CheckBook.Domain.Masters.Company { CompanyCode = Guid.NewGuid().ToString().Substring(0, 8),  Id = 1, CompanyName = "Test" };
            dbContext.Companies.Add(company);
            var oldHash = BCrypt.Net.BCrypt.HashPassword("old_password");
            var adminUser = new User
            {
                UserName = "admin",
                FullName = "System Administrator",
                Role = "SuperAdmin",
                PasswordHash = oldHash,
                CompanyId = 1,
                IsActive = true
            };
            dbContext.Users.Add(adminUser);
            await dbContext.SaveChangesAsync();

            var configuration = CreateConfiguration("new_dev_password");
            var service = new GoldenDataSeedService(dbContext, configuration);

            // Act
            await service.SeedGoldenDataAsync(1);

            // Assert
            var updatedUser = await dbContext.Users.FirstOrDefaultAsync(u => u.UserName == "admin");
            Assert.NotNull(updatedUser);
            Assert.True(BCrypt.Net.BCrypt.Verify("new_dev_password", updatedUser.PasswordHash));
            Assert.NotEqual(oldHash, updatedUser.PasswordHash);
        }
    }
}
