using Application.Contracts;
using Application.DTOs.Accounts;
using Microsoft.AspNetCore.Mvc;

namespace API.Controllers;

[Route("api/[controller]")]
public class RitualsController : BaseController
{
    private readonly IRitualService _service;

    public RitualsController(IRitualService service)
    {
        _service = service;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] bool includeArchived = false)
        => HandleResult(await _service.GetRitualsAsync(UserId, includeArchived));

    [HttpGet("recommendations")]
    public async Task<IActionResult> GetRecommendations([FromQuery] int? sourceAccountId = null)
        => HandleResult(await _service.GetRecommendationsAsync(UserId, sourceAccountId));

    [HttpGet("funding-guide")]
    public async Task<IActionResult> GetMonthlyFundingGuide()
        => HandleResult(await _service.GetMonthlyFundingGuideAsync(UserId));

    [HttpPost("upsert")]
    public async Task<IActionResult> Upsert([FromBody] UpsertMoneyRitualDto dto)
        => HandleResult(await _service.UpsertRitualAsync(UserId, dto));

    [HttpPost("{id}/delete")]
    public async Task<IActionResult> Delete(int id)
        => HandleResult(await _service.DeleteRitualAsync(UserId, id));

    [HttpPost("{id}/preview")]
    public async Task<IActionResult> Preview(int id, [FromBody] PreviewRitualRequestDto? dto)
        => HandleResult(await _service.PreviewRitualAsync(UserId, id, dto ?? new PreviewRitualRequestDto()));

    [HttpPost("{id}/execute")]
    public async Task<IActionResult> Execute(int id, [FromBody] ExecuteMoneyRitualDto? dto)
        => HandleResult(await _service.ExecuteRitualAsync(UserId, id, dto ?? new ExecuteMoneyRitualDto()));
}
