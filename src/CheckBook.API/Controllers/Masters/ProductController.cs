using CheckBook.Domain.Common.Exceptions;
using CheckBook.Application.Security.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Security.Interfaces;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Application.Reports.Accounting.DTOs;
using Microsoft.AspNetCore.Authorization;
using CheckBook.API.Extensions;
using CheckBook.Application.Masters.Interfaces;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Generic;
using System.Threading.Tasks;
using System;

namespace CheckBook.API.Controllers.Masters
{
    [Route("api/[controller]")]
    [Authorize(Policy = "RequireViewer")]
    [ApiController]
    public class ProductController(IProductService productService) : ControllerBase
    {
        private readonly IProductService _productService = productService;

        [HttpGet]
        public async Task<ActionResult<IEnumerable<ProductDto>>> GetProducts()
        {
            var companyId = User.GetCompanyId();
            var products = await _productService.GetProductsAsync(companyId);
            return Ok(products);
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<ProductDto>> GetProduct(int id)
        {
            var companyId = User.GetCompanyId();
            var dto = await _productService.GetProductAsync(id, companyId);

            if (dto == null) return NotFound();

            return Ok(dto);
        }

        private bool ValidateProductData(ProductCreateDto dto, out string errorMessage)
        {
            if (dto.GSTPercent < 0 || dto.GSTPercent > 100)
            {
                errorMessage = "GST Percent must be between 0 and 100.";
                return false;
            }
            if (dto.PurchasePrice < 0 || dto.SalePrice < 0)
            {
                errorMessage = "Prices cannot be negative.";
                return false;
            }
            errorMessage = string.Empty;
            return true;
        }

        [HttpPost]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<ProductDto>> PostProduct(ProductCreateDto dto)
        {
            if (!ValidateProductData(dto, out var errorMessage))
            {
                throw new BusinessException(errorMessage);
            }

            var companyId = User.GetCompanyId();
            
            var productId = await _productService.CreateProductAsync(dto, companyId);

            return CreatedAtAction(nameof(GetProduct), new { id = productId }, null);
        }

        [HttpPut("{id}")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<IActionResult> PutProduct(int id, ProductCreateDto dto)
        {
            if (!ValidateProductData(dto, out var errorMessage))
            {
                throw new BusinessException(errorMessage);
            }

            var companyId = User.GetCompanyId();
            
            try
            {
                await _productService.UpdateProductAsync(id, dto, companyId);
            }
            catch (System.Exception ex) when (ex.Message == "Product not found")
            {
                return NotFound();
            }

            return NoContent();
        }

        [HttpDelete("{id}")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<IActionResult> DeleteProduct(int id)
        {
            var companyId = User.GetCompanyId();
            
            try
            {
                await _productService.DeleteProductAsync(id, companyId);
            }
            catch (System.Exception ex) when (ex.Message == "Product not found")
            {
                return NotFound();
            }
            catch (CheckBook.Domain.Common.Exceptions.BusinessException ex)
            {
                throw new BusinessException(ex.Message);
            }
            catch (System.Exception ex) when (ex.Message.Contains("Cannot delete product"))
            {
                throw new BusinessException(ex.Message);
            }

            return NoContent();
        }

        [HttpPost("bulk-delete")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<ActionResult<BulkDeleteResultDto>> BulkDeleteProducts([FromBody] BulkDeleteRequestDto request)
        {
            var companyId = User.GetCompanyId();
            var result = await _productService.BulkDeleteProductsAsync(
                request?.Ids ?? [],
                companyId);
            return Ok(result);
        }

        [HttpGet("categories")]
        public async Task<ActionResult<IEnumerable<ProductCategoryDto>>> GetCategories()
        {
            var companyId = User.GetCompanyId();
            var items = await _productService.GetCategoriesAsync(companyId);
            return Ok(items);
        }

        [HttpPost("categories")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<ProductCategoryDto>> CreateCategory([FromBody] ProductMasterNameDto dto)
        {
            var companyId = User.GetCompanyId();
            var created = await _productService.CreateCategoryAsync(companyId, dto);
            return Ok(created);
        }

        [HttpPut("categories/{id:int}")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<IActionResult> UpdateCategory(int id, [FromBody] ProductMasterNameDto dto)
        {
            var companyId = User.GetCompanyId();
            var updated = await _productService.UpdateCategoryAsync(id, companyId, dto);
            if (updated == null) return NotFound();
            return Ok(updated);
        }

        [HttpDelete("categories/{id:int}")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<IActionResult> DeleteCategory(int id)
        {
            var companyId = User.GetCompanyId();
            try
            {
                await _productService.DeleteCategoryAsync(id, companyId);
                return NoContent();
            }
            catch (KeyNotFoundException)
            {
                return NotFound();
            }
        }

        [HttpGet("groups")]
        public async Task<ActionResult<IEnumerable<ProductGroupDto>>> GetGroups()
        {
            var companyId = User.GetCompanyId();
            var items = await _productService.GetGroupsAsync(companyId);
            return Ok(items);
        }

        [HttpPost("groups")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<ProductGroupDto>> CreateGroup([FromBody] ProductMasterNameDto dto)
        {
            var companyId = User.GetCompanyId();
            var created = await _productService.CreateGroupAsync(companyId, dto);
            return Ok(created);
        }

        [HttpPut("groups/{id:int}")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<IActionResult> UpdateGroup(int id, [FromBody] ProductMasterNameDto dto)
        {
            var companyId = User.GetCompanyId();
            var updated = await _productService.UpdateGroupAsync(id, companyId, dto);
            if (updated == null) return NotFound();
            return Ok(updated);
        }

        [HttpDelete("groups/{id:int}")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<IActionResult> DeleteGroup(int id)
        {
            var companyId = User.GetCompanyId();
            try
            {
                await _productService.DeleteGroupAsync(id, companyId);
                return NoContent();
            }
            catch (KeyNotFoundException)
            {
                return NotFound();
            }
        }
    }
}



