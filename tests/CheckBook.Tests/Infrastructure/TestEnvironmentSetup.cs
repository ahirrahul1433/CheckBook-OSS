using System;
using System.Runtime.CompilerServices;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace CheckBook.Tests
{
    public static class TestEnvironmentSetup
    {
        [System.Runtime.CompilerServices.ModuleInitializer]
        public static void Init()
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");
        }
    }
}
