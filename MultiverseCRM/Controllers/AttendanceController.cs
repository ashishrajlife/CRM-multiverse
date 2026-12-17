using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;
using MultiverseCRM.ViewModels;
using System.Globalization;
using System.Security.Claims;
using System.Text;

namespace MultiverseCRM.Controllers;

[Authorize]
public class AttendanceController : Controller
{
    private const int DefaultPageSize = 15;
    private static readonly TimeSpan LateCutoffIst = new(9, 45, 0);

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
        public string ViewerName { get; set; } = "";
        public string ViewerRole { get; set; } = "";
        public string AccessScope { get; set; } = "Own";
        public bool CanFilterEmployees { get; set; }
        public string FromDate { get; set; } = "";
        public string ToDate { get; set; } = "";
        public int? SelectedUserId { get; set; }
        public string? SearchQuery { get; set; }
        public int TotalPunches { get; set; }
        public int TodayCheckIns { get; set; }
        public int TodayCheckOuts { get; set; }
        public int ActiveEmployeesToday { get; set; }
        public int PageNumber { get; set; } = 1;
        public int PageSize { get; set; } = DefaultPageSize;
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

    private sealed record ViewerScopeContext(
        int TenantId,
        string TenantName,
        User CurrentUser,
        List<User> AllowedUsers,
        HashSet<int> AllowedUserIds,
        string ScopeLabel,
        bool CanFilterEmployees);

    private async Task<ViewerScopeContext?> BuildViewerScopeAsync()
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return null;

        var tenantName = User.FindFirstValue("TenantName") ?? "Workspace";

        // Strictly scoped to this single tenant
        var tenantUsers = await _context.Users
            .IgnoreQueryFilters()
            .Include(u => u.Role)
            .Where(u => u.TenantId == tenantId && u.IsActive)
            .ToListAsync();

        var currentUser = ResolveCurrentUser(tenantUsers, User);
        if (currentUser == null || currentUser.TenantId != tenantId)
            return null;

        var (allowedUsers, scopeLabel, canFilter) = GetAllowedUsersForViewer(currentUser, tenantUsers, tenantId);
        var allowedIds = allowedUsers.Select(u => u.Id).ToHashSet();

        return new ViewerScopeContext(
            tenantId,
            tenantName,
            currentUser,
            allowedUsers,
            allowedIds,
            scopeLabel,
            canFilter);
    }

    private static HashSet<int> ResolveScopedUserIds(ViewerScopeContext ctx, int? requestedEmployeeId)
    {
        if (!ctx.CanFilterEmployees)
            return new HashSet<int> { ctx.CurrentUser.Id };

        if (requestedEmployeeId.HasValue && ctx.AllowedUserIds.Contains(requestedEmployeeId.Value))
            return new HashSet<int> { requestedEmployeeId.Value };

        return ctx.AllowedUserIds;
    }

    private static (DateTime FromIst, DateTime ToIst) NormalizeDateRange(
        string? fromDate, string? toDate, DateTime defaultFrom, DateTime defaultTo)
    {
        var parsedFrom = DateTime.TryParseExact(fromDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)
            ? f.Date
            : defaultFrom.Date;

        var parsedTo = DateTime.TryParseExact(toDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? t.Date
            : defaultTo.Date;

        if (parsedTo < parsedFrom)
            parsedTo = parsedFrom;

        return (parsedFrom, parsedTo);
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        string? fromDate = null,
        string? toDate = null,
        int? employeeId = null,
        string? q = null,
        int page = 1)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null)
            return Forbid();

        int? effectiveUserId = ctx.CanFilterEmployees && employeeId.HasValue && ctx.AllowedUserIds.Contains(employeeId.Value)
            ? employeeId.Value
            : (!ctx.CanFilterEmployees ? ctx.CurrentUser.Id : null);

        var scopedUserIds = ResolveScopedUserIds(ctx, effectiveUserId);

        var nowIst = IstTime.ToIst(DateTime.UtcNow);
        var (parsedFromIst, parsedToIst) = NormalizeDateRange(fromDate, toDate, nowIst.Date.AddDays(-6), nowIst.Date);

        var rangeStartUtc = IstTime.IstToUtc(parsedFromIst);
        var rangeEndExclusiveUtc = IstTime.IstToUtc(parsedToIst.AddDays(1));

        var todayStartUtc = IstTime.IstToUtc(nowIst.Date);
        var todayEndExclusiveUtc = IstTime.IstToUtc(nowIst.Date.AddDays(1));

        var query = _context.AttendancePunches
            .IgnoreQueryFilters()
            .Include(p => p.User)
                .ThenInclude(u => u.Role)
            .Where(p => p.TenantId == ctx.TenantId &&
                        scopedUserIds.Contains(p.UserId) &&
                        p.PunchedAtUtc >= rangeStartUtc &&
                        p.PunchedAtUtc < rangeEndExclusiveUtc);

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(p =>
                p.Username.ToLower().Contains(term) ||
                (p.User != null && p.User.FullName.ToLower().Contains(term)) ||
                (p.LocationAddress != null && p.LocationAddress.ToLower().Contains(term)));
        }

        var filteredCount = await query.CountAsync();
        var totalPages = Math.Max(1, (int)Math.Ceiling(filteredCount / (double)DefaultPageSize));
        var safePage = Math.Clamp(page, 1, totalPages);

        var rawList = await query
            .OrderByDescending(p => p.PunchedAtUtc)
            .Skip((safePage - 1) * DefaultPageSize)
            .Take(DefaultPageSize)
            .ToListAsync();

        // Today KPIs are also restricted strictly to this tenant and viewer's allowed scope
        var todayPunches = await _context.AttendancePunches
            .IgnoreQueryFilters()
            .Where(p => p.TenantId == ctx.TenantId &&
                        ctx.AllowedUserIds.Contains(p.UserId) &&
                        p.PunchedAtUtc >= todayStartUtc &&
                        p.PunchedAtUtc < todayEndExclusiveUtc)
            .Select(p => new { p.UserId, p.PunchType })
            .ToListAsync();

        var vm = new AttendanceDashboardVm
        {
            TenantName = ctx.TenantName,
            ViewerName = string.IsNullOrWhiteSpace(ctx.CurrentUser.FullName) ? ctx.CurrentUser.Username : ctx.CurrentUser.FullName,
            ViewerRole = ctx.CurrentUser.Role?.Name ?? "Member",
            AccessScope = ctx.ScopeLabel,
            CanFilterEmployees = ctx.CanFilterEmployees,
            FromDate = parsedFromIst.ToString("yyyy-MM-dd"),
            ToDate = parsedToIst.ToString("yyyy-MM-dd"),
            SelectedUserId = effectiveUserId,
            SearchQuery = q?.Trim(),
            TotalPunches = filteredCount,
            TodayCheckIns = todayPunches.Count(x => string.Equals(x.PunchType, "CheckIn", StringComparison.OrdinalIgnoreCase)),
            TodayCheckOuts = todayPunches.Count(x => string.Equals(x.PunchType, "CheckOut", StringComparison.OrdinalIgnoreCase)),
            ActiveEmployeesToday = todayPunches.Select(x => x.UserId).Distinct().Count(),
            PageNumber = safePage,
            PageSize = DefaultPageSize,
            TotalPages = totalPages,
            Employees = ctx.AllowedUsers
                .OrderBy(u => u.FullName)
                .Select(u => new EmployeeOptionVm
                {
                    Id = u.Id,
                    Label = string.IsNullOrWhiteSpace(u.FullName) ? u.Username : $"{u.FullName} (@{u.Username})"
                })
                .ToList(),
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

    [HttpGet]
    public async Task<IActionResult> ExportCsv(
        string? fromDate = null,
        string? toDate = null,
        int? employeeId = null,
        string? q = null)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null)
            return Forbid();

        int? effectiveUserId = ctx.CanFilterEmployees && employeeId.HasValue && ctx.AllowedUserIds.Contains(employeeId.Value)
            ? employeeId.Value
            : (!ctx.CanFilterEmployees ? ctx.CurrentUser.Id : null);

        var scopedUserIds = ResolveScopedUserIds(ctx, effectiveUserId);

        var nowIst = IstTime.ToIst(DateTime.UtcNow);
        var (parsedFromIst, parsedToIst) = NormalizeDateRange(fromDate, toDate, nowIst.Date.AddDays(-6), nowIst.Date);

        var rangeStartUtc = IstTime.IstToUtc(parsedFromIst);
        var rangeEndExclusiveUtc = IstTime.IstToUtc(parsedToIst.AddDays(1));

        var query = _context.AttendancePunches
            .IgnoreQueryFilters()
            .Include(p => p.User)
                .ThenInclude(u => u.Role)
            .Where(p => p.TenantId == ctx.TenantId &&
                        scopedUserIds.Contains(p.UserId) &&
                        p.PunchedAtUtc >= rangeStartUtc &&
                        p.PunchedAtUtc < rangeEndExclusiveUtc);

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(p =>
                p.Username.ToLower().Contains(term) ||
                (p.User != null && p.User.FullName.ToLower().Contains(term)) ||
                (p.LocationAddress != null && p.LocationAddress.ToLower().Contains(term)));
        }

        var rows = await query.OrderByDescending(p => p.PunchedAtUtc).ToListAsync();

        var sb = new StringBuilder();
        sb.AppendLine("EmployeeName,Username,Role,PunchType,PunchedAtIST,Latitude,Longitude,AccuracyMeters,LocationAddress,DeviceInfo");

        foreach (var r in rows)
        {
            var empName = string.IsNullOrWhiteSpace(r.User?.FullName) ? r.Username : r.User!.FullName;
            var roleName = r.User?.Role?.Name ?? "Employee";
            sb.AppendLine(string.Join(",",
                Csv(empName),
                Csv(r.Username),
                Csv(roleName),
                Csv(r.PunchType),
                Csv(IstTime.Format(r.PunchedAtUtc)),
                r.Latitude.ToString(CultureInfo.InvariantCulture),
                r.Longitude.ToString(CultureInfo.InvariantCulture),
                r.AccuracyMeters?.ToString(CultureInfo.InvariantCulture) ?? "",
                Csv(r.LocationAddress ?? ""),
                Csv(r.DeviceInfo ?? "")));
        }

        var fileName = $"Attendance_{parsedFromIst:yyyyMMdd}_{parsedToIst:yyyyMMdd}.csv";
        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", fileName);
    }

    private static string Csv(string value)
    {
        var escaped = value.Replace("\"", "\"\"");
        return $"\"{escaped}\"";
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
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null)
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
            .FirstOrDefaultAsync(p => p.Id == id && p.TenantId == ctx.TenantId);

        if (punch == null)
        {
            TempData["Error"] = "Attendance record not found.";
            return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
        }

        // Strict own/team/all enforcement on edits
        if (!ctx.AllowedUserIds.Contains(punch.UserId))
            return Forbid();

        var newUtc = IstTime.IstToUtc(parsedIst);

        var siblingPunches = await _context.AttendancePunches
            .IgnoreQueryFilters()
            .Where(p => p.TenantId == ctx.TenantId &&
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
                .Where(p => p.PunchedAtUtc <= newUtc)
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
                .Where(p => p.PunchedAtUtc >= newUtc)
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
    public async Task<IActionResult> MonthlyReport(
        string? fromDate = null,
        string? toDate = null,
        int? employeeId = null,
        bool formatJson = false)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null)
            return Forbid();

        int? effectiveUserId = ctx.CanFilterEmployees && employeeId.HasValue && ctx.AllowedUserIds.Contains(employeeId.Value)
            ? employeeId.Value
            : (!ctx.CanFilterEmployees ? ctx.CurrentUser.Id : null);

        var scopedUserIds = ResolveScopedUserIds(ctx, effectiveUserId);
        var targetUsers = ctx.AllowedUsers.Where(u => scopedUserIds.Contains(u.Id)).ToList();

        var nowIst = IstTime.ToIst(DateTime.UtcNow);
        var defaultFromIst = new DateTime(nowIst.Year, nowIst.Month, 1);
        var (parsedFromIst, parsedToIst) = NormalizeDateRange(fromDate, toDate, defaultFromIst, nowIst.Date);

        var rangeStartUtc = IstTime.IstToUtc(parsedFromIst);
        var rangeEndExclusiveUtc = IstTime.IstToUtc(parsedToIst.AddDays(1));

        var punches = await _context.AttendancePunches
            .IgnoreQueryFilters()
            .Where(p => p.TenantId == ctx.TenantId &&
                        scopedUserIds.Contains(p.UserId) &&
                        p.PunchedAtUtc >= rangeStartUtc &&
                        p.PunchedAtUtc < rangeEndExclusiveUtc)
            .OrderBy(p => p.PunchedAtUtc)
            .ToListAsync();

        var summaries = new List<EmployeeMonthlySummaryVm>();
        var dailyMinutesMap = new Dictionary<DateTime, double>();
        var dailyPresentUsersMap = new Dictionary<DateTime, HashSet<int>>();

        for (var d = parsedFromIst; d <= parsedToIst; d = d.AddDays(1))
        {
            dailyMinutesMap[d] = 0;
            dailyPresentUsersMap[d] = new HashSet<int>();
        }

        foreach (var emp in targetUsers.OrderBy(u => u.FullName))
        {
            var istPunches = punches
                .Where(p => p.UserId == emp.Id)
                .OrderBy(p => p.PunchedAtUtc)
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
                    if (dailyMinutesMap.ContainsKey(bucketDate))
                        dailyMinutesMap[bucketDate] += mins;

                    openCheckInUtc = null;
                    openCheckInIstDate = null;
                }
            }

            var lateCount = checkIns.Count(x => x.IstTimeVal.TimeOfDay > LateCutoffIst);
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

        var dailyChart = dailyMinutesMap
            .OrderBy(kv => kv.Key)
            .Select(kv => new DailyChartPointVm
            {
                DateLabel = kv.Key.ToString("dd MMM", CultureInfo.InvariantCulture),
                IsoDate = kv.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                TotalHours = Math.Round(kv.Value / 60.0, 2),
                PresentCount = dailyPresentUsersMap.TryGetValue(kv.Key, out var uSet) ? uSet.Count : 0
            })
            .ToList();

        var grandHours = Math.Round(summaries.Sum(s => s.TotalWorkingHours), 2);
        var grandPresentDays = summaries.Sum(s => s.PresentDays);
        var daySpan = Math.Max(1, (parsedToIst - parsedFromIst).Days + 1);

        var vm = new MonthlyReportVm
        {
            TenantName = ctx.TenantName,
            ViewerName = string.IsNullOrWhiteSpace(ctx.CurrentUser.FullName) ? ctx.CurrentUser.Username : ctx.CurrentUser.FullName,
            ViewerRole = ctx.CurrentUser.Role?.Name ?? "Member",
            AccessScope = ctx.ScopeLabel,
            CanFilterEmployees = ctx.CanFilterEmployees,
            FromDate = parsedFromIst.ToString("yyyy-MM-dd"),
            ToDate = parsedToIst.ToString("yyyy-MM-dd"),
            SelectedUserId = effectiveUserId,
            TotalEmployeesInScope = targetUsers.Count,
            TotalPresentDays = grandPresentDays,
            TotalWorkingHours = grandHours,
            AvgDailyHours = Math.Round(grandHours / daySpan, 2),
            TotalLateCheckIns = summaries.Sum(s => s.LateCheckIns),
            AllowedEmployees = ctx.AllowedUsers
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
        User viewer, List<User> allTenantUsers, int tenantId)
    {
        var sameTenantUsers = allTenantUsers
            .Where(u => u.TenantId == tenantId && u.IsActive)
            .ToList();

        var roleName = (viewer.Role?.Name ?? "").Trim();
        var scope = (viewer.Role?.DataScope ?? "Own").Trim();

        if (string.Equals(roleName, "Admin", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(scope, "All", StringComparison.OrdinalIgnoreCase) ||
            viewer.Role?.Level == 1)
        {
            return (sameTenantUsers, "All", true);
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
                foreach (var u in sameTenantUsers)
                {
                    if (u.ReportsToUserId.HasValue &&
                        allowedIds.Contains(u.ReportsToUserId.Value) &&
                        allowedIds.Add(u.Id))
                    {
                        added = true;
                    }
                }
            } while (added);

            var teamUsers = sameTenantUsers.Where(u => allowedIds.Contains(u.Id)).ToList();
            return (teamUsers, "Team", true);
        }

        var selfOnly = sameTenantUsers.Where(u => u.Id == viewer.Id).ToList();
        return (selfOnly, "Own", false);
    }
}