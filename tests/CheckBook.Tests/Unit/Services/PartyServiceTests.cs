using System;
using System.Threading.Tasks;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace CheckBook.Tests.Unit.Services
{
    public class PartyServiceTests
    {
        private static ApplicationDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            return new ApplicationDbContext(options, new MockCurrentUserService());
        }

        [Fact]
        public async Task CreateAndUpdateParty_PersistsStateCode()
        {
            using var dbContext = CreateDbContext();
            var service = new PartyService(dbContext);

            var created = await service.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "Gujarat Traders",
                PartyType = "Customer",
                MobileNo = "9999999999",
                RegistrationType = RegistrationType.Regular,
                State = "Gujarat",
                StateCode = "24",
                Pincode = "380001"
            }, "tester");

            var persisted = await dbContext.Parties.FindAsync(created.Id);
            Assert.NotNull(persisted);
            Assert.Equal("24", persisted!.StateCode);

            await service.UpdatePartyAsync(created.Id, new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "Maharashtra Traders",
                PartyType = "Customer",
                MobileNo = "9999999999",
                RegistrationType = RegistrationType.Regular,
                State = "Maharashtra",
                StateCode = "27",
                Pincode = "400001"
            }, "tester2");

            var updated = await dbContext.Parties.FindAsync(created.Id);
            Assert.NotNull(updated);
            Assert.Equal("27", updated!.StateCode);
        }
    }
}
