using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CheckBook.Infrastructure.Sales.Services
{
    public class PartyPriceService(ApplicationDbContext context) : IPartyPriceService
    {
        private readonly ApplicationDbContext _context = context;

        public async Task<List<PartyPriceListDto>> GetByPartyAsync(int companyId, int? partyId = null)
        {
            var query = _context.PartyPriceLists
                .AsNoTracking()
                .Include(p => p.Party)
                .Include(p => p.Product)
                .Where(p => p.CompanyId == companyId && p.IsActive);

            if (partyId.HasValue)
            {
                query = query.Where(p => p.PartyId == partyId.Value);
            }

            return await query
                .OrderBy(p => p.Party!.PartyName)
                .ThenBy(p => p.Product!.ProductName)
                .Select(p => new PartyPriceListDto
                {
                    Id = p.Id,
                    CompanyId = p.CompanyId,
                    PartyId = p.PartyId,
                    PartyName = p.Party != null ? p.Party.PartyName : string.Empty,
                    ProductId = p.ProductId,
                    ProductName = p.Product != null ? p.Product.ProductName : string.Empty,
                    CustomRate = p.CustomRate,
                    SchemeBuyQty = p.SchemeBuyQty,
                    SchemeFreeQty = p.SchemeFreeQty,
                    IsActive = p.IsActive,
                    UpdatedAt = p.UpdatedAt
                })
                .ToListAsync();
        }

        public async Task<PartyPriceListDto> UpsertAsync(int companyId, PartyPriceUpsertDto dto)
        {
            if (dto.CustomRate < 0 || dto.SchemeBuyQty < 0 || dto.SchemeFreeQty < 0)
                throw new ArgumentException("Rate and scheme quantities cannot be negative.");

            if (dto.SchemeFreeQty > 0 && dto.SchemeBuyQty <= 0)
                throw new ArgumentException("SchemeBuyQty must be greater than zero when SchemeFreeQty is specified.");

            var party = await _context.Parties
                .FirstOrDefaultAsync(p => p.Id == dto.PartyId && p.CompanyId == companyId && p.IsActive)
                ?? throw new KeyNotFoundException("Party not found or inactive.");

            var product = await _context.Products
                .FirstOrDefaultAsync(p => p.Id == dto.ProductId && p.CompanyId == companyId && p.IsActive)
                ?? throw new KeyNotFoundException("Product not found or inactive.");

            var existing = await _context.PartyPriceLists
                .FirstOrDefaultAsync(p => p.CompanyId == companyId &&
                                          p.PartyId == dto.PartyId &&
                                          p.ProductId == dto.ProductId &&
                                          p.IsActive);

            if (existing != null)
            {
                existing.CustomRate = Math.Round(dto.CustomRate, 2, MidpointRounding.AwayFromZero);
                existing.SchemeBuyQty = Math.Round(dto.SchemeBuyQty, 2, MidpointRounding.AwayFromZero);
                existing.SchemeFreeQty = Math.Round(dto.SchemeFreeQty, 2, MidpointRounding.AwayFromZero);
                existing.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                existing = new PartyPriceList
                {
                    CompanyId = companyId,
                    PartyId = dto.PartyId,
                    ProductId = dto.ProductId,
                    CustomRate = Math.Round(dto.CustomRate, 2, MidpointRounding.AwayFromZero),
                    SchemeBuyQty = Math.Round(dto.SchemeBuyQty, 2, MidpointRounding.AwayFromZero),
                    SchemeFreeQty = Math.Round(dto.SchemeFreeQty, 2, MidpointRounding.AwayFromZero),
                    IsActive = true,
                    UpdatedAt = DateTime.UtcNow
                };
                _context.PartyPriceLists.Add(existing);
            }

            await _context.SaveChangesAsync();

            return new PartyPriceListDto
            {
                Id = existing.Id,
                CompanyId = existing.CompanyId,
                PartyId = existing.PartyId,
                PartyName = party.PartyName,
                ProductId = existing.ProductId,
                ProductName = product.ProductName,
                CustomRate = existing.CustomRate,
                SchemeBuyQty = existing.SchemeBuyQty,
                SchemeFreeQty = existing.SchemeFreeQty,
                IsActive = existing.IsActive,
                UpdatedAt = existing.UpdatedAt
            };
        }

        public async Task DeleteAsync(int companyId, int id)
        {
            var existing = await _context.PartyPriceLists
                .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId && p.IsActive);

            if (existing == null)
                throw new KeyNotFoundException("Party price list entry not found.");

            existing.IsActive = false;
            existing.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        public async Task<PartyPriceResolveDto> ResolveAsync(int companyId, int partyId, int productId)
        {
            var priceRule = await _context.PartyPriceLists
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.CompanyId == companyId &&
                                          p.PartyId == partyId &&
                                          p.ProductId == productId &&
                                          p.IsActive);

            var product = await _context.Products
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == productId && p.CompanyId == companyId);

            var lastSoldRate = await _context.InvoiceItems
                .AsNoTracking()
                .Where(ii => ii.Invoice != null &&
                             ii.Invoice.CompanyId == companyId &&
                             !ii.Invoice.IsCancelled &&
                             ii.Invoice.PartyId == partyId &&
                             ii.ProductId == productId &&
                             ii.Invoice.InvoiceType == "Sales")
                .OrderByDescending(ii => ii.Invoice!.InvoiceDate)
                .ThenByDescending(ii => ii.Invoice!.Id)
                .Select(ii => (decimal?)ii.Rate)
                .FirstOrDefaultAsync();

            return new PartyPriceResolveDto
            {
                CustomRate = priceRule != null && priceRule.CustomRate > 0m ? priceRule.CustomRate : null,
                LastSoldRate = lastSoldRate,
                PurchaseRate = product?.PurchasePrice ?? 0m,
                SchemeBuyQty = priceRule?.SchemeBuyQty ?? 0m,
                SchemeFreeQty = priceRule?.SchemeFreeQty ?? 0m
            };
        }
    }
}
