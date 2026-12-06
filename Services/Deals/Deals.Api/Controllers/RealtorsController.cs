using Deals.Bll.DTOs;
using Deals.Bll.Services;
using Microsoft.AspNetCore.Mvc;
using Platform.Security;

namespace Deals.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class RealtorsController(IRealtorService service) : ControllerBase
{
    [RequirePermission(Permissions.Deals.Read)]
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RealtorDto>>> GetAll() => Ok(await service.GetAllAsync());

    [RequirePermission(Permissions.Deals.Read)]
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<RealtorDto>> Get(Guid id) => Ok(await service.GetAsync(id));

    [RequirePermission(Permissions.Deals.Create)]
    [HttpPost]
    public async Task<ActionResult<RealtorDto>> Create(CreateRealtorDto dto)
    {
        var created = await service.CreateAsync(dto);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [RequirePermission(Permissions.Deals.Update)]
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<RealtorDto>> Update(Guid id, UpdateRealtorDto dto) =>
        Ok(await service.UpdateAsync(id, dto));

    /// <summary>Деактивація (рієлтор пов'язаний з історією заявок, фізично не видаляється).</summary>
    [RequirePermission(Permissions.Deals.Delete)]
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Deactivate(Guid id)
    {
        await service.DeactivateAsync(id);
        return NoContent();
    }
}
