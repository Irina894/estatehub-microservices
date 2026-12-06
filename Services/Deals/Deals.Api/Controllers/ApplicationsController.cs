using Deals.Api.Metrics;
using Deals.Bll.DTOs;
using Deals.Bll.Services;
using Microsoft.AspNetCore.Mvc;
using Platform.Security;

namespace Deals.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ApplicationsController(IApplicationService service, DealsMetrics metrics) : ControllerBase
{
    /// <summary>Список заявок із пагінацією та фільтром за статусом.</summary>
    [RequirePermission(Permissions.Deals.Read)]
    [HttpGet]
    public async Task<ActionResult<PagedResultDto<ApplicationDto>>> GetPaged(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] string? status = null) =>
        Ok(await service.GetPagedAsync(page, pageSize, status));

    [RequirePermission(Permissions.Deals.Read)]
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ApplicationDto>> Get(Guid id) => Ok(await service.GetAsync(id));

    [RequirePermission(Permissions.Deals.Create)]
    [HttpPost]
    public async Task<ActionResult<ApplicationDto>> Create(CreateApplicationDto dto)
    {
        var created = await service.CreateAsync(dto);
        metrics.ApplicationCreated();                      // бізнес-метрика: лише після успішного створення
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    /// <summary>Відхилення заявки (перевіряється допустимість переходу та RowVersion).</summary>
    [RequirePermission(Permissions.Deals.Update)]
    [HttpPatch("{id:guid}/status")]
    public async Task<ActionResult<ApplicationDto>> ChangeStatus(Guid id, ChangeApplicationStatusDto dto)
    {
        var updated = await service.ChangeStatusAsync(id, dto);
        metrics.StatusChanged(dto.Status);
        return Ok(updated);
    }

    /// <summary>М'яке видалення заявки.</summary>
    [RequirePermission(Permissions.Deals.Delete)]
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        await service.DeleteAsync(id);
        return NoContent();
    }

    /// <summary>Транзакція: затвердження заявки + створення огляду.</summary>
    [RequirePermission(Permissions.Deals.Approve)]
    [HttpPost("{id:guid}/approve")]
    public async Task<ActionResult<ViewingDto>> Approve(Guid id, ApproveApplicationDto dto)
    {
        using var _ = metrics.MeasureOperation("approve");   // тривалість + in-flight
        var viewing = await service.ApproveAsync(id, dto);
        metrics.StatusChanged("approved");
        return Ok(viewing);
    }

    /// <summary>Транзакція: підписання договору + завершення заявки.</summary>
    [RequirePermission(Permissions.Deals.Update)]
    [HttpPost("{id:guid}/contract")]
    public async Task<ActionResult<ContractDto>> SignContract(Guid id, SignContractDto dto)
    {
        using var _ = metrics.MeasureOperation("sign_contract");
        var contract = await service.SignContractAsync(id, dto);
        metrics.StatusChanged("completed");
        return Ok(contract);
    }

    [RequirePermission(Permissions.Deals.Read)]
    [HttpGet("{id:guid}/contract")]
    public async Task<ActionResult<ContractDto>> GetContract(Guid id) => Ok(await service.GetContractAsync(id));

    [RequirePermission(Permissions.Deals.Read)]
    [HttpGet("{id:guid}/viewings")]
    public async Task<ActionResult<IReadOnlyList<ViewingDto>>> GetViewings(Guid id) =>
        Ok(await service.GetViewingsAsync(id));

    /// <summary>M:N: призначення рієлтора на заявку (listing_agent / buyer_agent).</summary>
    [RequirePermission(Permissions.Deals.Update)]
    [HttpPost("{id:guid}/realtors")]
    public async Task<ActionResult<ApplicationRealtorDto>> AssignRealtor(Guid id, AssignRealtorDto dto) =>
        Ok(await service.AssignRealtorAsync(id, dto));

    [RequirePermission(Permissions.Deals.Read)]
    [HttpGet("{id:guid}/realtors")]
    public async Task<ActionResult<IReadOnlyList<ApplicationRealtorDto>>> GetRealtors(Guid id) =>
        Ok(await service.GetRealtorsAsync(id));
}
