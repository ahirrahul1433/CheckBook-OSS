using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Common;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Common.Services
{
    public class ApprovalService(ApplicationDbContext context) : IApprovalService
    {
        private readonly ApplicationDbContext _context = context;

        public async Task<List<ApprovalRequestDto>> GetApprovalsAsync(int companyId, string? status = "Pending")
        {
            var query = _context.ApprovalRequests
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId);

            if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "All", StringComparison.OrdinalIgnoreCase))
            {
                var st = status.Trim();
                query = query.Where(a => a.Status == st);
            }

            var items = await query
                .OrderByDescending(a => a.RequestedAtUtc)
                .ThenByDescending(a => a.Id)
                .ToListAsync();

            return items.Select(MapToDto).ToList();
        }

        public async Task<ApprovalRequestDto> CreateAsync(int companyId, string username, ApprovalCreateDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Reason))
                throw new ArgumentException("Reason is required for an approval request.");

            var entityType = NormalizeEntityType(dto.EntityType);

            var entity = new ApprovalRequest
            {
                CompanyId = companyId,
                EntityType = entityType,
                EntityId = dto.EntityId,
                Reason = dto.Reason.Trim(),
                Amount = Math.Round(dto.Amount, 2, MidpointRounding.AwayFromZero),
                RequestedBy = string.IsNullOrWhiteSpace(username) ? "Operator" : username.Trim(),
                RequestedAtUtc = DateTime.UtcNow,
                Status = "Pending"
            };

            _context.ApprovalRequests.Add(entity);
            await _context.SaveChangesAsync();

            return MapToDto(entity);
        }

        public async Task<ApprovalRequestDto> ApproveAsync(int id, int companyId, string reviewerUsername, string? reviewNotes = null)
        {
            return await DecideAsync(id, companyId, reviewerUsername, "Approved", reviewNotes);
        }

        public async Task<ApprovalRequestDto> RejectAsync(int id, int companyId, string reviewerUsername, string? reviewNotes = null)
        {
            return await DecideAsync(id, companyId, reviewerUsername, "Rejected", reviewNotes);
        }

        private async Task<ApprovalRequestDto> DecideAsync(int id, int companyId, string reviewerUsername, string targetStatus, string? reviewNotes)
        {
            var entity = await _context.ApprovalRequests
                .FirstOrDefaultAsync(a => a.Id == id && a.CompanyId == companyId);

            if (entity == null)
                throw new KeyNotFoundException("Approval request not found.");

            if (!string.Equals(entity.Status, "Pending", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Approval request is already {entity.Status}.");

            entity.Status = targetStatus;
            entity.ReviewedBy = string.IsNullOrWhiteSpace(reviewerUsername) ? "Admin" : reviewerUsername.Trim();
            entity.ReviewedAtUtc = DateTime.UtcNow;
            entity.ReviewNotes = string.IsNullOrWhiteSpace(reviewNotes) ? null : reviewNotes.Trim();

            await _context.SaveChangesAsync();
            return MapToDto(entity);
        }

        private static string NormalizeEntityType(string? entityType)
        {
            if (string.Equals(entityType, "Voucher", StringComparison.OrdinalIgnoreCase))
                return "Voucher";
            if (string.Equals(entityType, "TradeOrder", StringComparison.OrdinalIgnoreCase))
                return "TradeOrder";
            return "Invoice";
        }

        private static ApprovalRequestDto MapToDto(ApprovalRequest a) => new()
        {
            Id = a.Id,
            CompanyId = a.CompanyId,
            EntityType = a.EntityType,
            EntityId = a.EntityId,
            Reason = a.Reason,
            Amount = a.Amount,
            RequestedBy = a.RequestedBy,
            RequestedAtUtc = a.RequestedAtUtc,
            Status = a.Status,
            ReviewedBy = a.ReviewedBy,
            ReviewedAtUtc = a.ReviewedAtUtc,
            ReviewNotes = a.ReviewNotes
        };
    }
}
