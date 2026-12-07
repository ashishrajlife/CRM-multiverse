using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MultiverseCRM.Middleware;

namespace MultiverseCRM.Controllers;

[Authorize]
[RequirePermission("financial.view")]
[Route("financial/payments")]
[Route("Payments")]
public class PaymentsController : Controller
{
    [HttpGet("")]
    [HttpGet("Index")]
    public IActionResult Index()
    {
        ViewData["Title"] = "Payments";
        return View();
    }
}