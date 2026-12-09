using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;

namespace MultiverseCRM.Controllers;

[ApiController]
[Route("api/mobile")]
[EnableCors("LeadRatCors")]
public class MobileAttendanceController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ITenantProvider _tenant;
    private readonly IWebHostEnvironment _env;

    public MobileAttendanceController(
        AppDbContext context,
        ITenantProvider tenant,
        IWebHostEnvironment env)
    {
        _context = context;
        _tenant = tenant;
        _env = env;
    }

    public class PunchRequestForm
    {
        public string Company { get; set; } = "";
        public string Username { get; set; } = "";
        public string PunchType { get; set; } = ""; // "CheckIn" or "CheckOut"
        public decimal Latitude { get; set; }
        public decimal Longitude { get; set; }
        public double? Accuracy { get; set; }
        public string? DeviceInfo { get; set; }
        public IFormFile? Photo { get; set; }
    }

    [HttpPost("punch")]
    [RequestSizeLimit(15_000_000)]
    public async Task<IActionResult> Punch([FromForm] PunchRequestForm form)
    {
        var companySlug = (form.Company ?? "").Trim().ToLowerInvariant();
        var username = (form.Username ?? "").Trim();
        var punchType = (form.PunchType ?? "").Trim();

        if (string.IsNullOrWhiteSpace(companySlug) || string.IsNullOrWhiteSpace(username))
            return BadRequest(new { success = false, message = "Company and username are required." });

        if (punchType != "CheckIn" && punchType != "CheckOut")
            return BadRequest(new { success = false, message = "PunchType must be CheckIn or CheckOut." });

        if (form.Latitude < -90 || form.Latitude > 90 || form.Longitude < -180 || form.Longitude > 180)
            return BadRequest(new { success = false, message = "Invalid GPS coordinates." });

        // 1. Verify active tenant by subdomain
        var tenant = await _context.Tenants
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Subdomain == companySlug && t.IsActive);

        if (tenant == null)
            return Unauthorized(new { success = false, message = "Company not found or inactive." });

        _tenant.SetTenant(tenant.Id, tenant.Subdomain);

        // 2. Verify active user strictly inside this tenant
        var user = await _context.Users
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.TenantId == tenant.Id &&
                                      u.Username == username &&
                                      u.IsActive);

        if (user == null)
            return Unauthorized(new { success = false, message = "User not found in this company." });

        // 3. Save selfie photo inside tenant-isolated folder
        string? selfieUrl = null;
        if (form.Photo != null && form.Photo.Length > 0)
        {
            var webRoot = _env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot");
            var folderPath = Path.Combine(webRoot, "uploads", "attendance", tenant.Id.ToString());
            Directory.CreateDirectory(folderPath);

            var ext = Path.GetExtension(form.Photo.FileName);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".jpg";

            var fileName = $"{user.Id}_{punchType.ToLowerInvariant()}_{DateTime.UtcNow:yyyyMMdd_HHmmssfff}{ext}";
            var fullPath = Path.Combine(folderPath, fileName);

            await using var stream = new FileStream(fullPath, FileMode.Create);
            await form.Photo.CopyToAsync(stream);

            selfieUrl = $"/uploads/attendance/{tenant.Id}/{fileName}";
        }

        // 4. Insert attendance record
        var punch = new AttendancePunch
        {
            TenantId = tenant.Id,
            UserId = user.Id,
            CompanySubdomain = tenant.Subdomain,
            Username = user.Username,
            PunchType = punchType,
            Latitude = Math.Round(form.Latitude, 6),
            Longitude = Math.Round(form.Longitude, 6),
            AccuracyMeters = form.Accuracy,
            SelfieUrl = selfieUrl,
            DeviceInfo = string.IsNullOrWhiteSpace(form.DeviceInfo)
                ? Request.Headers.UserAgent.ToString()
                : form.DeviceInfo.Trim(),
            PunchedAtUtc = DateTime.UtcNow
        };

        _context.AttendancePunches.Add(punch);
        await _context.SaveChangesAsync();

        var istTimeText = IstTime.Format(punch.PunchedAtUtc);

        return Ok(new
        {
            success = true,
            id = punch.Id,
            punchType = punch.PunchType,
            latitude = punch.Latitude,
            longitude = punch.Longitude,
            accuracyMeters = punch.AccuracyMeters,
            locationAddress = punch.LocationAddress,
            selfieUrl = punch.SelfieUrl,
            punchedAtUtc = punch.PunchedAtUtc,
            punchedAtIst = istTimeText
        });
    }

    [HttpGet("today")]
    public async Task<IActionResult> GetToday([FromQuery] string company, [FromQuery] string username)
    {
        var companySlug = (company ?? "").Trim().ToLowerInvariant();
        var cleanUser = (username ?? "").Trim();

        if (string.IsNullOrWhiteSpace(companySlug) || string.IsNullOrWhiteSpace(cleanUser))
            return BadRequest(new { success = false, message = "Company and username are required." });

        var tenant = await _context.Tenants
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Subdomain == companySlug && t.IsActive);

        if (tenant == null)
            return NotFound(new { success = false, message = "Company not found." });

        var user = await _context.Users
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.TenantId == tenant.Id &&
                                      u.Username == cleanUser &&
                                      u.IsActive);

        if (user == null)
            return NotFound(new { success = false, message = "User not found." });

        var todayIstStart = DateTime.UtcNow.Add(new TimeSpan(5, 30, 0)).Date;
        var sinceUtc = IstTime.IstToUtc(todayIstStart);

        var rawPunches = await _context.AttendancePunches
            .IgnoreQueryFilters()
            .Where(p => p.TenantId == tenant.Id &&
                        p.UserId == user.Id &&
                        p.PunchedAtUtc >= sinceUtc)
            .OrderByDescending(p => p.PunchedAtUtc)
            .Select(p => new
            {
                p.Id,
                p.PunchType,
                p.Latitude,
                p.Longitude,
                p.AccuracyMeters,
                p.SelfieUrl,
                p.PunchedAtUtc
            })
            .ToListAsync();

        var punches = rawPunches.Select(p => new
        {
            p.Id,
            p.PunchType,
            p.Latitude,
            p.Longitude,
            p.AccuracyMeters,
            p.SelfieUrl,
            p.PunchedAtUtc,
            punchedAtIst = IstTime.Format(p.PunchedAtUtc)
        });

        return Ok(new { success = true, punches });
    }
   
}