using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MultiverseCRM.Middleware;

namespace MultiverseCRM.Controllers;

[Authorize]
[RequirePermission("financial.view")]
[Route("financial/invoices")]
[Route("Invoices")]
public class InvoicesController : Controller
{
    [HttpGet("")]
    [HttpGet("Index")]
    public IActionResult Index()
    {
        ViewData["Title"] = "Invoices";
        return View();
    }
}