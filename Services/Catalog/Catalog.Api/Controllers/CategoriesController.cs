using Catalog.Bll.Dtos;
using Catalog.Bll.Services;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Platform.Security;

namespace Catalog.Api.Controllers;

[Route("api/[controller]")]
public class CategoriesController(ICategoryService service, IValidator<CreateCategoryDto> validator) : ApiControllerBase
{
    [RequirePermission(Permissions.Catalog.Read)]
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CategoryDto>>> GetAll(CancellationToken ct)
        => Ok(await service.GetAllAsync(ct));

    [RequirePermission(Permissions.Catalog.Read)]
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(CategoryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CategoryDto>> GetById(Guid id, CancellationToken ct)
        => Ok(await service.GetByIdAsync(id, ct));

    /// <summary>Категорія з її об'єктами (Explicit Loading — 2 SQL-запити).</summary>
    [RequirePermission(Permissions.Catalog.Read)]
    [HttpGet("{id:guid}/properties")]
    public async Task<ActionResult<CategoryWithPropertiesDto>> GetWithProperties(Guid id, CancellationToken ct)
        => Ok(await service.GetWithPropertiesAsync(id, ct));

    [RequirePermission(Permissions.Catalog.Create)]
    [HttpPost]
    [ProducesResponseType(typeof(CategoryDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CategoryDto>> Create([FromBody] CreateCategoryDto dto, CancellationToken ct)
    {
        if (await ValidateAsync(validator, dto, ct) is { } bad) return bad;

        var created = await service.CreateAsync(dto, ct);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }
}
