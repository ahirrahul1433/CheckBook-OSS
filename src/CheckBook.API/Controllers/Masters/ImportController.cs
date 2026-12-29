using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.API.Extensions;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Infrastructure.Masters.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CheckBook.API.Controllers.Masters
{
    [ApiController]
    [Route("api/import")]
    [Authorize(Policy = "RequireOperator")]
    public class ImportController : ControllerBase
    {
        private readonly IBulkImportService _bulkImportService;
        private readonly IPurchaseBulkImportService _purchaseBulkImportService;
        private readonly IVoucherBulkImportService? _voucherBulkImportService;
        private readonly IXmlMigrationService? _xmlMigrationService;

        [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
        public ImportController(
            IBulkImportService bulkImportService,
            IPurchaseBulkImportService purchaseBulkImportService,
            IVoucherBulkImportService voucherBulkImportService,
            IXmlMigrationService xmlMigrationService)
        {
            _bulkImportService = bulkImportService;
            _purchaseBulkImportService = purchaseBulkImportService;
            _voucherBulkImportService = voucherBulkImportService;
            _xmlMigrationService = xmlMigrationService;
        }

        public ImportController(
            IBulkImportService bulkImportService,
            IPurchaseBulkImportService purchaseBulkImportService,
            IXmlMigrationService xmlMigrationService)
        {
            _bulkImportService = bulkImportService;
            _purchaseBulkImportService = purchaseBulkImportService;
            _xmlMigrationService = xmlMigrationService;
        }

        public ImportController(
            IBulkImportService bulkImportService,
            IPurchaseBulkImportService purchaseBulkImportService)
        {
            _bulkImportService = bulkImportService;
            _purchaseBulkImportService = purchaseBulkImportService;
        }

        [HttpPost("parse")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(BulkImportService.MaxFileSizeBytes + 1024 * 1024)]
        public async Task<ActionResult<BulkImportParseResponseDto>> Parse(
            [FromQuery] string entityType,
            IFormFile? file,
            CancellationToken ct)
        {
            if (file == null || file.Length == 0)
                return BadRequest(new { message = "Import file is required." });

            byte[] bytes;
            using (var ms = new MemoryStream((int)file.Length))
            {
                await file.CopyToAsync(ms, ct);
                bytes = ms.ToArray();
            }

            var companyId = User.GetCompanyId();
            var result = await _bulkImportService.ParseAsync(
                companyId,
                entityType,
                bytes,
                file.FileName,
                file.ContentType ?? string.Empty,
                ct);
            return Ok(result);
        }

        [HttpPost("commit")]
        public async Task<ActionResult<BulkImportCommitResponseDto>> Commit(
            [FromBody] BulkImportCommitRequestDto request,
            CancellationToken ct)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            var result = await _bulkImportService.CommitAsync(companyId, username, request, ct);
            return Ok(result);
        }

        [HttpPost("purchase-bills/parse")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(BulkImportService.MaxFileSizeBytes + 1024 * 1024)]
        public async Task<ActionResult<PurchaseBillBulkParseResponseDto>> ParsePurchaseBills(
            IFormFile? file,
            CancellationToken ct)
        {
            if (file == null || file.Length == 0)
                return BadRequest(new { message = "Import file is required." });

            byte[] bytes;
            using (var ms = new MemoryStream((int)file.Length))
            {
                await file.CopyToAsync(ms, ct);
                bytes = ms.ToArray();
            }

            var companyId = User.GetCompanyId();
            var result = await _purchaseBulkImportService.ParseAsync(
                companyId,
                bytes,
                file.FileName,
                file.ContentType ?? string.Empty,
                ct);
            return Ok(result);
        }

        [HttpPost("purchase-bills/commit")]
        public async Task<ActionResult<PurchaseBillBulkCommitResponseDto>> CommitPurchaseBills(
            [FromBody] PurchaseBillBulkCommitRequestDto request,
            CancellationToken ct)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            var result = await _purchaseBulkImportService.CommitAsync(companyId, username, request, ct, "Purchase");
            return Ok(result);
        }

        [HttpPost("sales-bills/parse")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(BulkImportService.MaxFileSizeBytes + 1024 * 1024)]
        public async Task<ActionResult<PurchaseBillBulkParseResponseDto>> ParseSalesBills(
            IFormFile? file,
            CancellationToken ct)
        {
            if (file == null || file.Length == 0)
                return BadRequest(new { message = "Import file is required." });

            byte[] bytes;
            using (var ms = new MemoryStream((int)file.Length))
            {
                await file.CopyToAsync(ms, ct);
                bytes = ms.ToArray();
            }

            var companyId = User.GetCompanyId();
            var result = await _purchaseBulkImportService.ParseAsync(
                companyId,
                bytes,
                file.FileName,
                file.ContentType ?? string.Empty,
                ct,
                "Sales");
            return Ok(result);
        }

        [HttpPost("sales-bills/commit")]
        public async Task<ActionResult<PurchaseBillBulkCommitResponseDto>> CommitSalesBills(
            [FromBody] PurchaseBillBulkCommitRequestDto request,
            CancellationToken ct)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            var result = await _purchaseBulkImportService.CommitAsync(companyId, username, request, ct, "Sales");
            return Ok(result);
        }

        [HttpPost("vouchers/parse")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(BulkImportService.MaxFileSizeBytes + 1024 * 1024)]
        public async Task<ActionResult<VoucherBulkParseResponseDto>> ParseVouchers(
            IFormFile? file,
            [FromQuery] int? financialYearId,
            CancellationToken ct)
        {
            if (_voucherBulkImportService == null)
                return StatusCode(500, new { message = "Voucher bulk import service is not configured." });
            if (file == null || file.Length == 0)
                return BadRequest(new { message = "Import file is required." });

            byte[] bytes;
            using (var ms = new MemoryStream((int)file.Length))
            {
                await file.CopyToAsync(ms, ct);
                bytes = ms.ToArray();
            }

            var companyId = User.GetCompanyId();
            var result = await _voucherBulkImportService.ParseAsync(
                companyId,
                bytes,
                file.FileName,
                file.ContentType ?? string.Empty,
                ct,
                financialYearId);
            return Ok(result);
        }

        [HttpPost("vouchers/commit")]
        public async Task<ActionResult<VoucherBulkCommitResponseDto>> CommitVouchers(
            [FromBody] VoucherBulkCommitRequestDto request,
            CancellationToken ct)
        {
            if (_voucherBulkImportService == null)
                return StatusCode(500, new { message = "Voucher bulk import service is not configured." });

            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            var result = await _voucherBulkImportService.CommitAsync(companyId, username, request, ct);
            return Ok(result);
        }

        [HttpPost("xml-migration/parse")]
        [RequestSizeLimit(15 * 1024 * 1024)]
        public async Task<ActionResult<XmlMigrationPreviewDto>> ParseXmlMigration(
            [FromBody] XmlMigrationRequestDto request,
            CancellationToken ct)
        {
            if (_xmlMigrationService == null)
                return StatusCode(500, new { message = "XML migration service is not configured." });

            try
            {
                var companyId = User.GetCompanyId();
                var result = await _xmlMigrationService.ParseXmlAsync(companyId, request, ct);
                return Ok(result);
            }
            catch (System.Xml.XmlException)
            {
                return BadRequest(new { message = "Invalid or unsafe XML content." });
            }
        }

        [HttpPost("xml-migration/commit")]
        [Authorize(Policy = "RequireAccountant")]
        [RequestSizeLimit(15 * 1024 * 1024)]
        public async Task<ActionResult<XmlMigrationCommitResultDto>> CommitXmlMigration(
            [FromBody] XmlMigrationRequestDto request,
            CancellationToken ct)
        {
            if (_xmlMigrationService == null)
                return StatusCode(500, new { message = "XML migration service is not configured." });

            try
            {
                var companyId = User.GetCompanyId();
                var username = User.Identity?.Name ?? "System";
                var result = await _xmlMigrationService.CommitXmlAsync(companyId, username, request, ct);
                return Ok(result);
            }
            catch (System.Xml.XmlException)
            {
                return BadRequest(new { message = "Invalid or unsafe XML content." });
            }
        }
    }
}
