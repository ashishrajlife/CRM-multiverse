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
        public string PunchedAtIstInput { get; set; } = "";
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
        public int PageNumber { get; set; } = 1;
        public int PageSize { get; set; } = 15;
        public int TotalPages { get; set; } = 1;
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
        string? q = null,
        int page = 1)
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

        const int pageSize = 15;
        var filteredCount = await query.CountAsync();
        var totalPages = Math.Max(1, (int)Math.Ceiling(filteredCount / (double)pageSize));
        var safePage = Math.Clamp(page, 1, totalPages);

        var rawList = await query
            .OrderByDescending(p => p.PunchedAtUtc)
            .Skip((safePage - 1) * pageSize)
            .Take(pageSize)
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
            TotalPunches = filteredCount,
            TodayCheckIns = todayPunches.Count(x => x.PunchType == "CheckIn"),
            TodayCheckOuts = todayPunches.Count(x => x.PunchType == "CheckOut"),
            ActiveEmployeesToday = todayPunches.Select(x => x.UserId).Distinct().Count(),
            PageNumber = safePage,
            PageSize = pageSize,
            TotalPages = totalPages,
            Employees = employees,
            Rows = rawList.Select(p =>
            {
                var istDt = IstTime.ToIst(p.PunchedAtUtc);
                return new AttendanceRowVm
                {
                    Id = p.Id,
                    UserId = p.UserId,
                    EmployeeName = string.IsNullOrWhiteSpace(p.User?.FullName) ? p.Username : p.User!.FullName,
                    Username = p.Username,
                    RoleName = p.User?.Role?.Name ?? "Employee",
                    PunchType = p.PunchType,
                    PunchedAtIst = IstTime.Format(p.PunchedAtUtc),
                    PunchedAtIstInput = istDt.ToString("yyyy-MM-ddTHH:mm"),
                    Latitude = p.Latitude,
                    Longitude = p.Longitude,
                    AccuracyMeters = p.AccuracyMeters,
                    LocationAddress = p.LocationAddress,
                    SelfieUrl = p.SelfieUrl,
                    DeviceInfo = p.DeviceInfo
                };
            }).ToList()
        };

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditPunch(
        int id,
        string newPunchedAtIst,
        string? fromDate = null,
        string? toDate = null,
        int? employeeId = null,
        string? q = null,
        int page = 1)
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return Forbid();

        if (!DateTime.TryParse(newPunchedAtIst, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedIst))
        {
            TempData["Error"] = "Please select a valid date and time.";
            return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
        }

        var nowIst = IstTime.ToIst(DateTime.UtcNow);
        if (parsedIst > nowIst.AddMinutes(1))
        {
            TempData["Error"] = "Punch date/time cannot be in the future.";
            return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
        }

        var punch = await _context.AttendancePunches
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenantId);

        if (punch == null)
        {
            TempData["Error"] = "Attendance record not found.";
            return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
        }

        var newUtc = IstTime.IstToUtc(parsedIst);

        // Time checks against adjacent punches of the same employee
        var siblingPunches = await _context.AttendancePunches
            .IgnoreQueryFilters()
            .Where(p => p.TenantId == tenantId &&
                        p.UserId == punch.UserId &&
                        p.Id != punch.Id &&
                        p.PunchedAtUtc >= newUtc.AddHours(-24) &&
                        p.PunchedAtUtc <= newUtc.AddHours(24))
            .OrderBy(p => p.PunchedAtUtc)
            .ToListAsync();

        if (siblingPunches.Any(p => Math.Abs((p.PunchedAtUtc - newUtc).TotalSeconds) < 30))
        {
            TempData["Error"] = "Another punch already exists too close to this timestamp.";
            return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
        }

        if (string.Equals(punch.PunchType, "CheckOut", StringComparison.OrdinalIgnoreCase))
        {
            var latestBefore = siblingPunches
                .Where(p => p.PunchedAtUtc <= punch.PunchedAtUtc)
                .OrderByDescending(p => p.PunchedAtUtc)
                .FirstOrDefault();

            if (latestBefore != null &&
                string.Equals(latestBefore.PunchType, "CheckIn", StringComparison.OrdinalIgnoreCase) &&
                newUtc < latestBefore.PunchedAtUtc)
            {
                TempData["Error"] = $"Punch Out cannot be earlier than Punch In ({IstTime.Format(latestBefore.PunchedAtUtc)}).";
                return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
            }
        }
        else if (string.Equals(punch.PunchType, "CheckIn", StringComparison.OrdinalIgnoreCase))
        {
            var earliestAfter = siblingPunches
                .Where(p => p.PunchedAtUtc >= punch.PunchedAtUtc)
                .OrderBy(p => p.PunchedAtUtc)
                .FirstOrDefault();

            if (earliestAfter != null &&
                string.Equals(earliestAfter.PunchType, "CheckOut", StringComparison.OrdinalIgnoreCase) &&
                newUtc > earliestAfter.PunchedAtUtc)
            {
                TempData["Error"] = $"Punch In cannot be later than Punch Out ({IstTime.Format(earliestAfter.PunchedAtUtc)}).";
                return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
            }
        }

        punch.PunchedAtUtc = newUtc;
        await _context.SaveChangesAsync();

        TempData["Success"] = $"Updated {punch.PunchType} time to {IstTime.Format(newUtc)}.";
        return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
    }
}