using CheckBook.Application.Common.DTOs;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.Application.Common.Interfaces
{
    public interface IApprovalService
    {
        Task<List<ApprovalRequestDto>> GetApprovalsAsync(int companyId, string? status = "Pending");
        Task<ApprovalRequestDto> CreateAsync(int companyId, string username, ApprovalCreateDto dto);
        Task<ApprovalRequestDto> ApproveAsync(int id, int companyId, string reviewerUsername, string? reviewNotes = null);
        Task<ApprovalRequestDto> RejectAsync(int id, int companyId, string reviewerUsername, string? reviewNotes = null);
    }
}
