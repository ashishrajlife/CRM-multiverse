using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;
using MultiverseCRM.ViewModels;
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

    public class EmployeeMonthlySummaryVm
    {
        public int UserId { get; set; }
        public string EmployeeName { get; set; } = "";
        public string Username { get; set; } = "";
        public string RoleName { get; set; } = "";
        public int PresentDays { get; set; }
        public int TotalCheckIns { get; set; }
        public int TotalCheckOuts { get; set; }
        public int LateCheckIns { get; set; }
        public double TotalWorkingHours { get; set; }
        public double AvgWorkingHours { get; set; }
        public string FirstCheckInIst { get; set; } = "—";
        public string LastCheckOutIst { get; set; } = "—";
    }

    public class DailyChartPointVm
    {
        public string DateLabel { get; set; } = "";
        public string IsoDate { get; set; } = "";
        public double TotalHours { get; set; }
        public int PresentCount { get; set; }
    }

    public class MonthlyReportVm
    {
        public string TenantName { get; set; } = "";
        public string ViewerName { get; set; } = "";
        public string ViewerRole { get; set; } = "";
        public string AccessScope { get; set; } = "Own";
        public bool CanFilterEmployees { get; set; }
        public string FromDate { get; set; } = "";
        public string ToDate { get; set; } = "";
        public int? SelectedUserId { get; set; }
        public int TotalEmployeesInScope { get; set; }
        public int TotalPresentDays { get; set; }
        public double TotalWorkingHours { get; set; }
        public double AvgDailyHours { get; set; }
        public int TotalLateCheckIns { get; set; }
        public List<EmployeeOptionVm> AllowedEmployees { get; set; } = new();
        public List<EmployeeMonthlySummaryVm> Summaries { get; set; } = new();
        public List<DailyChartPointVm> DailyChart { get; set; } = new();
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

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> MonthlyReport(
        string? fromDate = null,
        string? toDate = null,
        int? employeeId = null,
        string? company = null,
        string? username = null,
        bool formatJson = false)
    {
        int tenantId = 0;
        string tenantName = User.FindFirstValue("TenantName") ?? "Workspace";
        User? currentUser = null;

        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (int.TryParse(tenantIdClaim, out int claimedTenantId) && claimedTenantId > 0)
        {
            tenantId = claimedTenantId;
            var claimedUsers = await _context.Users
                .IgnoreQueryFilters()
                .Include(u => u.Role)
                .Where(u => u.TenantId == tenantId && u.IsActive)
                .ToListAsync();

            currentUser = ResolveCurrentUser(claimedUsers, User);
        }
        else if (!string.IsNullOrWhiteSpace(company) && !string.IsNullOrWhiteSpace(username))
        {
            var compKey = company.Trim().ToLower();
            var userKey = username.Trim().ToLower();

            var matchedUser = await _context.Users
                .IgnoreQueryFilters()
                .Include(u => u.Role)
                .Include(u => u.Tenant)
                .FirstOrDefaultAsync(u =>
                    u.IsActive &&
                    u.Username.ToLower() == userKey &&
                    (
                        (u.Tenant != null && u.Tenant.Name != null && u.Tenant.Name.ToLower() == compKey) ||
                        _context.AttendancePunches.IgnoreQueryFilters().Any(p =>
                            p.UserId == u.Id && p.CompanySubdomain.ToLower() == compKey)
                    ));

            if (matchedUser != null)
            {
                tenantId = matchedUser.TenantId;
                tenantName = matchedUser.Tenant?.Name ?? company.Trim();
                currentUser = matchedUser;
            }
        }

        if (tenantId <= 0 || currentUser == null)
            return Unauthorized(new { message = "Session expired or user not found." });

        var allTenantUsers = await _context.Users
            .IgnoreQueryFilters()
            .Include(u => u.Role)
            .Where(u => u.TenantId == tenantId && u.IsActive)
            .ToListAsync();

        currentUser = allTenantUsers.FirstOrDefault(u => u.Id == currentUser.Id) ?? currentUser;

        var (allowedUsers, scopeLabel, canFilterEmployees) = GetAllowedUsersForViewer(currentUser, allTenantUsers);

        var nowIst = IstTime.ToIst(DateTime.UtcNow);
        var defaultFromIst = new DateTime(nowIst.Year, nowIst.Month, 1);
        var defaultToIst = nowIst.Date;

        DateTime parsedFromIst = DateTime.TryParseExact(fromDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)
            ? f.Date
            : defaultFromIst;

        DateTime parsedToIst = DateTime.TryParseExact(toDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? t.Date
            : defaultToIst;

        if (parsedToIst < parsedFromIst)
            parsedToIst = parsedFromIst;

        int? effectiveUserId = canFilterEmployees
            ? (employeeId.HasValue && allowedUsers.Any(u => u.Id == employeeId.Value) ? employeeId.Value : null)
            : currentUser.Id;

        var targetUsers = effectiveUserId.HasValue
            ? allowedUsers.Where(u => u.Id == effectiveUserId.Value).ToList()
            : allowedUsers;

        var targetUserIds = targetUsers.Select(u => u.Id).ToHashSet();

        var rangeStartUtc = IstTime.IstToUtc(parsedFromIst);
        var rangeEndExclusiveUtc = IstTime.IstToUtc(parsedToIst.AddDays(1));

        var punches = await _context.AttendancePunches
            .IgnoreQueryFilters()
            .Where(p => p.TenantId == tenantId &&
                        targetUserIds.Contains(p.UserId) &&
                        p.PunchedAtUtc >= rangeStartUtc &&
                        p.PunchedAtUtc < rangeEndExclusiveUtc)
            .OrderBy(p => p.PunchedAtUtc)
            .ToListAsync();

        var lateCutoff = new TimeSpan(9, 45, 0);

        var summaries = new List<EmployeeMonthlySummaryVm>();
        var dailyHoursMap = new Dictionary<DateTime, double>();
        var dailyPresentUsersMap = new Dictionary<DateTime, HashSet<int>>();

        for (var d = parsedFromIst; d <= parsedToIst; d = d.AddDays(1))
        {
            dailyHoursMap[d] = 0;
            dailyPresentUsersMap[d] = new HashSet<int>();
        }

        foreach (var emp in targetUsers.OrderBy(u => u.FullName))
        {
            var empPunches = punches
                .Where(p => p.UserId == emp.Id)
                .OrderBy(p => p.PunchedAtUtc)
                .ToList();

            var istPunches = empPunches
                .Select(p => new
                {
                    Punch = p,
                    IstTimeVal = IstTime.ToIst(p.PunchedAtUtc)
                })
                .ToList();

            var checkIns = istPunches.Where(x => string.Equals(x.Punch.PunchType, "CheckIn", StringComparison.OrdinalIgnoreCase)).ToList();
            var checkOuts = istPunches.Where(x => string.Equals(x.Punch.PunchType, "CheckOut", StringComparison.OrdinalIgnoreCase)).ToList();

            var presentDates = checkIns.Select(x => x.IstTimeVal.Date).Distinct().ToList();
            foreach (var pd in presentDates)
            {
                if (dailyPresentUsersMap.TryGetValue(pd, out var set))
                    set.Add(emp.Id);
            }

            double totalMinutes = 0;
            DateTime? openCheckInUtc = null;
            DateTime? openCheckInIstDate = null;

            foreach (var item in istPunches)
            {
                var isIn = string.Equals(item.Punch.PunchType, "CheckIn", StringComparison.OrdinalIgnoreCase);
                var isOut = string.Equals(item.Punch.PunchType, "CheckOut", StringComparison.OrdinalIgnoreCase);

                if (isIn)
                {
                    openCheckInUtc = item.Punch.PunchedAtUtc;
                    openCheckInIstDate = item.IstTimeVal.Date;
                }
                else if (isOut && openCheckInUtc.HasValue)
                {
                    var mins = Math.Max(0, (item.Punch.PunchedAtUtc - openCheckInUtc.Value).TotalMinutes);
                    totalMinutes += mins;

                    var bucketDate = openCheckInIstDate ?? item.IstTimeVal.Date;
                    if (dailyHoursMap.ContainsKey(bucketDate))
                        dailyHoursMap[bucketDate] += Math.Round(mins / 60.0, 2);

                    openCheckInUtc = null;
                    openCheckInIstDate = null;
                }
            }

            var lateCount = checkIns.Count(x => x.IstTimeVal.TimeOfDay > lateCutoff);
            var totalHours = Math.Round(totalMinutes / 60.0, 2);
            var avgHours = presentDates.Count > 0 ? Math.Round(totalHours / presentDates.Count, 2) : 0;

            summaries.Add(new EmployeeMonthlySummaryVm
            {
                UserId = emp.Id,
                EmployeeName = string.IsNullOrWhiteSpace(emp.FullName) ? emp.Username : emp.FullName,
                Username = emp.Username,
                RoleName = emp.Role?.Name ?? "Member",
                PresentDays = presentDates.Count,
                TotalCheckIns = checkIns.Count,
                TotalCheckOuts = checkOuts.Count,
                LateCheckIns = lateCount,
                TotalWorkingHours = totalHours,
                AvgWorkingHours = avgHours,
                FirstCheckInIst = checkIns.Count > 0 ? checkIns.First().IstTimeVal.ToString("dd MMM hh:mm tt", CultureInfo.InvariantCulture) : "—",
                LastCheckOutIst = checkOuts.Count > 0 ? checkOuts.Last().IstTimeVal.ToString("dd MMM hh:mm tt", CultureInfo.InvariantCulture) : "—"
            });
        }

        var dailyChart = dailyHoursMap
            .OrderBy(kv => kv.Key)
            .Select(kv => new DailyChartPointVm
            {
                DateLabel = kv.Key.ToString("dd MMM", CultureInfo.InvariantCulture),
                IsoDate = kv.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                TotalHours = Math.Round(kv.Value, 2),
                PresentCount = dailyPresentUsersMap.TryGetValue(kv.Key, out var uSet) ? uSet.Count : 0
            })
            .ToList();

        var grandHours = Math.Round(summaries.Sum(s => s.TotalWorkingHours), 2);
        var grandPresentDays = summaries.Sum(s => s.PresentDays);
        var daySpan = Math.Max(1, (parsedToIst - parsedFromIst).Days + 1);

        var vm = new MonthlyReportVm
        {
            TenantName = tenantName,
            ViewerName = string.IsNullOrWhiteSpace(currentUser.FullName) ? currentUser.Username : currentUser.FullName,
            ViewerRole = currentUser.Role?.Name ?? "Member",
            AccessScope = scopeLabel,
            CanFilterEmployees = canFilterEmployees,
            FromDate = parsedFromIst.ToString("yyyy-MM-dd"),
            ToDate = parsedToIst.ToString("yyyy-MM-dd"),
            SelectedUserId = effectiveUserId,
            TotalEmployeesInScope = targetUsers.Count,
            TotalPresentDays = grandPresentDays,
            TotalWorkingHours = grandHours,
            AvgDailyHours = Math.Round(grandHours / daySpan, 2),
            TotalLateCheckIns = summaries.Sum(s => s.LateCheckIns),
            AllowedEmployees = allowedUsers
                .OrderBy(u => u.FullName)
                .Select(u => new EmployeeOptionVm
                {
                    Id = u.Id,
                    Label = string.IsNullOrWhiteSpace(u.FullName) ? u.Username : $"{u.FullName} (@{u.Username})"
                })
                .ToList(),
            Summaries = summaries,
            DailyChart = dailyChart
        };

        if (formatJson)
            return Json(vm);

        return View(vm);
    }

    private static User? ResolveCurrentUser(List<User> tenantUsers, ClaimsPrincipal principal)
    {
        var idClaim = principal.FindFirstValue(ClaimTypes.NameIdentifier)
                      ?? principal.FindFirstValue("UserId");
        if (int.TryParse(idClaim, out int uid))
        {
            var byId = tenantUsers.FirstOrDefault(u => u.Id == uid);
            if (byId != null) return byId;
        }

        var username = principal.Identity?.Name ?? principal.FindFirstValue(ClaimTypes.Name);
        if (!string.IsNullOrWhiteSpace(username))
        {
            return tenantUsers.FirstOrDefault(u =>
                string.Equals(u.Username, username, StringComparison.OrdinalIgnoreCase));
        }

        return null;
    }

    private static (List<User> AllowedUsers, string Scope, bool CanFilter) GetAllowedUsersForViewer(
        User viewer, List<User> allTenantUsers)
    {
        var roleName = (viewer.Role?.Name ?? "").Trim();
        var scope = (viewer.Role?.DataScope ?? "Own").Trim();

        if (string.Equals(roleName, "Admin", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(scope, "All", StringComparison.OrdinalIgnoreCase) ||
            viewer.Role?.Level == 1)
        {
            return (allTenantUsers, "All", true);
        }

        if (string.Equals(roleName, "Manager", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(scope, "Team", StringComparison.OrdinalIgnoreCase) ||
            viewer.Role?.Level == 2)
        {
            var allowedIds = new HashSet<int> { viewer.Id };
            bool added;
            do
            {
                added = false;
                foreach (var u in allTenantUsers)
                {
                    if (u.ReportsToUserId.HasValue &&
                        allowedIds.Contains(u.ReportsToUserId.Value) &&
                        allowedIds.Add(u.Id))
                    {
                        added = true;
                    }
                }
            } while (added);

            var teamUsers = allTenantUsers.Where(u => allowedIds.Contains(u.Id)).ToList();
            return (teamUsers, "Team", true);
        }

        return (new List<User> { viewer }, "Own", false);
    }
}