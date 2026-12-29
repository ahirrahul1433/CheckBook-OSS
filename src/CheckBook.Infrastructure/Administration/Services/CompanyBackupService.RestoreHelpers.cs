using CheckBook.Application.Administration.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.AI;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Administration.Services
{
    public partial class CompanyBackupService
    {
        private async Task<CompanyRestoreResultDto> ExecuteRestoreAsNewAsync(
            CompanyBackupDataPayload payload,
            string? overrideCompanyName,
            CancellationToken ct)
        {
            var srcCompany = payload.Company!;
            string targetName = await ResolveUniqueCompanyNameForNewAsync(
                srcCompany.CompanyName,
                overrideCompanyName,
                ct);
            string targetCode = await ResolveUniqueCompanyCodeAsync(srcCompany.CompanyCode, excludeCompanyId: null, ct);

            var newCompany = new Company
            {
                CompanyName = targetName,
                CompanyCode = targetCode,
                BusinessType = CompanyBusinessTypes.TryNormalize(srcCompany.BusinessType) ?? CompanyBusinessTypes.Proprietorship,
                AccountGroupsSeeded = srcCompany.AccountGroupsSeeded,
                City = srcCompany.City,
                PinCode = srcCompany.PinCode,
                PAN = srcCompany.PAN,
                OwnerName = srcCompany.OwnerName,
                MobileNo = srcCompany.MobileNo,
                Email = srcCompany.Email,
                Address = srcCompany.Address,
                GSTNo = srcCompany.GSTNo,
                StateCode = srcCompany.StateCode,
                UpiId = srcCompany.UpiId,
                PrintTemplateJson = srcCompany.PrintTemplateJson,
                Timezone = string.IsNullOrWhiteSpace(srcCompany.Timezone) ? "Asia/Kolkata" : srcCompany.Timezone,
                RegistrationType = srcCompany.RegistrationType,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = _executionContext.Username
            };

            _context.Companies.Add(newCompany);
            await _context.SaveChangesAsync(ct);

            int targetCompanyId = newCompany.Id;
            using (_context.BeginCompanyRestoreScope(targetCompanyId))
            {
                await RestoreCompanyChildrenAsync(targetCompanyId, payload, ct);
            }
            _context.ChangeTracker.Clear();

            var counts = BuildTableCounts(payload);
            return new CompanyRestoreResultDto
            {
                CompanyId = targetCompanyId,
                CompanyName = targetName,
                Mode = CompanyRestoreMode.RestoreAsNew,
                TotalRecordsRestored = counts.Values.Sum(),
                TableCounts = counts,
                RestoredAtUtc = DateTime.UtcNow
            };
        }

        private async Task<CompanyRestoreResultDto> ExecuteOverwriteExistingAsync(
            int targetCompanyId,
            CompanyBackupDataPayload payload,
            string? overrideCompanyName,
            CancellationToken ct)
        {
            var targetCompany = await _context.Companies
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.Id == targetCompanyId && c.IsActive, ct)
                ?? throw new BusinessException($"Target company #{targetCompanyId} was not found.", "COMPANY_NOT_FOUND", 404);

            var srcCompany = payload.Company!;
            string resolvedName = !string.IsNullOrWhiteSpace(overrideCompanyName)
                ? overrideCompanyName.Trim()
                : srcCompany.CompanyName;

            using (_context.BeginCompanyRestoreScope(targetCompanyId))
            {
                await DeleteExistingCompanyChildrenAsync(targetCompanyId, ct);

                targetCompany.CompanyName = resolvedName;
                targetCompany.CompanyCode = await ResolveUniqueCompanyCodeAsync(
                    string.IsNullOrWhiteSpace(srcCompany.CompanyCode) ? targetCompany.CompanyCode : srcCompany.CompanyCode,
                    excludeCompanyId: targetCompanyId,
                    ct);
                targetCompany.BusinessType = CompanyBusinessTypes.TryNormalize(srcCompany.BusinessType) ?? targetCompany.BusinessType;
                targetCompany.AccountGroupsSeeded = srcCompany.AccountGroupsSeeded;
                targetCompany.City = srcCompany.City;
                targetCompany.PinCode = srcCompany.PinCode;
                targetCompany.PAN = srcCompany.PAN;
                targetCompany.OwnerName = srcCompany.OwnerName;
                targetCompany.MobileNo = srcCompany.MobileNo;
                targetCompany.Email = srcCompany.Email;
                targetCompany.Address = srcCompany.Address;
                targetCompany.GSTNo = srcCompany.GSTNo;
                targetCompany.StateCode = srcCompany.StateCode;
                targetCompany.UpiId = srcCompany.UpiId;
                targetCompany.PrintTemplateJson = srcCompany.PrintTemplateJson;
                targetCompany.Timezone = string.IsNullOrWhiteSpace(srcCompany.Timezone) ? targetCompany.Timezone : srcCompany.Timezone;
                targetCompany.RegistrationType = srcCompany.RegistrationType;
                targetCompany.UpdatedAt = DateTime.UtcNow;
                targetCompany.UpdatedBy = _executionContext.Username;

                await _context.SaveChangesAsync(ct);

                await RestoreCompanyChildrenAsync(targetCompanyId, payload, ct);
            }
            _context.ChangeTracker.Clear();

            var counts = BuildTableCounts(payload);
            return new CompanyRestoreResultDto
            {
                CompanyId = targetCompanyId,
                CompanyName = resolvedName,
                Mode = CompanyRestoreMode.OverwriteExisting,
                TotalRecordsRestored = counts.Values.Sum(),
                TableCounts = counts,
                RestoredAtUtc = DateTime.UtcNow
            };
        }

        private async Task RestoreCompanyChildrenAsync(
            int targetCompanyId,
            CompanyBackupDataPayload p,
            CancellationToken ct)
        {
            var fyMap = await InsertWithIdMapAsync(
                p.FinancialYears,
                x => x.Id,
                x => { x.Id = 0; x.CompanyId = targetCompanyId; },
                _context.FinancialYears,
                ct);

            await InsertSimpleAsync(
                p.AccountGroups,
                x => { x.Id = 0; x.CompanyId = targetCompanyId; },
                _context.AccountGroups,
                ct);

            var accountMap = await InsertSelfReferencingAsync(
                p.Accounts,
                x => x.Id,
                x => x.ParentAccountId,
                (x, parentId) => x.ParentAccountId = parentId,
                x => { x.Id = 0; x.CompanyId = targetCompanyId; x.ChildAccounts = new List<Account>(); },
                _context.Accounts,
                ct);

            var partyMap = await InsertWithIdMapAsync(
                p.Parties,
                x => x.Id,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.AccountId = MapRequired(x.AccountId, accountMap, nameof(Party), nameof(Party.AccountId));
                },
                _context.Parties,
                ct);

            var warehouseMap = await InsertWithIdMapAsync(
                p.Warehouses,
                x => x.Id,
                x => { x.Id = 0; x.CompanyId = targetCompanyId; },
                _context.Warehouses,
                ct);

            await InsertSimpleAsync(
                p.ProductCategories,
                x => { x.Id = 0; x.CompanyId = targetCompanyId; },
                _context.ProductCategories,
                ct);

            await InsertSimpleAsync(
                p.ProductGroups,
                x => { x.Id = 0; x.CompanyId = targetCompanyId; },
                _context.ProductGroups,
                ct);

            var productMap = await InsertWithIdMapAsync(
                p.Products,
                x => x.Id,
                x => { x.Id = 0; x.CompanyId = targetCompanyId; },
                _context.Products,
                ct);

            await InsertSimpleAsync(
                p.PartyPriceLists,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.PartyId = MapRequired(x.PartyId, partyMap, nameof(PartyPriceList), nameof(PartyPriceList.PartyId));
                    x.ProductId = MapRequired(x.ProductId, productMap, nameof(PartyPriceList), nameof(PartyPriceList.ProductId));
                },
                _context.PartyPriceLists,
                ct);

            await InsertSimpleAsync(
                p.DocumentSequences,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.FinancialYearId = MapRequired(x.FinancialYearId, fyMap, nameof(DocumentSequence), nameof(DocumentSequence.FinancialYearId));
                    x.RowVersion = null;
                },
                _context.DocumentSequences,
                ct);

            await InsertSimpleAsync(
                p.GstPeriods,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.FinancialYearId = MapRequired(x.FinancialYearId, fyMap, nameof(GstPeriod), nameof(GstPeriod.FinancialYearId));
                },
                _context.GstPeriods,
                ct);

            await InsertSimpleAsync(
                p.FixedAssets,
                x => { x.Id = 0; x.CompanyId = targetCompanyId; },
                _context.FixedAssets,
                ct);

            await InsertSimpleAsync(
                p.PosShifts,
                x => { x.Id = 0; x.CompanyId = targetCompanyId; },
                _context.PosShifts,
                ct);

            await InsertSimpleAsync(
                p.CompanyAiSettings,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.EncryptedApiKey = null;
                },
                _context.CompanyAiSettings,
                ct);

            await InsertSimpleAsync(
                p.RecurringInvoices,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.PartyId = MapRequired(x.PartyId, partyMap, nameof(RecurringInvoice), nameof(RecurringInvoice.PartyId));
                    x.WarehouseId = MapOptional(x.WarehouseId, warehouseMap);
                },
                _context.RecurringInvoices,
                ct);

            var journalMap = await InsertSelfReferencingAsync(
                p.Journals,
                x => x.Id,
                x => x.ReversedJournalId,
                (x, parentId) => x.ReversedJournalId = parentId,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.FinancialYearId = MapRequired(x.FinancialYearId, fyMap, nameof(Journal), nameof(Journal.FinancialYearId));
                    x.Lines = null;
                },
                _context.Journals,
                ct);

            var invoiceMap = await InsertSelfReferencingAsync(
                p.Invoices,
                x => x.Id,
                x => x.OriginalInvoiceId,
                (x, origId) => x.OriginalInvoiceId = origId,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.FinancialYearId = MapRequired(x.FinancialYearId, fyMap, nameof(Invoice), nameof(Invoice.FinancialYearId));
                    x.PartyId = MapRequired(x.PartyId, partyMap, nameof(Invoice), nameof(Invoice.PartyId));
                    x.WarehouseId = MapOptional(x.WarehouseId, warehouseMap);
                    x.JournalId = MapOptional(x.JournalId, journalMap);
                    x.Items = null;
                    x.AdditionalCharges = null;
                },
                _context.Invoices,
                ct);

            await InsertSimpleAsync(
                p.JournalLines,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.JournalId = MapRequired(x.JournalId, journalMap, nameof(JournalLine), nameof(JournalLine.JournalId));
                    x.AccountId = MapRequired(x.AccountId, accountMap, nameof(JournalLine), nameof(JournalLine.AccountId));
                    x.InvoiceId = MapOptional(x.InvoiceId, invoiceMap);
                },
                _context.JournalLines,
                ct);

            var invoiceItemMap = await InsertSelfReferencingAsync(
                p.InvoiceItems,
                x => x.Id,
                x => x.OriginalInvoiceItemId,
                (x, origItemId) => x.OriginalInvoiceItemId = origItemId,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.InvoiceId = MapRequired(x.InvoiceId, invoiceMap, nameof(InvoiceItem), nameof(InvoiceItem.InvoiceId));
                    x.ProductId = MapRequired(x.ProductId, productMap, nameof(InvoiceItem), nameof(InvoiceItem.ProductId));
                },
                _context.InvoiceItems,
                ct);

            await InsertSimpleAsync(
                p.InvoiceCharges,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.InvoiceId = MapRequired(x.InvoiceId, invoiceMap, nameof(InvoiceCharge), nameof(InvoiceCharge.InvoiceId));
                },
                _context.InvoiceCharges,
                ct);

            var stockAdjMap = await InsertWithIdMapAsync(
                p.StockAdjustments,
                x => x.Id,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.FinancialYearId = MapRequired(x.FinancialYearId, fyMap, nameof(StockAdjustment), nameof(StockAdjustment.FinancialYearId));
                    x.WarehouseId = MapRequired(x.WarehouseId, warehouseMap, nameof(StockAdjustment), nameof(StockAdjustment.WarehouseId));
                    x.JournalId = MapOptional(x.JournalId, journalMap);
                    x.Lines = null;
                },
                _context.StockAdjustments,
                ct);

            var stockAdjLineMap = await InsertWithIdMapAsync(
                p.StockAdjustmentLines,
                x => x.Id,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.StockAdjustmentId = MapRequired(x.StockAdjustmentId, stockAdjMap, nameof(StockAdjustmentLine), nameof(StockAdjustmentLine.StockAdjustmentId));
                    x.ProductId = MapRequired(x.ProductId, productMap, nameof(StockAdjustmentLine), nameof(StockAdjustmentLine.ProductId));
                },
                _context.StockAdjustmentLines,
                ct);

            var stockTransferMap = await InsertSelfReferencingAsync(
                p.StockTransfers,
                x => x.Id,
                x => x.ReversalOfTransferId,
                (x, revId) => x.ReversalOfTransferId = revId,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.FinancialYearId = MapRequired(x.FinancialYearId, fyMap, nameof(StockTransfer), nameof(StockTransfer.FinancialYearId));
                    x.Lines = null;
                },
                _context.StockTransfers,
                ct);

            var stockTransferLineMap = await InsertWithIdMapAsync(
                p.StockTransferLines,
                x => x.Id,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.StockTransferId = MapRequired(x.StockTransferId, stockTransferMap, nameof(StockTransferLine), nameof(StockTransferLine.StockTransferId));
                    x.ProductId = MapRequired(x.ProductId, productMap, nameof(StockTransferLine), nameof(StockTransferLine.ProductId));
                    x.FromWarehouseId = MapRequired(x.FromWarehouseId, warehouseMap, nameof(StockTransferLine), nameof(StockTransferLine.FromWarehouseId));
                    x.ToWarehouseId = MapRequired(x.ToWarehouseId, warehouseMap, nameof(StockTransferLine), nameof(StockTransferLine.ToWarehouseId));
                },
                _context.StockTransferLines,
                ct);

            var inventoryLayerMap = await InsertWithIdMapAsync(
                p.InventoryLayers,
                x => x.Id,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.ProductId = MapRequired(x.ProductId, productMap, nameof(InventoryLayer), nameof(InventoryLayer.ProductId));
                    x.FinancialYearId = MapRequired(x.FinancialYearId, fyMap, nameof(InventoryLayer), nameof(InventoryLayer.FinancialYearId));
                    x.WarehouseId = MapRequired(x.WarehouseId, warehouseMap, nameof(InventoryLayer), nameof(InventoryLayer.WarehouseId));
                    x.InvoiceItemId = MapOptional(x.InvoiceItemId, invoiceItemMap);
                    x.StockAdjustmentLineId = MapOptional(x.StockAdjustmentLineId, stockAdjLineMap);
                    x.StockTransferLineId = MapOptional(x.StockTransferLineId, stockTransferLineMap);
                },
                _context.InventoryLayers,
                ct);

            await InsertSimpleAsync(
                p.FIFOAllocations,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.InventoryLayerId = MapRequired(x.InventoryLayerId, inventoryLayerMap, nameof(FIFOAllocation), nameof(FIFOAllocation.InventoryLayerId));
                    x.SaleInvoiceItemId = MapOptional(x.SaleInvoiceItemId, invoiceItemMap);
                    x.StockAdjustmentLineId = MapOptional(x.StockAdjustmentLineId, stockAdjLineMap);
                    x.StockTransferLineId = MapOptional(x.StockTransferLineId, stockTransferLineMap);
                },
                _context.FIFOAllocations,
                ct);

            var tradeOrderMap = await InsertWithIdMapAsync(
                p.TradeOrders,
                x => x.Id,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.FinancialYearId = MapRequired(x.FinancialYearId, fyMap, nameof(TradeOrder), nameof(TradeOrder.FinancialYearId));
                    x.PartyId = MapRequired(x.PartyId, partyMap, nameof(TradeOrder), nameof(TradeOrder.PartyId));
                    x.WarehouseId = MapOptional(x.WarehouseId, warehouseMap);
                    x.ConvertedInvoiceId = MapOptional(x.ConvertedInvoiceId, invoiceMap);
                    x.Items = null;
                },
                _context.TradeOrders,
                ct);

            await InsertSimpleAsync(
                p.TradeOrderItems,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.TradeOrderId = MapRequired(x.TradeOrderId, tradeOrderMap, nameof(TradeOrderItem), nameof(TradeOrderItem.TradeOrderId));
                    x.ProductId = MapRequired(x.ProductId, productMap, nameof(TradeOrderItem), nameof(TradeOrderItem.ProductId));
                },
                _context.TradeOrderItems,
                ct);

            await InsertSimpleAsync(
                p.AiDraftSuggestions,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.MatchedPartyId = MapOptional(x.MatchedPartyId, partyMap);
                    if (x.CreatedEntityId.HasValue)
                    {
                        x.CreatedEntityId = RemapPolymorphicId(
                            x.CreatedEntityType,
                            x.CreatedEntityId.Value,
                            targetCompanyId,
                            invoiceMap,
                            journalMap,
                            tradeOrderMap,
                            stockAdjMap,
                            stockTransferMap,
                            partyMap,
                            productMap);
                    }
                },
                _context.AiDraftSuggestions,
                ct);

            await InsertSimpleAsync(
                p.ApprovalRequests,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.EntityId = RemapPolymorphicId(
                        x.EntityType,
                        x.EntityId,
                        targetCompanyId,
                        invoiceMap,
                        journalMap,
                        tradeOrderMap,
                        stockAdjMap,
                        stockTransferMap,
                        partyMap,
                        productMap);
                },
                _context.ApprovalRequests,
                ct);

            await InsertSimpleAsync(
                p.DocumentAttachments,
                x =>
                {
                    x.Id = 0;
                    x.CompanyId = targetCompanyId;
                    x.EntityId = RemapPolymorphicId(
                        x.EntityType,
                        x.EntityId,
                        targetCompanyId,
                        invoiceMap,
                        journalMap,
                        tradeOrderMap,
                        stockAdjMap,
                        stockTransferMap,
                        partyMap,
                        productMap);
                },
                _context.DocumentAttachments,
                ct);
        }

        private async Task DeleteExistingCompanyChildrenAsync(int companyId, CancellationToken ct)
        {
            await DeleteTenantRowsAsync(_context.DocumentAttachments, companyId, ct);
            await DeleteTenantRowsAsync(_context.ApprovalRequests, companyId, ct);
            await DeleteTenantRowsAsync(_context.AiDraftSuggestions, companyId, ct);
            await DeleteTenantRowsAsync(_context.TradeOrderItems, companyId, ct);
            await DeleteTenantRowsAsync(_context.TradeOrders, companyId, ct);
            await DeleteTenantRowsAsync(_context.FIFOAllocations, companyId, ct);
            await DeleteTenantRowsAsync(_context.InventoryLayers, companyId, ct);
            await DeleteTenantRowsAsync(_context.StockTransferLines, companyId, ct);

            await DeleteSelfReferencingTenantRowsAsync(
                _context.StockTransfers,
                companyId,
                x => x.Id,
                x => x.ReversalOfTransferId,
                () => _context.StockTransfers.IgnoreQueryFilters().Where(x => x.CompanyId == companyId)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReversalOfTransferId, (int?)null), ct),
                ct);

            await DeleteTenantRowsAsync(_context.StockAdjustmentLines, companyId, ct);
            await DeleteTenantRowsAsync(_context.StockAdjustments, companyId, ct);
            await DeleteTenantRowsAsync(_context.InvoiceCharges, companyId, ct);

            await DeleteSelfReferencingTenantRowsAsync(
                _context.InvoiceItems,
                companyId,
                x => x.Id,
                x => x.OriginalInvoiceItemId,
                () => _context.InvoiceItems.IgnoreQueryFilters().Where(x => x.CompanyId == companyId)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.OriginalInvoiceItemId, (int?)null), ct),
                ct);

            await DeleteTenantRowsAsync(_context.JournalLines, companyId, ct);

            await DeleteSelfReferencingTenantRowsAsync(
                _context.Invoices,
                companyId,
                x => x.Id,
                x => x.OriginalInvoiceId,
                () => _context.Invoices.IgnoreQueryFilters().Where(x => x.CompanyId == companyId)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.OriginalInvoiceId, (int?)null), ct),
                ct);

            await DeleteSelfReferencingTenantRowsAsync(
                _context.Journals,
                companyId,
                x => x.Id,
                x => x.ReversedJournalId,
                () => _context.Journals.IgnoreQueryFilters().Where(x => x.CompanyId == companyId)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReversedJournalId, (int?)null), ct),
                ct);

            await DeleteTenantRowsAsync(_context.RecurringInvoices, companyId, ct);
            await DeleteTenantRowsAsync(_context.PartyPriceLists, companyId, ct);
            await DeleteTenantRowsAsync(_context.CompanyAiSettings, companyId, ct);
            await DeleteTenantRowsAsync(_context.PosShifts, companyId, ct);
            await DeleteTenantRowsAsync(_context.FixedAssets, companyId, ct);
            await DeleteTenantRowsAsync(_context.GstPeriods, companyId, ct);
            await DeleteTenantRowsAsync(_context.DocumentSequences, companyId, ct);
            await DeleteTenantRowsAsync(_context.Products, companyId, ct);
            await DeleteTenantRowsAsync(_context.ProductGroups, companyId, ct);
            await DeleteTenantRowsAsync(_context.ProductCategories, companyId, ct);
            await DeleteTenantRowsAsync(_context.Warehouses, companyId, ct);
            await DeleteTenantRowsAsync(_context.Parties, companyId, ct);

            await DeleteSelfReferencingTenantRowsAsync(
                _context.Accounts,
                companyId,
                x => x.Id,
                x => x.ParentAccountId,
                () => _context.Accounts.IgnoreQueryFilters().Where(x => x.CompanyId == companyId)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.ParentAccountId, (int?)null), ct),
                ct);

            await DeleteTenantRowsAsync(_context.AccountGroups, companyId, ct);
            await DeleteTenantRowsAsync(_context.FinancialYears, companyId, ct);
        }

        private async Task DeleteTenantRowsAsync<T>(DbSet<T> dbSet, int companyId, CancellationToken ct)
            where T : class, ITenantEntity
        {
            if (_context.Database.IsRelational())
            {
                await dbSet.IgnoreQueryFilters().Where(e => e.CompanyId == companyId).ExecuteDeleteAsync(ct);
                return;
            }

            var rows = await dbSet.IgnoreQueryFilters().Where(e => e.CompanyId == companyId).ToListAsync(ct);
            if (rows.Count > 0)
            {
                dbSet.RemoveRange(rows);
                await _context.SaveChangesAsync(ct);
            }
        }

        private async Task DeleteSelfReferencingTenantRowsAsync<T>(
            DbSet<T> dbSet,
            int companyId,
            Func<T, int> getId,
            Func<T, int?> getParentId,
            Func<Task> clearRelationalSelfFkAsync,
            CancellationToken ct)
            where T : class, ITenantEntity
        {
            if (_context.Database.IsRelational())
            {
                await clearRelationalSelfFkAsync();
                await dbSet.IgnoreQueryFilters().Where(e => e.CompanyId == companyId).ExecuteDeleteAsync(ct);
                return;
            }

            var remaining = await dbSet.IgnoreQueryFilters().Where(e => e.CompanyId == companyId).ToListAsync(ct);
            while (remaining.Count > 0)
            {
                var referencedIds = remaining
                    .Select(getParentId)
                    .Where(id => id.HasValue)
                    .Select(id => id!.Value)
                    .ToHashSet();

                var leaves = remaining.Where(r => !referencedIds.Contains(getId(r))).ToList();
                if (leaves.Count == 0)
                {
                    leaves = remaining.ToList();
                }

                dbSet.RemoveRange(leaves);
                await _context.SaveChangesAsync(ct);

                var leafSet = leaves.ToHashSet();
                remaining.RemoveAll(leafSet.Contains);
            }
        }

        private async Task InsertSimpleAsync<T>(
            List<T> rows,
            Action<T> prepare,
            DbSet<T> dbSet,
            CancellationToken ct) where T : class
        {
            if (rows.Count == 0) return;
            foreach (var row in rows)
            {
                prepare(row);
            }
            dbSet.AddRange(rows);
            await _context.SaveChangesAsync(ct);
        }

        private async Task<Dictionary<int, int>> InsertWithIdMapAsync<T>(
            List<T> rows,
            Func<T, int> getId,
            Action<T> prepare,
            DbSet<T> dbSet,
            CancellationToken ct) where T : class
        {
            var idMap = new Dictionary<int, int>(rows.Count);
            if (rows.Count == 0) return idMap;

            var oldIds = new int[rows.Count];
            for (int i = 0; i < rows.Count; i++)
            {
                oldIds[i] = getId(rows[i]);
                prepare(rows[i]);
            }

            dbSet.AddRange(rows);
            await _context.SaveChangesAsync(ct);

            for (int i = 0; i < rows.Count; i++)
            {
                idMap[oldIds[i]] = getId(rows[i]);
            }
            return idMap;
        }

        private async Task<Dictionary<int, int>> InsertSelfReferencingAsync<T>(
            List<T> rows,
            Func<T, int> getId,
            Func<T, int?> getParentId,
            Action<T, int?> setParentId,
            Action<T> prepare,
            DbSet<T> dbSet,
            CancellationToken ct) where T : class
        {
            var idMap = new Dictionary<int, int>(rows.Count);
            if (rows.Count == 0) return idMap;

            var allOldIds = rows.Select(getId).ToHashSet();
            var remaining = new List<T>(rows);

            while (remaining.Count > 0)
            {
                var wave = remaining
                    .Where(r =>
                    {
                        var pid = getParentId(r);
                        return !pid.HasValue || idMap.ContainsKey(pid.Value) || !allOldIds.Contains(pid.Value);
                    })
                    .ToList();

                bool breakCycle = false;
                if (wave.Count == 0)
                {
                    wave = new List<T>(remaining);
                    breakCycle = true;
                }

                var waveOldIds = new int[wave.Count];
                for (int i = 0; i < wave.Count; i++)
                {
                    var item = wave[i];
                    waveOldIds[i] = getId(item);
                    int? oldParent = getParentId(item);
                    prepare(item);

                    if (breakCycle || !oldParent.HasValue || !idMap.TryGetValue(oldParent.Value, out int mappedParent))
                    {
                        setParentId(item, null);
                    }
                    else
                    {
                        setParentId(item, mappedParent);
                    }
                }

                dbSet.AddRange(wave);
                await _context.SaveChangesAsync(ct);

                for (int i = 0; i < wave.Count; i++)
                {
                    idMap[waveOldIds[i]] = getId(wave[i]);
                }

                var waveSet = wave.ToHashSet();
                remaining.RemoveAll(waveSet.Contains);
            }

            return idMap;
        }

        private static int MapRequired(
            int oldId,
            IReadOnlyDictionary<int, int> map,
            string entityName,
            string fkName)
        {
            if (map.TryGetValue(oldId, out int mapped))
            {
                return mapped;
            }
            throw new BusinessException(
                $"Corrupted backup data: missing referenced {fkName} ({oldId}) for {entityName}.",
                "INVALID_BACKUP_DATA",
                400);
        }

        private static int? MapOptional(int? oldId, IReadOnlyDictionary<int, int> map)
        {
            if (!oldId.HasValue) return null;
            return map.TryGetValue(oldId.Value, out int mapped) ? mapped : null;
        }

        private static int RemapPolymorphicId(
            string? entityType,
            int oldId,
            int targetCompanyId,
            IReadOnlyDictionary<int, int> invoiceMap,
            IReadOnlyDictionary<int, int> journalMap,
            IReadOnlyDictionary<int, int> tradeOrderMap,
            IReadOnlyDictionary<int, int> stockAdjMap,
            IReadOnlyDictionary<int, int> stockTransferMap,
            IReadOnlyDictionary<int, int> partyMap,
            IReadOnlyDictionary<int, int> productMap)
        {
            if (string.IsNullOrWhiteSpace(entityType)) return oldId;

            if (entityType.Equals("Invoice", StringComparison.OrdinalIgnoreCase) && invoiceMap.TryGetValue(oldId, out int invId))
                return invId;
            if ((entityType.Equals("Voucher", StringComparison.OrdinalIgnoreCase) ||
                 entityType.Equals("Journal", StringComparison.OrdinalIgnoreCase)) &&
                journalMap.TryGetValue(oldId, out int jId))
                return jId;
            if (entityType.Equals("TradeOrder", StringComparison.OrdinalIgnoreCase) && tradeOrderMap.TryGetValue(oldId, out int toId))
                return toId;
            if (entityType.Equals("StockAdjustment", StringComparison.OrdinalIgnoreCase) && stockAdjMap.TryGetValue(oldId, out int saId))
                return saId;
            if (entityType.Equals("StockTransfer", StringComparison.OrdinalIgnoreCase) && stockTransferMap.TryGetValue(oldId, out int stId))
                return stId;
            if (entityType.Equals("Party", StringComparison.OrdinalIgnoreCase) && partyMap.TryGetValue(oldId, out int pId))
                return pId;
            if (entityType.Equals("Product", StringComparison.OrdinalIgnoreCase) && productMap.TryGetValue(oldId, out int prId))
                return prId;
            if (entityType.Equals("Company", StringComparison.OrdinalIgnoreCase))
                return targetCompanyId;

            return oldId;
        }

        private async Task<string> ResolveUniqueCompanyNameForNewAsync(
            string sourceName,
            string? overrideCompanyName,
            CancellationToken ct)
        {
            if (!string.IsNullOrWhiteSpace(overrideCompanyName))
            {
                return overrideCompanyName.Trim();
            }

            string baseName = string.IsNullOrWhiteSpace(sourceName) ? "Restored Company" : sourceName.Trim();
            var existingNames = await _context.Companies
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(c => c.IsActive)
                .Select(c => c.CompanyName)
                .ToListAsync(ct);

            var nameSet = existingNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!nameSet.Contains(baseName))
            {
                return baseName;
            }

            string candidate = $"{baseName} (Restored)";
            if (!nameSet.Contains(candidate))
            {
                return candidate;
            }

            for (int i = 2; i < 1000; i++)
            {
                string numbered = $"{baseName} (Restored {i})";
                if (!nameSet.Contains(numbered))
                {
                    return numbered;
                }
            }

            return $"{baseName} ({Guid.NewGuid().ToString("N")[..6]})";
        }

        private async Task<string> ResolveUniqueCompanyCodeAsync(
            string sourceCode,
            int? excludeCompanyId,
            CancellationToken ct)
        {
            string normalized = SanitizeCodePrefix(sourceCode, "COMP");
            if (normalized.Length > 20)
            {
                normalized = normalized[..20];
            }

            var query = _context.Companies.IgnoreQueryFilters().AsNoTracking();
            if (excludeCompanyId.HasValue)
            {
                query = query.Where(c => c.Id != excludeCompanyId.Value);
            }

            var existingCodes = (await query.Select(c => c.CompanyCode).ToListAsync(ct))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (!existingCodes.Contains(normalized))
            {
                return normalized;
            }

            for (int i = 1; i <= 999; i++)
            {
                string suffix = $"_R{i}";
                int maxPrefix = Math.Max(1, 20 - suffix.Length);
                string prefix = normalized.Length > maxPrefix ? normalized[..maxPrefix] : normalized;
                string candidate = $"{prefix}{suffix}";
                if (!existingCodes.Contains(candidate))
                {
                    return candidate;
                }
            }

            string randSuffix = $"_{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
            int maxP = Math.Max(1, 20 - randSuffix.Length);
            string pfx = normalized.Length > maxP ? normalized[..maxP] : normalized;
            return $"{pfx}{randSuffix}";
        }

        private static async Task<byte[]> ReadArchiveBytesBoundedAsync(Stream stream, CancellationToken ct)
        {
            using var ms = new MemoryStream();
            byte[] buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0)
            {
                total += read;
                if (total > MaxArchiveBytes)
                {
                    throw new BusinessException(
                        "Backup archive exceeds maximum allowed size of 50 MB.",
                        "BACKUP_TOO_LARGE",
                        400);
                }
                ms.Write(buffer, 0, read);
            }

            if (total == 0)
            {
                throw new BusinessException("Backup archive is empty.", "INVALID_BACKUP_ARCHIVE", 400);
            }

            return ms.ToArray();
        }

        private async Task<(CompanyBackupManifestDto Manifest, CompanyBackupDataPayload Payload)> ParseAndVerifyArchiveAsync(
            byte[] archiveBytes,
            CancellationToken ct)
        {
            using var ms = new MemoryStream(archiveBytes, writable: false);
            ZipArchive archive;
            try
            {
                archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
            }
            catch (InvalidDataException)
            {
                throw new BusinessException("Invalid or corrupted ZIP backup archive.", "INVALID_BACKUP_ARCHIVE", 400);
            }

            using (archive)
            {
                var entriesByName = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
                foreach (var entry in archive.Entries)
                {
                    if (entry.FullName.EndsWith('/') && entry.Length == 0)
                    {
                        if (IsUnsafeEntryName(entry.FullName.TrimEnd('/')))
                        {
                            throw new BusinessException($"Unsafe ZIP entry path '{entry.FullName}'.", "INVALID_BACKUP_ARCHIVE", 400);
                        }
                        continue;
                    }

                    if (IsUnsafeEntryName(entry.FullName))
                    {
                        throw new BusinessException($"Unsafe ZIP entry path '{entry.FullName}'.", "INVALID_BACKUP_ARCHIVE", 400);
                    }

                    if (!entriesByName.TryAdd(entry.FullName, entry))
                    {
                        throw new BusinessException($"Duplicate ZIP entry '{entry.FullName}'.", "INVALID_BACKUP_ARCHIVE", 400);
                    }
                }

                if (!entriesByName.TryGetValue("manifest.json", out var manifestEntry))
                {
                    throw new BusinessException("Backup archive is missing required 'manifest.json'.", "INVALID_BACKUP_ARCHIVE", 400);
                }

                if (!entriesByName.TryGetValue("data.json", out var dataEntry))
                {
                    throw new BusinessException("Backup archive is missing required 'data.json'.", "INVALID_BACKUP_ARCHIVE", 400);
                }

                byte[] manifestBytes = await ReadEntryBoundedAsync(manifestEntry, MaxManifestEntryBytes, "manifest.json", ct);
                byte[] dataBytes = await ReadEntryBoundedAsync(dataEntry, MaxDataEntryBytes, "data.json", ct);

                CompanyBackupManifestDto? manifest;
                try
                {
                    manifest = JsonSerializer.Deserialize<CompanyBackupManifestDto>(manifestBytes, _portableJsonOptions);
                }
                catch (JsonException)
                {
                    throw new BusinessException("Backup 'manifest.json' is malformed.", "INVALID_BACKUP_MANIFEST", 400);
                }

                if (manifest == null)
                {
                    throw new BusinessException("Backup 'manifest.json' is empty.", "INVALID_BACKUP_MANIFEST", 400);
                }

                if (!string.Equals(manifest.FormatVersion, FormatVersion, StringComparison.Ordinal))
                {
                    throw new BusinessException(
                        $"Unsupported backup format version '{manifest.FormatVersion}'. Expected '{FormatVersion}'.",
                        "UNSUPPORTED_BACKUP_FORMAT",
                        400);
                }

                string expectedSha = manifest.DataSha256?.Trim().ToLowerInvariant() ?? string.Empty;
                string actualSha = Convert.ToHexStringLower(SHA256.HashData(dataBytes));

                if (expectedSha.Length != 64 ||
                    !CryptographicOperations.FixedTimeEquals(
                        Encoding.ASCII.GetBytes(actualSha),
                        Encoding.ASCII.GetBytes(expectedSha)))
                {
                    throw new BusinessException(
                        "Backup integrity verification failed: data.json SHA-256 mismatch.",
                        "BACKUP_CHECKSUM_MISMATCH",
                        400);
                }

                CompanyBackupDataPayload? payload;
                try
                {
                    payload = JsonSerializer.Deserialize<CompanyBackupDataPayload>(dataBytes, _portableJsonOptions);
                }
                catch (JsonException)
                {
                    throw new BusinessException("Backup 'data.json' is malformed.", "INVALID_BACKUP_DATA", 400);
                }

                if (payload?.Company == null)
                {
                    throw new BusinessException("Backup 'data.json' is missing company metadata.", "INVALID_BACKUP_DATA", 400);
                }

                return (manifest, payload);
            }
        }

        private static bool IsUnsafeEntryName(string? entryName)
        {
            if (string.IsNullOrWhiteSpace(entryName)) return true;
            if (entryName.StartsWith('/') || entryName.StartsWith('\\')) return true;
            if (entryName.Contains('\\')) return true;
            if (Path.IsPathRooted(entryName)) return true;
            return entryName.Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Any(seg => seg == "." || seg == "..");
        }

        private static async Task<byte[]> ReadEntryBoundedAsync(
            ZipArchiveEntry entry,
            long maxBytes,
            string entryName,
            CancellationToken ct)
        {
            await using var src = entry.Open();
            using var ms = new MemoryStream();
            byte[] buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await src.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0)
            {
                total += read;
                if (total > maxBytes)
                {
                    throw new BusinessException(
                        $"Archive entry '{entryName}' exceeds maximum allowed uncompressed size.",
                        "BACKUP_ENTRY_TOO_LARGE",
                        400);
                }
                ms.Write(buffer, 0, read);
            }
            return ms.ToArray();
        }

        private static async Task WriteEntryAsync(ZipArchive archive, string entryName, byte[] data, CancellationToken ct)
        {
            var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
            await using var dst = entry.Open();
            await dst.WriteAsync(data, ct);
        }

        private static string SanitizeArchiveFileNameSegment(string? value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            var sb = new StringBuilder(value.Length);
            foreach (char ch in value.Trim())
            {
                sb.Append(char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : '_');
            }
            string cleaned = sb.ToString().Trim('_');
            while (cleaned.Contains("__", StringComparison.Ordinal))
            {
                cleaned = cleaned.Replace("__", "_", StringComparison.Ordinal);
            }
            if (string.IsNullOrWhiteSpace(cleaned) || cleaned == "." || cleaned == "..") return fallback;
            return cleaned.Length > 40 ? cleaned[..40] : cleaned;
        }

        private static string SanitizeCodePrefix(string? value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            var sb = new StringBuilder(value.Length);
            foreach (char ch in value.Trim())
            {
                if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '-')
                {
                    sb.Append(char.ToUpperInvariant(ch));
                }
            }
            string cleaned = sb.ToString();
            return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
        }
    }
}
