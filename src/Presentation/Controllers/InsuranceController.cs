using Application;
using Application.Common.Models;
using Application.Contracts;
using Application.DTOs;
using Application.DTOs.Insurance;
using Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace API.Controllers;

[Route("api/[controller]")]
public class InsuranceController : BaseController
{
    private readonly IInsuranceService _service;
    private readonly IAuthService _authService;
    public InsuranceController(IInsuranceService service, IAuthService authService)
    {
        _service = service;
        _authService = authService;
    }

    [HttpGet("overview")]
    public async Task<IActionResult> Overview() => HandleResult(await _service.GetOverviewAsync(UserId));

    [HttpGet("{id}/policy-number")]
    public async Task<IActionResult> GetPolicyNumber(int id)
    {
        Response.Headers["Cache-Control"] = "no-store";
        var stepUp = await _authService.ValidateStepUpTokenAsync(UserId, Request.Headers["X-Step-Up-Token"].FirstOrDefault());
        if (stepUp.IsFailure) return HandleResult(Result.Failure<string?>(stepUp.Error));
        return HandleResult(await _service.GetPolicyNumberAsync(UserId, id));
    }

    [HttpPost("upsert")]
    public async Task<IActionResult> Upsert([FromBody] UpsertInsurancePolicyDto dto) => HandleResult(await _service.UpsertAsync(UserId, dto));

    [HttpPost("mark-paid")]
    public async Task<IActionResult> MarkPaid([FromBody] DeleteDto dto) => HandleResult(await _service.MarkPaidAsync(UserId, dto.Id));

    [HttpPost("delete")]
    public async Task<IActionResult> Delete([FromBody] DeleteDto dto) => HandleResult(await _service.DeleteAsync(UserId, dto.Id));
}
