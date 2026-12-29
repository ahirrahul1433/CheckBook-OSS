using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Administration.Interfaces;
using CheckBook.Application.AI;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Dashboard.Interfaces;
using CheckBook.Application.GST.Interfaces;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Application.Reports.Analytics.Interfaces;
using CheckBook.Application.Reports.Inventory.Interfaces;
using CheckBook.Application.Reports.Purchase.Interfaces;
using CheckBook.Application.Reports.Sales.Interfaces;
using CheckBook.Application.Reports.Taxation.Interfaces;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Application.Security.Interfaces;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Administration.Services;
using CheckBook.Infrastructure.AI;
using CheckBook.Infrastructure.Audit;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Infrastructure.Common.Services;
using CheckBook.Infrastructure.Dashboard.Services;
using CheckBook.Infrastructure.GST;
using CheckBook.Infrastructure.Inventory.Reports.Services;
using CheckBook.Infrastructure.Inventory.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Purchase.Reports.Services;
using CheckBook.Infrastructure.Reports.Analytics;
using CheckBook.Infrastructure.Reports.Taxation;
using CheckBook.Infrastructure.Sales.Reports.Services;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Infrastructure.Security.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CheckBook.Infrastructure
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddInfrastructure(
            this IServiceCollection services,
            IConfiguration configuration,
            IHostEnvironment environment)
        {
            services.AddMemoryCache();
            services.AddSingleton<IAuthValidationCache, AuthValidationCache>();

            services.AddScoped<IExecutionContext, ExecutionContextImpl>();
            services.AddDbContext<ApplicationDbContext>(options =>
            {
                var resolvedConnection = DatabaseConnectionResolver.ApplyResilienceDefaults(
                    DatabaseConnectionResolver.ResolveConnectionString(configuration));
                options.UseNpgsql(resolvedConnection, npgsql =>
                {
                    npgsql.CommandTimeout(30);
                });
            });

            // Accounting & Core Ledger
            services.AddScoped<IAccountSeedService, AccountSeedService>();
            services.AddScoped<IOpeningBalancePostingService, OpeningBalancePostingService>();
            services.AddScoped<IFinancialYearSeedService, FinancialYearSeedService>();
            services.AddScoped<ISequenceService, SequenceService>();
            services.AddScoped<INumberingSettingsService>(sp => (SequenceService)sp.GetRequiredService<ISequenceService>());
            services.AddScoped<IPeriodLockService, PeriodLockService>();
            services.AddScoped<IVoucherService, VoucherService>();
            services.AddScoped<IBankReconciliationService, BankReconciliationService>();
            services.AddScoped<IBankStatementReconService, BankStatementReconService>();
            services.AddScoped<IAccountingHealthService, AccountingHealthService>();
            services.AddScoped<IZeroCaComplianceService, ZeroCaComplianceService>();
            services.AddScoped<IOutstandingService, OutstandingService>();
            services.AddScoped<ILedgerService, LedgerService>();
            services.AddScoped<IBalanceSheetService, BalanceSheetService>();
            services.AddScoped<IProfitAndLossService, ProfitAndLossService>();
            services.AddScoped<ITrialBalanceService, TrialBalanceService>();
            services.AddScoped<IBooksService, BooksService>();
            services.AddScoped<IPhaseBAccountingReportService, PhaseBAccountingReportService>();

            // Masters, Inventory & Sales
            services.AddScoped<IWarehouseService, WarehouseService>();
            services.AddScoped<IStockTransferService, StockTransferService>();
            services.AddScoped<CheckBook.Application.Inventory.Interfaces.IProductLedgerService, ProductLedgerService>();
            services.AddScoped<IStockAdjustmentService, StockAdjustmentService>();
            services.AddScoped<IInvoiceService, InvoiceService>();
            services.AddScoped<IPosService, PosService>();
            services.AddScoped<IRecurringInvoiceService, RecurringInvoiceService>();
            services.AddScoped<IApprovalService, ApprovalService>();
            services.AddScoped<IPartyPriceService, PartyPriceService>();
            services.AddScoped<ITradeOrderService, TradeOrderService>();
            services.AddScoped<ICompanyService, CompanyService>();
            services.AddScoped<IPartyService, PartyService>();
            services.AddScoped<IFinancialYearAdminService, FinancialYearAdminService>();
            services.AddScoped<IAccountService, AccountService>();
            services.AddScoped<IProductService, ProductService>();
            services.AddScoped<IBulkImportService, BulkImportService>();
            services.AddScoped<IPurchaseBulkImportService, PurchaseBulkImportService>();
            services.AddScoped<IVoucherBulkImportService, VoucherBulkImportService>();
            services.AddScoped<IPrintTemplateService, PrintTemplateService>();
            services.AddScoped<IXmlMigrationService, XmlMigrationService>();
            services.AddScoped<IAttachmentService>(sp =>
                new AttachmentService(
                    sp.GetRequiredService<ApplicationDbContext>(),
                    environment.ContentRootPath,
                    AttachmentService.ShouldUseDatabaseStorage(configuration, environment.IsDevelopment())));

            // GST, Reports & Analytics
            services.AddScoped<IEInvoiceProvider, SandboxEInvoiceProvider>();
            services.AddScoped<IEInvoiceService, EInvoiceService>();
            services.AddScoped<IGstReportService, GstReportService>();
            services.AddScoped<ITdsTcsReportService, TdsTcsReportService>();
            services.AddScoped<IForecastAnalyticsService, ForecastAnalyticsService>();
            services.AddScoped<ISalesReportService, SalesReportService>();
            services.AddScoped<IPurchaseReportService, PurchaseReportService>();
            services.AddScoped<IExpiringStockService, ExpiringStockService>();
            services.AddScoped<IStockStatementService, StockStatementService>();
            services.AddScoped<IStockValuationService, StockValuationService>();
            services.AddScoped<INonMovingStockService, NonMovingStockService>();
            services.AddScoped<IReorderLevelReportService, ReorderLevelReportService>();
            services.AddScoped<IItemWiseGrossProfitService, ItemWiseGrossProfitService>();
            services.AddScoped<IDashboardService, DashboardService>();

            // Security, Audit, AI & Backup
            services.AddScoped<IAuthService, AuthService>();
            services.AddScoped<IUserService, UserService>();
            services.AddScoped<IAuditService, AuditService>();
            services.AddScoped<IMcaEditLogService, AuditService>();
            services.AddScoped<IGoldenDataSeedService, GoldenDataSeedService>();
            services.AddScoped<IDemoCompanySeedService, DemoCompanySeedService>();

            services.AddHttpClient("AiProvider")
                .ConfigurePrimaryHttpMessageHandler(() => AiEndpointValidator.CreateSafeSocketsHttpHandler());
            services.AddScoped<IAiModelProvider, HybridAiModelProvider>();
            services.AddScoped<IAiDraftService, AiDraftService>();
            services.AddScoped<IAiCopilotService, AiCopilotService>();
            services.AddScoped<ICompanyAiSettingsService, CompanyAiSettingsService>();

            services.AddScoped<IDatabaseBackupService>(sp =>
                new DatabaseBackupService(
                    sp.GetRequiredService<ApplicationDbContext>(),
                    sp.GetRequiredService<IConfiguration>(),
                    sp.GetRequiredService<ILogger<DatabaseBackupService>>(),
                    environment.ContentRootPath));
            services.AddScoped<ICompanyBackupService, CompanyBackupService>();
            services.AddSingleton<IBackupChangeTracker, LocalBackupSyncStateService>();
            services.AddSingleton<IBackupEncryptionService, BackupEncryptionService>();
            services.AddHttpClient<IGoogleDriveBackupClient, GoogleDriveBackupClient>(client =>
            {
                client.Timeout = TimeSpan.FromMinutes(3);
            });
            services.AddScoped<ICloudBackupService, CloudBackupService>();
            services.AddHostedService<RollingBackupHostedService>();

            return services;
        }
    }
}
