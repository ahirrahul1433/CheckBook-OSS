using Microsoft.AspNetCore.Mvc;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using CheckBook.API.Extensions;
using System;

namespace CheckBook.API.Controllers.Inventory
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Policy = "RequireViewer")]
    public class WarehouseController : ControllerBase
    {
        private readonly IWarehouseService _warehouseService;

        public WarehouseController(IWarehouseService warehouseService)
        {
            _warehouseService = warehouseService;
        }

        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var companyId = User.GetCompanyId();
            var wh = await _warehouseService.GetAllWarehousesAsync(companyId);
            return Ok(wh);
        }

        [HttpGet("{id}")]
        public async Task<IActionResult> GetById(int id)
        {
            var companyId = User.GetCompanyId();
            var wh = await _warehouseService.GetWarehouseByIdAsync(id, companyId);
            if (wh == null) return NotFound();
            return Ok(wh);
        }

        [HttpPost]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<IActionResult> Create([FromBody] WarehouseCreateDto dto)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            var id = await _warehouseService.CreateWarehouseAsync(companyId, dto, username);
            return CreatedAtAction(nameof(GetById), new { id }, new { Id = id });
        }

        [HttpPut("{id}")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<IActionResult> Update(int id, [FromBody] WarehouseCreateDto dto)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            await _warehouseService.UpdateWarehouseAsync(id, companyId, dto, username);
            return NoContent();
        }

        [HttpDelete("{id}")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<IActionResult> Delete(int id)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            await _warehouseService.DeleteWarehouseAsync(id, companyId, username);
            return NoContent();
        }
    }
}
