using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Services;
using System.Globalization;
using System.Security.Claims;

namespace MultiverseCRM.Controllers;

[Authorize]
public class AttendanceController : Controller
{
    private readonly AppDbContext _context;

    public AttendanceController(AppDbContext context)
    {
        _context = context;
    }

    public class AttendanceRowVm
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public string EmployeeName { get; set; } = "";
        public string Username { get; set; } = "";
        public string RoleName { get; set; } = "";
        public string PunchType { get; set; } = "";
        public string PunchedAtIst { get; set; } = "";
        public decimal Latitude { get; set; }
        public decimal Longitude { get; set; }
        public double? AccuracyMeters { get; set; }
        public string? LocationAddress { get; set; }
        public string? SelfieUrl { get; set; }
        public string? DeviceInfo { get; set; }
    }

    public class AttendanceDashboardVm
    {
        public string TenantName { get; set; } = "";
        public string FromDate { get; set; } = "";
        public string ToDate { get; set; } = "";
        public int? SelectedUserId { get; set; }
        public string? SearchQuery { get; set; }
        public int TotalPunches { get; set; }
        public int TodayCheckIns { get; set; }
        public int TodayCheckOuts { get; set; }
        public int ActiveEmployeesToday { get; set; }
        public List<EmployeeOptionVm> Employees { get; set; } = new();
        public List<AttendanceRowVm> Rows { get; set; } = new();
    }

    public class EmployeeOptionVm
    {
        public int Id { get; set; }
        public string Label { get; set; } = "";
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        string? fromDate = null,
        string? toDate = null,
        int? employeeId = null,
        string? q = null)
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return Forbid();

        var tenantName = User.FindFirstValue("TenantName") ?? "Workspace";

        var nowIst = IstTime.ToIst(DateTime.UtcNow);
        var defaultFromIst = nowIst.Date.AddDays(-6);
        var defaultToIst = nowIst.Date;

        DateTime parsedFromIst = DateTime.TryParseExact(fromDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)
            ? f.Date
            : defaultFromIst;

        DateTime parsedToIst = DateTime.TryParseExact(toDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? t.Date
            : defaultToIst;

        if (parsedToIst < parsedFromIst)
            parsedToIst = parsedFromIst;

        // IST day boundaries converted to UTC for querying PunchedAtUtc
        var rangeStartUtc = IstTime.IstToUtc(parsedFromIst);
        var rangeEndExclusiveUtc = IstTime.IstToUtc(parsedToIst.AddDays(1));

        var todayStartUtc = IstTime.IstToUtc(nowIst.Date);
        var todayEndExclusiveUtc = IstTime.IstToUtc(nowIst.Date.AddDays(1));

        var employees = await _context.Users
            .IgnoreQueryFilters()
            .Where(u => u.TenantId == tenantId && u.IsActive)
            .OrderBy(u => u.FullName)
            .Select(u => new EmployeeOptionVm
            {
                Id = u.Id,
                Label = string.IsNullOrWhiteSpace(u.FullName) ? u.Username : $"{u.FullName} (@{u.Username})"
            })
            .ToListAsync();

        var query = _context.AttendancePunches
            .IgnoreQueryFilters()
            .Include(p => p.User)
                .ThenInclude(u => u.Role)
            .Where(p => p.TenantId == tenantId &&
                        p.PunchedAtUtc >= rangeStartUtc &&
                        p.PunchedAtUtc < rangeEndExclusiveUtc);

        if (employeeId.HasValue && employeeId.Value > 0)
            query = query.Where(p => p.UserId == employeeId.Value);

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(p =>
                p.Username.ToLower().Contains(term) ||
                (p.User != null && p.User.FullName.ToLower().Contains(term)) ||
                (p.LocationAddress != null && p.LocationAddress.ToLower().Contains(term)));
        }

        var rawList = await query
            .OrderByDescending(p => p.PunchedAtUtc)
            .Take(300)
            .ToListAsync();

        var todayPunches = await _context.AttendancePunches
            .IgnoreQueryFilters()
            .Where(p => p.TenantId == tenantId &&
                        p.PunchedAtUtc >= todayStartUtc &&
                        p.PunchedAtUtc < todayEndExclusiveUtc)
            .Select(p => new { p.UserId, p.PunchType })
            .ToListAsync();

        var vm = new AttendanceDashboardVm
        {
            TenantName = tenantName,
            FromDate = parsedFromIst.ToString("yyyy-MM-dd"),
            ToDate = parsedToIst.ToString("yyyy-MM-dd"),
            SelectedUserId = employeeId,
            SearchQuery = q?.Trim(),
            TotalPunches = rawList.Count,
            TodayCheckIns = todayPunches.Count(x => x.PunchType == "CheckIn"),
            TodayCheckOuts = todayPunches.Count(x => x.PunchType == "CheckOut"),
            ActiveEmployeesToday = todayPunches.Select(x => x.UserId).Distinct().Count(),
            Employees = employees,
            Rows = rawList.Select(p => new AttendanceRowVm
            {
                Id = p.Id,
                UserId = p.UserId,
                EmployeeName = string.IsNullOrWhiteSpace(p.User?.FullName) ? p.Username : p.User!.FullName,
                Username = p.Username,
                RoleName = p.User?.Role?.Name ?? "Employee",
                PunchType = p.PunchType,
                PunchedAtIst = IstTime.Format(p.PunchedAtUtc),
                Latitude = p.Latitude,
                Longitude = p.Longitude,
                AccuracyMeters = p.AccuracyMeters,
                LocationAddress = p.LocationAddress,
                SelfieUrl = p.SelfieUrl,
                DeviceInfo = p.DeviceInfo
            }).ToList()
        };

        return View(vm);
    }
}