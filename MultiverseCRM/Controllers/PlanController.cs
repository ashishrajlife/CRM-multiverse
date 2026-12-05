using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MultiverseCRM.Services;

namespace MultiverseCRM.Controllers;

[Authorize]
public class PlanController : Controller
{
    private readonly IPlanLimitService _limits;

    public PlanController(IPlanLimitService limits) => _limits = limits;

    [HttpGet]
    public async Task<IActionResult> Info() =>
        PartialView("_PlanCard", await _limits.GetSummaryAsync());
}