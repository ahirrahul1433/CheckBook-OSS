using CheckBook.Infrastructure.Administration.Services;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using Xunit;

namespace CheckBook.Tests.Unit.Services
{
    public class RollingBackupHostedServiceTests
    {
        [Fact]
        public void ComputeNextRunDelay_Before2345Ist_SchedulesSameDay()
        {
            // 18:00 UTC == 23:30 IST (15 minutes before 23:45 IST)
            var utcNow = new DateTime(2026, 12, 5, 18, 0, 0, DateTimeKind.Utc);
            var delay = RollingBackupHostedService.ComputeNextRunDelay(utcNow);

            Assert.Equal(TimeSpan.FromMinutes(15), delay);
        }

        [Fact]
        public void ComputeNextRunDelay_After2345Ist_SchedulesNextDay()
        {
            // 18:20 UTC == 23:50 IST (next run is tomorrow 23:45 IST = 23h 55m later)
            var utcNow = new DateTime(2026, 12, 5, 18, 20, 0, DateTimeKind.Utc);
            var delay = RollingBackupHostedService.ComputeNextRunDelay(utcNow);

            Assert.Equal(new TimeSpan(23, 55, 0), delay);
        }

        [Fact]
        public void ComputeNextRunDelay_Exactly2345Ist_SchedulesNextDay()
        {
            // 18:15 UTC == 23:45 IST
            var utcNow = new DateTime(2026, 12, 5, 18, 15, 0, DateTimeKind.Utc);
            var delay = RollingBackupHostedService.ComputeNextRunDelay(utcNow);

            Assert.Equal(TimeSpan.FromHours(24), delay);
        }

        [Theory]
        [InlineData("Development", null, null, true)]
        [InlineData("Production", null, null, true)]
        [InlineData("Testing", null, null, false)]
        [InlineData("Production", "true", null, false)]
        [InlineData("Production", "true", "true", true)]
        [InlineData("Development", null, "false", false)]
        [InlineData("Testing", null, "true", true)]
        public void IsScheduleEnabled_RespectsEnvironmentAndConfigOverrides(
            string environmentName,
            string? renderFlag,
            string? explicitFlag,
            bool expected)
        {
            var dict = new Dictionary<string, string?>();
            if (renderFlag != null) dict["RENDER"] = renderFlag;
            if (explicitFlag != null) dict["Backup:AutoScheduleEnabled"] = explicitFlag;

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(dict)
                .Build();

            Assert.Equal(expected, RollingBackupHostedService.IsScheduleEnabled(config, environmentName));
        }
    }
}
