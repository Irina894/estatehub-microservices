using Catalog.Api.IntegrationEvents;
using Catalog.Api.Metrics;
using Catalog.Bll.Dtos;
using Catalog.Bll.Services;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Platform.Security;

namespace Catalog.Api.Controllers;

[Route("api/[controller]")]
public class PropertiesController(
    IPropertyService service,
    IValidator<PropertyQuery> queryValidator,
    IValidator<CreatePropertyDto> createValidator,
    IValidator<UpdatePropertyDto> updateValidator,
    IValidator<ChangePriceDto> priceValidator,
    IValidator<ChangeStatusDto> statusValidator,
    CatalogMetrics metrics,
    CatalogEventPublisher events) : ApiControllerBase
{
    /// <summary>Список із фільтрами, сортуванням і пагінацією (усе в SQL).</summary>
    [RequirePermission(Permissions.Catalog.Read)]
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<PropertyDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<PropertyDto>>> GetAll([FromQuery] PropertyQuery query, CancellationToken ct)
    {
        if (await ValidateAsync(queryValidator, query, ct) is { } bad) return bad;

        using var _ = metrics.MeasureSearch("list");
        var result = await service.GetPagedAsync(query, ct);
        metrics.SearchFound(result.TotalCount);
        Response.Headers["X-Total-Count"] = result.TotalCount.ToString();
        Response.Headers["X-Total-Pages"] = result.TotalPages.ToString();
        return Ok(result);
    }

    /// <summary>Об'єкт з усіма деталями (Eager Loading).</summary>
    [RequirePermission(Permissions.Catalog.Read)]
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(PropertyDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PropertyDetailsDto>> GetById(Guid id, CancellationToken ct)
        => Ok(await service.GetByIdAsync(id, ct));

    /// <summary>Вільні об'єкти міста від найдешевших (друга специфікація).</summary>
    [RequirePermission(Permissions.Catalog.Read)]
    [HttpGet("featured")]
    public async Task<ActionResult<IReadOnlyList<PropertyDto>>> GetFeatured([FromQuery] string city, [FromQuery] int limit = 5, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(city))
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { ["city"] = new[] { "Вкажіть місто." } }));
        using var _ = metrics.MeasureSearch("featured");
        return Ok(await service.GetFeaturedAsync(city.Trim(), limit, ct));
    }

    /// <summary>Об'єкти зі зручністю X, додані після дати (LINQ через проміжну сутність M:N).</summary>
    [RequirePermission(Permissions.Catalog.Read)]
    [HttpGet("by-amenity")]
    public async Task<ActionResult<IReadOnlyList<PropertyDto>>> GetByAmenity([FromQuery] string amenity, [FromQuery] DateTime? since, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(amenity))
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { ["amenity"] = new[] { "Вкажіть назву зручності." } }));
        using var _ = metrics.MeasureSearch("by_amenity");
        return Ok(await service.GetByAmenitySinceAsync(amenity.Trim(), since ?? DateTime.UtcNow.AddYears(-10), ct));
    }

    [RequirePermission(Permissions.Catalog.Create)]
    [HttpPost]
    [ProducesResponseType(typeof(PropertyDetailsDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PropertyDetailsDto>> Create([FromBody] CreatePropertyDto dto, CancellationToken ct)
    {
        if (await ValidateAsync(createValidator, dto, ct) is { } bad) return bad;

        var created = await service.CreateAsync(dto, ct);
        metrics.PropertyCreated();
        await events.PropertyCreatedAsync(created);          // Лаб. 8: подія - лише після успішного збереження
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);   // 201 + Location
    }

    [RequirePermission(Permissions.Catalog.Update)]
    [HttpPut("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdatePropertyDto dto, CancellationToken ct)
    {
        if (await ValidateAsync(updateValidator, dto, ct) is { } bad) return bad;
        var before = await service.GetByIdAsync(id, ct);     // стара назва потрібна події (404, якщо немає)
        await service.UpdateAsync(id, dto, ct);              // збереження в БД
        await events.RenamedAsync(id, before.Title, dto.Title.Trim());   // Лаб. 8: лише після успіху
        return NoContent();
    }

    [RequirePermission(Permissions.Catalog.Update)]
    [HttpPut("{id:guid}/price")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ChangePrice(Guid id, [FromBody] ChangePriceDto dto, CancellationToken ct)
    {
        if (await ValidateAsync(priceValidator, dto, ct) is { } bad) return bad;
        var before = await service.GetByIdAsync(id, ct);     // стара ціна й актуальна назва для події
        await service.ChangePriceAsync(id, dto, ct);         // збереження в БД
        metrics.PriceChanged();
        await events.PriceChangedAsync(id, before.Title, before.Price, dto.Price);   // Лаб. 8: лише після успіху
        return NoContent();
    }

    [RequirePermission(Permissions.Catalog.Publish)]
    [HttpPut("{id:guid}/status")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ChangeStatus(Guid id, [FromBody] ChangeStatusDto dto, CancellationToken ct)
    {
        if (await ValidateAsync(statusValidator, dto, ct) is { } bad) return bad;
        await service.ChangeStatusAsync(id, dto, ct);
        metrics.StatusChanged(dto.Status);
        return NoContent();
    }

    /// <summary>М'яке видалення (IsDeleted = 1).</summary>
    [RequirePermission(Permissions.Catalog.Delete)]
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var before = await service.GetByIdAsync(id, ct);
        await service.DeleteAsync(id, ct);
        await events.DeletedAsync(id, before.Title);          // Лаб. 8
        return NoContent();
    }

    [RequirePermission(Permissions.Catalog.Update)]
    [HttpPost("{id:guid}/amenities/{amenityId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AddAmenity(Guid id, Guid amenityId, CancellationToken ct)
    {
        await service.AddAmenityAsync(id, amenityId, ct);
        return NoContent();
    }

    [RequirePermission(Permissions.Catalog.Update)]
    [HttpDelete("{id:guid}/amenities/{amenityId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RemoveAmenity(Guid id, Guid amenityId, CancellationToken ct)
    {
        await service.RemoveAmenityAsync(id, amenityId, ct);
        return NoContent();
    }
}
