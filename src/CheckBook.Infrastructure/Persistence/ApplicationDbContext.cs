using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using CheckBook.Domain.AI;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Administration;
using CheckBook.Domain.Audit;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Security;
using CheckBook.Domain.Taxation;
using CheckBook.Application.Administration.Interfaces;
using CheckBook.Application.Common.Interfaces;

using System.Text.Json;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System;

namespace CheckBook.Infrastructure.Persistence
{
    public class ApplicationDbContext(
        DbContextOptions<ApplicationDbContext> options,
        IExecutionContext executionContext,
        IBackupChangeTracker? backupChangeTracker = null)
        : DbContext(options), IDataProtectionKeyContext
    {
        private readonly IExecutionContext _executionContext = executionContext;
        private readonly IBackupChangeTracker? _backupChangeTracker = backupChangeTracker;

        private bool HasTrackableBusinessChanges()
        {
            return ChangeTracker.Entries().Any(e =>
                (e.State == EntityState.Added || e.State == EntityState.Modified || e.State == EntityState.Deleted) &&
                e.Entity is not AuditLog &&
                e.Entity is not CloudBackupRecord &&
                e.Entity is not CloudBackupConfig &&
                e.Entity is not Microsoft.AspNetCore.DataProtection.EntityFrameworkCore.DataProtectionKey);
        }
        private int? _companyRestoreTargetId;

        internal IDisposable BeginCompanyRestoreScope(int targetCompanyId)
        {
            if (targetCompanyId <= 0)
                throw new ArgumentOutOfRangeException(nameof(targetCompanyId));
            if (_companyRestoreTargetId.HasValue)
                throw new InvalidOperationException("A company restore scope is already active.");
            _companyRestoreTargetId = targetCompanyId;
            return new CompanyRestoreScope(this);
        }

        private sealed class CompanyRestoreScope(ApplicationDbContext db) : IDisposable
        {
            private ApplicationDbContext? _db = db;
            public void Dispose()
            {
                if (_db != null)
                {
                    _db._companyRestoreTargetId = null;
                    _db = null;
                }
            }
        }

        public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;

        public DbSet<Company> Companies { get; set; }
        public DbSet<User> Users { get; set; }
        public DbSet<FinancialYear> FinancialYears { get; set; }
        public DbSet<Account> Accounts { get; set; }
        public DbSet<Product> Products { get; set; }
        public DbSet<Invoice> Invoices { get; set; }
        public DbSet<InvoiceItem> InvoiceItems { get; set; }
        public DbSet<Journal> Journals { get; set; }
        public DbSet<JournalLine> JournalLines { get; set; }
        public DbSet<InventoryLayer> InventoryLayers { get; set; }
        public DbSet<FIFOAllocation> FIFOAllocations { get; set; }
        public DbSet<DocumentSequence> DocumentSequences { get; set; }
        public DbSet<AuditLog> AuditLogs { get; set; }
        public DbSet<Party> Parties { get; set; }
        public DbSet<StockAdjustment> StockAdjustments { get; set; }
        public DbSet<StockAdjustmentLine> StockAdjustmentLines { get; set; }
        public DbSet<Warehouse> Warehouses { get; set; }
        public DbSet<StockTransfer> StockTransfers { get; set; }
        public DbSet<StockTransferLine> StockTransferLines { get; set; }
        public DbSet<GstPeriod> GstPeriods { get; set; }
        public DbSet<AiDraftSuggestion> AiDraftSuggestions { get; set; }
        public DbSet<CompanyAiSetting> CompanyAiSettings { get; set; }
        public DbSet<AccountGroup> AccountGroups { get; set; }
        public DbSet<ProductCategory> ProductCategories { get; set; }
        public DbSet<ProductGroup> ProductGroups { get; set; }
        public DbSet<TradeOrder> TradeOrders { get; set; }
        public DbSet<TradeOrderItem> TradeOrderItems { get; set; }
        public DbSet<InvoiceCharge> InvoiceCharges { get; set; }
        public DbSet<PartyPriceList> PartyPriceLists { get; set; }
        public DbSet<DocumentAttachment> DocumentAttachments { get; set; }
        public DbSet<FixedAsset> FixedAssets { get; set; }
        public DbSet<PosShift> PosShifts { get; set; }
        public DbSet<RecurringInvoice> RecurringInvoices { get; set; }
        public DbSet<ApprovalRequest> ApprovalRequests { get; set; }
        public DbSet<CloudBackupConfig> CloudBackupConfigs { get; set; }
        public DbSet<CloudBackupRecord> CloudBackupRecords { get; set; }
        public DbSet<PartyAlias> PartyAliases { get; set; }
        public DbSet<ImportBatch> ImportBatches { get; set; }


        public int? CurrentCompanyId => _executionContext.TenantId;
        public bool IsSuperAdmin => _executionContext.Role == Roles.SuperAdmin;

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            base.OnConfiguring(optionsBuilder);
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);

            // Global tenant & soft-delete query filters (depend on per-request ExecutionContext)
            modelBuilder.Entity<Company>().HasQueryFilter(c => c.IsActive && (IsSuperAdmin || (CurrentCompanyId != null && c.Id == CurrentCompanyId)));
            modelBuilder.Entity<User>().HasQueryFilter(u => u.IsActive && (IsSuperAdmin || (CurrentCompanyId != null && u.CompanyId == CurrentCompanyId)));
            modelBuilder.Entity<Account>().HasQueryFilter(a => a.IsActive && (IsSuperAdmin || (CurrentCompanyId != null && a.CompanyId == CurrentCompanyId)));
            modelBuilder.Entity<Product>().HasQueryFilter(p => p.IsActive && (IsSuperAdmin || (CurrentCompanyId != null && p.CompanyId == CurrentCompanyId)));
            modelBuilder.Entity<Party>().HasQueryFilter(p => p.IsActive && (IsSuperAdmin || (CurrentCompanyId != null && p.CompanyId == CurrentCompanyId)));
            modelBuilder.Entity<FinancialYear>().HasQueryFilter(fy => IsSuperAdmin || (CurrentCompanyId != null && fy.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<Invoice>().HasQueryFilter(i => IsSuperAdmin || (CurrentCompanyId != null && i.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<Journal>().HasQueryFilter(j => IsSuperAdmin || (CurrentCompanyId != null && j.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<DocumentSequence>().HasQueryFilter(d => IsSuperAdmin || (CurrentCompanyId != null && d.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<AuditLog>().HasQueryFilter(a => IsSuperAdmin || (CurrentCompanyId != null && a.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<InvoiceItem>().HasQueryFilter(i => IsSuperAdmin || (CurrentCompanyId != null && i.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<JournalLine>().HasQueryFilter(j => IsSuperAdmin || (CurrentCompanyId != null && j.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<InventoryLayer>().HasQueryFilter(i => IsSuperAdmin || (CurrentCompanyId != null && i.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<FIFOAllocation>().HasQueryFilter(f => IsSuperAdmin || (CurrentCompanyId != null && f.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<StockAdjustment>().HasQueryFilter(s => IsSuperAdmin || (CurrentCompanyId != null && s.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<StockAdjustmentLine>().HasQueryFilter(s => IsSuperAdmin || (CurrentCompanyId != null && s.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<Warehouse>().HasQueryFilter(w => w.IsActive && (IsSuperAdmin || (CurrentCompanyId != null && w.CompanyId == CurrentCompanyId)));
            modelBuilder.Entity<StockTransfer>().HasQueryFilter(t => IsSuperAdmin || (CurrentCompanyId != null && t.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<StockTransferLine>().HasQueryFilter(t => IsSuperAdmin || (CurrentCompanyId != null && t.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<GstPeriod>().HasQueryFilter(g => IsSuperAdmin || (CurrentCompanyId != null && g.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<AiDraftSuggestion>().HasQueryFilter(x => IsSuperAdmin || (CurrentCompanyId != null && x.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<CompanyAiSetting>().HasQueryFilter(x => IsSuperAdmin || (CurrentCompanyId != null && x.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<AccountGroup>().HasQueryFilter(x => x.IsActive && (IsSuperAdmin || (CurrentCompanyId != null && x.CompanyId == CurrentCompanyId)));
            modelBuilder.Entity<ProductCategory>().HasQueryFilter(x => x.IsActive && (IsSuperAdmin || (CurrentCompanyId != null && x.CompanyId == CurrentCompanyId)));
            modelBuilder.Entity<ProductGroup>().HasQueryFilter(x => x.IsActive && (IsSuperAdmin || (CurrentCompanyId != null && x.CompanyId == CurrentCompanyId)));
            modelBuilder.Entity<TradeOrder>().HasQueryFilter(o => IsSuperAdmin || (CurrentCompanyId != null && o.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<TradeOrderItem>().HasQueryFilter(i => IsSuperAdmin || (CurrentCompanyId != null && i.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<InvoiceCharge>().HasQueryFilter(c => IsSuperAdmin || (CurrentCompanyId != null && c.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<PartyPriceList>().HasQueryFilter(p => p.IsActive && (IsSuperAdmin || (CurrentCompanyId != null && p.CompanyId == CurrentCompanyId)));
            modelBuilder.Entity<DocumentAttachment>().HasQueryFilter(a => IsSuperAdmin || (CurrentCompanyId != null && a.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<FixedAsset>().HasQueryFilter(f => f.IsActive && (IsSuperAdmin || (CurrentCompanyId != null && f.CompanyId == CurrentCompanyId)));
            modelBuilder.Entity<PosShift>().HasQueryFilter(s => IsSuperAdmin || (CurrentCompanyId != null && s.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<RecurringInvoice>().HasQueryFilter(r => r.IsActive && (IsSuperAdmin || (CurrentCompanyId != null && r.CompanyId == CurrentCompanyId)));
            modelBuilder.Entity<ApprovalRequest>().HasQueryFilter(a => IsSuperAdmin || (CurrentCompanyId != null && a.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<PartyAlias>().HasQueryFilter(pa => IsSuperAdmin || (CurrentCompanyId != null && pa.CompanyId == CurrentCompanyId));
            modelBuilder.Entity<ImportBatch>().HasQueryFilter(b => IsSuperAdmin || (CurrentCompanyId != null && b.CompanyId == CurrentCompanyId));
        }

        
                    private void EnforceTenantInvariants()
                    {
                        var tenantId = _executionContext.TenantId;
                        var entries = ChangeTracker.Entries().Where(e =>
                            e.State == Microsoft.EntityFrameworkCore.EntityState.Added ||
                            e.State == Microsoft.EntityFrameworkCore.EntityState.Modified ||
                            e.State == Microsoft.EntityFrameworkCore.EntityState.Deleted);

                        foreach (var entry in entries)
                        {
                            if (entry.Entity is ITenantEntity tenantEntity)
                            {
                                if (_companyRestoreTargetId.HasValue)
                                {
                                    if (tenantEntity.CompanyId != _companyRestoreTargetId.Value)
                                    {
                                        throw new CheckBook.Domain.Common.Exceptions.TenantContextViolationException(
                                            "Cross-tenant operation detected during company backup restore.");
                                    }
                                    continue;
                                }

                                if (entry.State == Microsoft.EntityFrameworkCore.EntityState.Deleted)
                                {
                                    if (!IsSuperAdmin && (tenantId == null || tenantEntity.CompanyId != tenantId))
                                    {
                                        throw new CheckBook.Domain.Common.Exceptions.TenantContextViolationException("Cross-tenant delete attempt detected.");
                                    }
                                    continue;
                                }

                                // Platform-wide SuperAdmin users legitimately have CompanyId == null.
                                // Preserve null CompanyId instead of overwriting it with the currently selected TenantId.
                                if (tenantEntity is User userEntity &&
                                    string.Equals(userEntity.Role, Roles.SuperAdmin, StringComparison.Ordinal) &&
                                    userEntity.CompanyId == null)
                                {
                                    if (!IsSuperAdmin && _executionContext.Type != ActorType.System)
                                    {
                                        throw new CheckBook.Domain.Common.Exceptions.TenantContextViolationException("Cross-tenant save attempt detected.");
                                    }

                                    if (entry.State == Microsoft.EntityFrameworkCore.EntityState.Modified)
                                    {
                                        var origCompanyId = entry.Property("CompanyId").OriginalValue;
                                        if (origCompanyId != null)
                                        {
                                            throw new CheckBook.Domain.Common.Exceptions.TenantContextViolationException("Cannot modify CompanyId of an existing entity.");
                                        }
                                    }
                                    continue;
                                }

                                // Platform-wide/system audit logs (e.g. SuperAdmin global backup/restore) legitimately have CompanyId == null.
                                if (tenantEntity is AuditLog globalAuditLog && globalAuditLog.CompanyId == null)
                                {
                                    if (!IsSuperAdmin && _executionContext.Type != ActorType.System)
                                    {
                                        if (tenantId == null)
                                            throw new CheckBook.Domain.Common.Exceptions.TenantContextViolationException("Cannot save tenant-owned entity without an active execution context.");
                                        globalAuditLog.CompanyId = tenantId;
                                    }
                                    continue;
                                }

                                if (tenantEntity.CompanyId == null)
                                {
                                    if (tenantId == null)
                                        throw new CheckBook.Domain.Common.Exceptions.TenantContextViolationException("Cannot save tenant-owned entity without an active execution context.");
                                    tenantEntity.CompanyId = tenantId;
                                }
                                else if (tenantEntity.CompanyId == 0)
                                {
                                    throw new CheckBook.Domain.Common.Exceptions.TenantContextViolationException("CompanyId=0 is invalid.");
                                }
                                else if (!IsSuperAdmin && tenantEntity.CompanyId != tenantId)
                                {
                                    throw new CheckBook.Domain.Common.Exceptions.TenantContextViolationException("Cross-tenant save attempt detected.");
                                }

                                if (entry.State == Microsoft.EntityFrameworkCore.EntityState.Modified)
                                {
                                    var originalCompanyId = entry.Property("CompanyId").OriginalValue;
                                    if (originalCompanyId != null && (int)originalCompanyId != tenantEntity.CompanyId)
                                    {
                                        throw new CheckBook.Domain.Common.Exceptions.TenantContextViolationException("Cannot modify CompanyId of an existing entity.");
                                    }
                                }
                            }
                        }
                    }
            
        private List<AuditEntry> PrepareAuditEntries()
        {
            var auditEntries = new List<AuditEntry>();
            if (_companyRestoreTargetId.HasValue)
            {
                return auditEntries;
            }
            var companyId = _executionContext.TenantId;
            var username = _executionContext.Username;
            var actorId = _executionContext.ActorId?.ToString() ?? string.Empty;
            var actorType = _executionContext.Type;

            var entries = ChangeTracker.Entries().Where(e => e.State == EntityState.Added || e.State == EntityState.Modified || e.State == EntityState.Deleted).ToList();

            foreach (var entry in entries)
            {
                if (entry.Entity is AuditLog || entry.Entity is DataProtectionKey) continue;

                var entityType = entry.Entity.GetType().Name;
                var action = entry.State switch
                {
                    EntityState.Added => "Create",
                    EntityState.Modified => "Update",
                    EntityState.Deleted => "Delete",
                    _ => "Unknown"
                };

                object? oldValues = null;
                object? newValues = null;

                if (entry.State == EntityState.Modified)
                {
                    var changes = CheckBook.Infrastructure.Audit.ChangeTrackerHelper.GetChanges(entry);
                    if (((Dictionary<string, object?>)changes.OldValues).Count == 0)
                    {
                        continue;
                    }
                    oldValues = changes.OldValues;
                    newValues = changes.NewValues;
                }
                else if (entry.State == EntityState.Deleted)
                {
                    var dict = new Dictionary<string, object?>();
                    foreach (var property in entry.Properties)
                    {
                        if (string.Equals(property.Metadata.Name, "PasswordHash", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(property.Metadata.Name, "EncryptedApiKey", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(property.Metadata.Name, "EncryptedRefreshToken", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(property.Metadata.Name, "FileContent", StringComparison.OrdinalIgnoreCase))
                            continue;
                        dict[property.Metadata.Name] = property.OriginalValue;
                    }
                    oldValues = dict;
                }

                auditEntries.Add(new AuditEntry
                {
                    Entry = entry,
                    IsAdd = entry.State == EntityState.Added,
                    AuditLog = new AuditLog
                    {
                        CompanyId = companyId,
                        Username = username,
                        ActorId = actorId,
                        ActorType = actorType,
                        Action = $"{action} {entityType}",
                        EntityType = entityType,
                        OldValues = oldValues != null ? JsonSerializer.Serialize(oldValues) : null,
                        NewValues = newValues != null ? JsonSerializer.Serialize(newValues) : null,
                        Timestamp = DateTime.UtcNow
                    }
                });
            }

            return auditEntries;
        }

        private void FinalizeAuditEntries(List<AuditEntry> auditEntries)
        {
            foreach (var auditEntry in auditEntries)
            {
                int entityId = 0;
                var pk = auditEntry.Entry.Metadata.FindPrimaryKey();
                if (pk != null && pk.Properties.Count == 1)
                {
                    var pkName = pk.Properties[0].Name;
                    var pkValue = auditEntry.Entry.Property(pkName).CurrentValue;
                    if (pkValue is int i) entityId = i;
                }

                auditEntry.AuditLog.EntityId = entityId;

                int? resolvedCompanyId = null;
                if (auditEntry.Entry.Entity is Company)
                {
                    resolvedCompanyId = entityId;
                }
                else
                {
                    var companyIdProp = auditEntry.Entry.Metadata.FindProperty("CompanyId");
                    if (companyIdProp != null)
                    {
                        var val = auditEntry.Entry.Property("CompanyId").CurrentValue;
                        if (val is int cid) resolvedCompanyId = cid;
                    }
                }

                if (resolvedCompanyId != null)
                {
                    auditEntry.AuditLog.CompanyId = resolvedCompanyId;
                }

                if (auditEntry.IsAdd)
                {
                    var dict = new Dictionary<string, object?>();
                    foreach (var property in auditEntry.Entry.Properties)
                    {
                        if (string.Equals(property.Metadata.Name, "PasswordHash", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(property.Metadata.Name, "EncryptedApiKey", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(property.Metadata.Name, "EncryptedRefreshToken", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(property.Metadata.Name, "FileContent", StringComparison.OrdinalIgnoreCase))
                            continue;
                        dict[property.Metadata.Name] = property.CurrentValue;
                    }
                    auditEntry.AuditLog.NewValues = JsonSerializer.Serialize(dict);
                }

                this.Add(auditEntry.AuditLog);
            }
        }

        private void EnforceDoubleEntry()
        {
            var addedModifiedJournals = ChangeTracker.Entries<CheckBook.Domain.Accounting.Journal>()
                .Where(e => e.State == EntityState.Added || e.State == EntityState.Modified)
                .Select(e => e.Entity).ToList();

            foreach (var journal in addedModifiedJournals)
            {
                if (journal.Lines != null && journal.Lines.Any())
                {
                    decimal totalDebit = journal.Lines.Sum(l => l.Debit);
                    decimal totalCredit = journal.Lines.Sum(l => l.Credit);
                    if (totalDebit != totalCredit)
                    {
                        throw new InvalidOperationException("Double entry invariant violated: Total Debit must equal Total Credit.");
                    }
                }
            }

            var addedJournalIds = ChangeTracker.Entries<CheckBook.Domain.Accounting.Journal>()
                .Where(e => e.State == EntityState.Added && e.Entity.Id > 0)
                .Select(e => e.Entity.Id)
                .ToHashSet();

            var mutatedLines = ChangeTracker.Entries<CheckBook.Domain.Accounting.JournalLine>()
                .Where(e => e.State == EntityState.Added || e.State == EntityState.Modified || e.State == EntityState.Deleted)
                .ToList();

            var affectedExistingJournalIds = mutatedLines
                .SelectMany(e =>
                {
                    var currentId = e.Entity.JournalId;
                    if (e.State == EntityState.Modified)
                    {
                        var originalId = e.Property(x => x.JournalId).OriginalValue;
                        return new[] { originalId, currentId };
                    }
                    return new[] { currentId };
                })
                .Where(jid => jid > 0 && !addedJournalIds.Contains(jid))
                .Distinct()
                .ToList();

            if (affectedExistingJournalIds.Count == 0)
                return;

            var persistedLinesByJournal = JournalLines
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(l => affectedExistingJournalIds.Contains(l.JournalId))
                .Select(l => new { l.Id, l.JournalId, l.Debit, l.Credit })
                .ToList()
                .GroupBy(l => l.JournalId)
                .ToDictionary(
                    g => g.Key,
                    g => g.ToDictionary(x => x.Id, x => (x.Debit, x.Credit)));

            foreach (var jid in affectedExistingJournalIds)
            {
                if (!persistedLinesByJournal.TryGetValue(jid, out var balances))
                {
                    balances = new Dictionary<int, (decimal Debit, decimal Credit)>();
                }

                decimal addedDebit = 0m;
                decimal addedCredit = 0m;

                foreach (var entry in mutatedLines)
                {
                    var line = entry.Entity;
                    if (entry.State == EntityState.Modified)
                    {
                        var originalJid = entry.Property(x => x.JournalId).OriginalValue;
                        if (originalJid == jid && line.JournalId != jid)
                        {
                            balances.Remove(line.Id);
                            continue;
                        }
                        if (line.JournalId == jid && originalJid != jid)
                        {
                            addedDebit += line.Debit;
                            addedCredit += line.Credit;
                            continue;
                        }
                    }

                    if (line.JournalId != jid)
                        continue;

                    if (entry.State == EntityState.Added)
                    {
                        addedDebit += line.Debit;
                        addedCredit += line.Credit;
                    }
                    else if (entry.State == EntityState.Modified)
                    {
                        balances[line.Id] = (line.Debit, line.Credit);
                    }
                    else if (entry.State == EntityState.Deleted)
                    {
                        balances.Remove(line.Id);
                    }
                }

                decimal totalDebit = addedDebit + balances.Values.Sum(v => v.Debit);
                decimal totalCredit = addedCredit + balances.Values.Sum(v => v.Credit);
                if (totalDebit != totalCredit)
                {
                    throw new InvalidOperationException("Double entry invariant violated: Total Debit must equal Total Credit.");
                }
            }
        }

        private void EnforceAccountingInvariants()
        {
            if (_companyRestoreTargetId.HasValue)
            {
                return;
            }
            var deletedJournals = ChangeTracker.Entries<CheckBook.Domain.Accounting.Journal>().Where(e => e.State == EntityState.Deleted && (e.Entity.Status == CheckBook.Domain.Accounting.JournalStatus.Posted || e.Entity.Status == CheckBook.Domain.Accounting.JournalStatus.Reversed));
            if (deletedJournals.Any()) throw new InvalidOperationException("Posted journals cannot be deleted.");

            var modifiedJournals = ChangeTracker.Entries<CheckBook.Domain.Accounting.Journal>().Where(e => e.State == EntityState.Modified);
            foreach(var entry in modifiedJournals)
            {
                var originalStatus = (CheckBook.Domain.Accounting.JournalStatus)entry.Property(j => j.Status).OriginalValue;
                var currentStatus = (CheckBook.Domain.Accounting.JournalStatus)entry.Property(j => j.Status).CurrentValue;

                if (originalStatus == CheckBook.Domain.Accounting.JournalStatus.Posted || originalStatus == CheckBook.Domain.Accounting.JournalStatus.Reversed)
                {
                    if (entry.Property(j => j.VoucherDate).IsModified || 
                        entry.Property(j => j.FinancialYearId).IsModified || 
                        entry.Property(j => j.CompanyId).IsModified ||
                        entry.Property(j => j.VoucherType).IsModified ||
                        entry.Property(j => j.VoucherNo).IsModified)
                    {
                        throw new InvalidOperationException("Cannot modify critical accounting impact fields of a posted journal.");
                    }
                }

                if (entry.Property(j => j.Status).IsModified)
                {
                    if (originalStatus == CheckBook.Domain.Accounting.JournalStatus.Draft && currentStatus == CheckBook.Domain.Accounting.JournalStatus.Posted)
                    {
                        // Draft -> Posted is allowed.
                    }
                    else if (originalStatus == CheckBook.Domain.Accounting.JournalStatus.Posted && currentStatus == CheckBook.Domain.Accounting.JournalStatus.Reversed)
                    {
                        var originalJournal = entry.Entity;

                        var reversalJournals = ChangeTracker.Entries<CheckBook.Domain.Accounting.Journal>()
                            .Where(e => e.State == Microsoft.EntityFrameworkCore.EntityState.Added && 
                                        e.Entity.IsReversal == true && 
                                        e.Entity.ReversedJournalId == originalJournal.Id)
                            .ToList();

                        if (reversalJournals.Count == 0)
                        {
                            throw new InvalidOperationException("A posted journal can only be marked as reversed if an actual reversal journal is being created in the same transaction.");
                        }
                        if (reversalJournals.Count > 1)
                        {
                            throw new InvalidOperationException("Cannot create multiple reversal journals for the same original journal.");
                        }

                        var reversalJournal = reversalJournals[0].Entity;

                        if (reversalJournal.CompanyId != originalJournal.CompanyId)
                        {
                            throw new InvalidOperationException("Reversal journal must belong to the same Company.");
                        }
                        if (reversalJournal.Status != CheckBook.Domain.Accounting.JournalStatus.Posted)
                        {
                            throw new InvalidOperationException("Reversal journal must be created in Posted status.");
                        }
                    }
                    else
                    {
                        throw new InvalidOperationException("Invalid journal status transition. Only Posted -> Reversed is allowed.");
                    }
                }
            }

            var mutatedLineEntries = ChangeTracker.Entries<CheckBook.Domain.Accounting.JournalLine>()
                .Where(e => e.State == EntityState.Added || e.State == EntityState.Modified || e.State == EntityState.Deleted)
                .ToList();

            if (mutatedLineEntries.Count > 0)
            {
                var missingJournalIds = new HashSet<int>();
                foreach (var entry in mutatedLineEntries)
                {
                    var line = entry.Entity;
                    var localJournal = line.Journal ?? Journals.Local.FirstOrDefault(j => j.Id == line.JournalId);
                    if (localJournal == null && line.JournalId > 0)
                    {
                        missingJournalIds.Add(line.JournalId);
                    }

                    if (entry.State == EntityState.Modified)
                    {
                        var originalJournalId = entry.Property(x => x.JournalId).OriginalValue;
                        if (originalJournalId > 0 && originalJournalId != line.JournalId &&
                            Journals.Local.All(j => j.Id != originalJournalId))
                        {
                            missingJournalIds.Add(originalJournalId);
                        }
                    }
                }

                var persistedStatuses = missingJournalIds.Count == 0
                    ? new Dictionary<int, CheckBook.Domain.Accounting.JournalStatus>()
                    : Journals
                        .AsNoTracking()
                        .IgnoreQueryFilters()
                        .Where(j => missingJournalIds.Contains(j.Id))
                        .Select(j => new { j.Id, j.Status })
                        .ToDictionary(j => j.Id, j => j.Status);

                foreach (var entry in mutatedLineEntries)
                {
                    var line = entry.Entity;
                    if (entry.State == EntityState.Modified)
                    {
                        var originalJournalId = entry.Property(x => x.JournalId).OriginalValue;
                        if (originalJournalId > 0 && originalJournalId != line.JournalId)
                        {
                            var origLocal = Journals.Local.FirstOrDefault(j => j.Id == originalJournalId);
                            CheckBook.Domain.Accounting.JournalStatus? origStatus = origLocal != null
                                ? origLocal.Status
                                : (persistedStatuses.TryGetValue(originalJournalId, out var ost) ? ost : null);

                            if (origStatus == CheckBook.Domain.Accounting.JournalStatus.Posted ||
                                origStatus == CheckBook.Domain.Accounting.JournalStatus.Reversed)
                            {
                                throw new InvalidOperationException("Posted journal lines cannot be modified or moved to another journal.");
                            }
                        }
                    }

                    var localJournal = line.Journal ?? Journals.Local.FirstOrDefault(j => j.Id == line.JournalId);

                    if (localJournal != null && Entry(localJournal).State == EntityState.Added)
                    {
                        continue;
                    }

                    CheckBook.Domain.Accounting.JournalStatus? parentStatus = localJournal != null
                        ? localJournal.Status
                        : (line.JournalId > 0 && persistedStatuses.TryGetValue(line.JournalId, out var st) ? st : null);

                    if (parentStatus == CheckBook.Domain.Accounting.JournalStatus.Posted ||
                        parentStatus == CheckBook.Domain.Accounting.JournalStatus.Reversed)
                    {
                        var msg = entry.State switch
                        {
                            EntityState.Added => "Lines cannot be added to a posted or reversed journal.",
                            EntityState.Deleted => "Posted journal lines cannot be deleted.",
                            _ => "Posted journal lines cannot be modified."
                        };
                        throw new InvalidOperationException(msg);
                    }
                }
            }
        }

        private void EnforceAuditLogImmutability()
        {
            var mutatedLogs = ChangeTracker.Entries<AuditLog>()
                .Any(e => e.State == EntityState.Modified || e.State == EntityState.Deleted);
            if (mutatedLogs)
            {
                throw new InvalidOperationException("AuditLog records are immutable and cannot be modified or deleted.");
            }
        }

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            EnforceAuditLogImmutability();
            EnforceTenantInvariants();
            EnforceAccountingInvariants();
            EnforceDoubleEntry();
            bool hasBusinessChanges = _backupChangeTracker != null && HasTrackableBusinessChanges();
            var auditEntries = PrepareAuditEntries();

            Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? ownedTransaction = null;
            if (Database.CurrentTransaction == null)
            {
                ownedTransaction = Database.BeginTransaction();
            }

            using (ownedTransaction)
            {
                try
                {
                    var result = base.SaveChanges(acceptAllChangesOnSuccess);

                    if (auditEntries.Count > 0)
                    {
                        if (!acceptAllChangesOnSuccess)
                        {
                            ChangeTracker.AcceptAllChanges();
                        }
                        FinalizeAuditEntries(auditEntries);
                        base.SaveChanges(acceptAllChangesOnSuccess);
                    }

                    ownedTransaction?.Commit();

                    if (hasBusinessChanges && result > 0)
                    {
                        _backupChangeTracker?.MarkDirty();
                    }

                    return result;
                }
                catch
                {
                    ownedTransaction?.Rollback();
                    throw;
                }
            }
        }

        public override int SaveChanges()
        {
            return SaveChanges(acceptAllChangesOnSuccess: true);
        }

        public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            EnforceAuditLogImmutability();
            EnforceTenantInvariants();
            EnforceAccountingInvariants();
            EnforceDoubleEntry();
            bool hasBusinessChanges = _backupChangeTracker != null && HasTrackableBusinessChanges();
            var auditEntries = PrepareAuditEntries();

            Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? ownedTransaction = null;
            if (Database.CurrentTransaction == null)
            {
                ownedTransaction = await Database.BeginTransactionAsync(cancellationToken);
            }

            await using (ownedTransaction)
            {
                try
                {
                    var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);

                    if (auditEntries.Count > 0)
                    {
                        if (!acceptAllChangesOnSuccess)
                        {
                            ChangeTracker.AcceptAllChanges();
                        }
                        FinalizeAuditEntries(auditEntries);
                        await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
                    }

                    if (ownedTransaction != null)
                    {
                        await ownedTransaction.CommitAsync(cancellationToken);
                    }

                    if (hasBusinessChanges && result > 0)
                    {
                        _backupChangeTracker?.MarkDirty();
                    }

                    return result;
                }
                catch
                {
                    if (ownedTransaction != null)
                    {
                        await ownedTransaction.RollbackAsync(cancellationToken);
                    }
                    throw;
                }
            }
        }

        public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            return await SaveChangesAsync(acceptAllChangesOnSuccess: true, cancellationToken);
        }

        private class AuditEntry
        {
            public Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry Entry { get; set; } = null!;
            public bool IsAdd { get; set; }
            public AuditLog AuditLog { get; set; } = null!;
        }
    }
}

































