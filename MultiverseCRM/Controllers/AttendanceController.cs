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
[ApiController, Authorize(AuthenticationSchemes = "MobileJwt"), Route("api/mobile/attendance")]
public class AttendanceController : Controller
{
    private const int DefaultPageSize = 12;

    private readonly AppDbContext _context;
    private readonly IPunchLocationResolver _locationResolver;

    public AttendanceController(AppDbContext context, IPunchLocationResolver locationResolver)
    {
        _context = context;
        _locationResolver = locationResolver;
    }

    public class AttendanceSessionRowVm
    {
        public string SessionKey { get; set; } = "";
        public int UserId { get; set; }
        public string EmployeeName { get; set; } = "";
        public string Username { get; set; } = "";
        public string RoleName { get; set; } = "";

        public int PunchInId { get; set; }
        public string PunchInTimeIst { get; set; } = "—";
        public string PunchInTimeInput { get; set; } = "";
        public bool IsLateIn { get; set; }

        public int? PunchOutId { get; set; }
        public string PunchOutTimeIst { get; set; } = "Not punched out yet";
        public string PunchOutTimeInput { get; set; } = "";
        public bool IsEarlyOut { get; set; }

        public string DurationText { get; set; } = "Active / Pending Out";
        public string PlaceName { get; set; } = "Location unavailable";
        public string? SelfieUrl { get; set; }
        public string SelfieLabel { get; set; } = "";
    }

    public class AttendanceDashboardVm
    {
        public string TenantName { get; set; } = "";
        public string ViewerName { get; set; } = "";
        public string ViewerRole { get; set; } = "";
        public string AccessScope { get; set; } = "Own";
        public bool CanFilterEmployees { get; set; }
        public bool CanConfigureOfficeTiming { get; set; }

        public string OfficeInTimeInput { get; set; } = "09:30";
        public string OfficeOutTimeInput { get; set; } = "18:30";
        public int GraceMinutes { get; set; } = 15;
        public string OfficeTimingSummary { get; set; } = "09:30 AM – 06:30 PM IST";

        public string FromDate { get; set; } = "";
        public string ToDate { get; set; } = "";
        public int? SelectedUserId { get; set; }
        public string? SearchQuery { get; set; }

        public int TotalSessions { get; set; }
        public int TodayCheckIns { get; set; }
        public int TodayCheckOuts { get; set; }
        public int ActiveEmployeesToday { get; set; }

        public int PageNumber { get; set; } = 1;
        public int PageSize { get; set; } = DefaultPageSize;
        public int TotalPages { get; set; } = 1;

        public List<EmployeeOptionVm> Employees { get; set; } = new();
        public List<AttendanceSessionRowVm> Rows { get; set; } = new();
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
        bool CanFilterEmployees,
        bool CanConfigureOfficeTiming);

   private sealed record EffectiveShiftConfig(
    TimeSpan OfficeInIst,
    TimeSpan OfficeOutTimeIst,
    int GraceMinutes)
    {
        public TimeSpan LateCutoffIst => OfficeInIst.Add(TimeSpan.FromMinutes(Math.Max(0, GraceMinutes)));
    }

    private async Task<ViewerScopeContext?> BuildViewerScopeAsync()
    {
        var tenantIdClaim = User.FindFirstValue("TenantId");
        if (!int.TryParse(tenantIdClaim, out int tenantId) || tenantId <= 0)
            return null;

        var tenantName = User.FindFirstValue("TenantName") ?? "Workspace";

        var tenantUsers = await _context.Users
            .IgnoreQueryFilters()
            .Include(u => u.Role)
            .Where(u => u.TenantId == tenantId && u.IsActive)
            .ToListAsync();

        var currentUser = ResolveCurrentUser(tenantUsers, User);
        if (currentUser == null || currentUser.TenantId != tenantId)
            return null;

        var (allowedUsers, scopeLabel, canFilter, canConfigTiming) =
            GetAllowedUsersForViewer(currentUser, tenantUsers, tenantId);

        if (allowedUsers.Count == 0)
            return null;

        return new ViewerScopeContext(
            tenantId,
            tenantName,
            currentUser,
            allowedUsers,
            allowedUsers.Select(u => u.Id).ToHashSet(),
            scopeLabel,
            canFilter,
            canConfigTiming);
    }

    private const int DefaultOfficeShiftKey = 0;

    private async Task<Dictionary<int, EffectiveShiftConfig>> LoadShiftConfigsAsync(int tenantId)
    {
        var rows = await _context.OfficeShiftSettings
            .IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId && s.IsActive)
            .OrderByDescending(s => s.UpdatedAtUtc)
            .ToListAsync();

        var map = new Dictionary<int, EffectiveShiftConfig>();
        var defaultRow = rows.FirstOrDefault(s => !s.UserId.HasValue);

        map[DefaultOfficeShiftKey] = defaultRow != null
            ? new EffectiveShiftConfig(defaultRow.OfficeInTimeIst, defaultRow.OfficeOutTimeIst, defaultRow.GraceMinutes)
            : new EffectiveShiftConfig(new TimeSpan(9, 30, 0), new TimeSpan(18, 30, 0), 15);

        foreach (var empRow in rows.Where(s => s.UserId.HasValue && s.UserId.Value > 0))
        {
            int uid = empRow.UserId!.Value;
            if (!map.ContainsKey(uid))
                map[uid] = new EffectiveShiftConfig(empRow.OfficeInTimeIst, empRow.OfficeOutTimeIst, empRow.GraceMinutes);
        }

        return map;
    }

    private static EffectiveShiftConfig ResolveShiftForUser(
        Dictionary<int, EffectiveShiftConfig> shiftMap, int userId)
    {
        return shiftMap.TryGetValue(userId, out var userShift)
            ? userShift
            : shiftMap[DefaultOfficeShiftKey];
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

    private static List<AttendanceSessionRowVm> BuildPairedSessions(
        IEnumerable<AttendancePunch> punches,
        Dictionary<int, EffectiveShiftConfig> shiftMap,
        IReadOnlyDictionary<int, string> resolvedPlacesByPunchId)
    {
        var sessions = new List<AttendanceSessionRowVm>();

        var byUser = punches
            .GroupBy(p => p.UserId)
            .ToList();

        foreach (var userGroup in byUser)
        {
            var ordered = userGroup.OrderBy(p => p.PunchedAtUtc).ToList();
            var shift = ResolveShiftForUser(shiftMap, userGroup.Key);
            AttendancePunch? openIn = null;

            foreach (var p in ordered)
            {
                var isIn = string.Equals(p.PunchType, "CheckIn", StringComparison.OrdinalIgnoreCase);
                var isOut = string.Equals(p.PunchType, "CheckOut", StringComparison.OrdinalIgnoreCase);

                if (isIn)
                {
                    if (openIn != null)
                    {
                        sessions.Add(CreateSessionRow(openIn, null, shift, resolvedPlacesByPunchId));
                    }
                    openIn = p;
                }
                else if (isOut)
                {
                    if (openIn != null)
                    {
                        sessions.Add(CreateSessionRow(openIn, p, shift, resolvedPlacesByPunchId));
                        openIn = null;
                    }
                    else
                    {
                        sessions.Add(CreateSessionRow(null, p, shift, resolvedPlacesByPunchId));
                    }
                }
            }

            if (openIn != null)
            {
                sessions.Add(CreateSessionRow(openIn, null, shift, resolvedPlacesByPunchId));
            }
        }

        return sessions
            .OrderByDescending(s =>
            {
                if (!string.IsNullOrWhiteSpace(s.PunchInTimeInput) &&
                    DateTime.TryParse(s.PunchInTimeInput, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dtIn))
                    return dtIn;

                if (!string.IsNullOrWhiteSpace(s.PunchOutTimeInput) &&
                    DateTime.TryParse(s.PunchOutTimeInput, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dtOut))
                    return dtOut;

                return DateTime.MinValue;
            })
            .ToList();
    }

    private static AttendanceSessionRowVm CreateSessionRow(
        AttendancePunch? checkIn,
        AttendancePunch? checkOut,
        EffectiveShiftConfig shift,
        IReadOnlyDictionary<int, string> resolvedPlacesByPunchId)
    {
        var refPunch = checkIn ?? checkOut!;
        var empName = string.IsNullOrWhiteSpace(refPunch.User?.FullName) ? refPunch.Username : refPunch.User!.FullName;
        var roleName = refPunch.User?.Role?.Name ?? "Employee";

        DateTime? inIst = checkIn != null ? IstTime.ToIst(checkIn.PunchedAtUtc) : null;
        DateTime? outIst = checkOut != null ? IstTime.ToIst(checkOut.PunchedAtUtc) : null;

         bool isLateIn = inIst.HasValue && inIst.Value.TimeOfDay > shift.LateCutoffIst;
         bool isEarlyOut = outIst.HasValue && outIst.Value.TimeOfDay < shift.OfficeOutTimeIst;

        string durationText;
        if (checkIn != null && checkOut != null)
        {
            var span = checkOut.PunchedAtUtc - checkIn.PunchedAtUtc;
            if (span.TotalMinutes < 0) span = TimeSpan.Zero;
            var hrs = (int)span.TotalHours;
            var mins = span.Minutes;
            durationText = $"{hrs}h {mins}m";
        }
        else if (checkIn != null)
        {
            durationText = "Working / Pending Out";
        }
        else
        {
            durationText = "Missing Punch In";
        }

        string placeName = "Location unavailable";
        if (checkIn != null && resolvedPlacesByPunchId.TryGetValue(checkIn.Id, out var inPlace) && !string.IsNullOrWhiteSpace(inPlace))
            placeName = inPlace;
        else if (checkOut != null && resolvedPlacesByPunchId.TryGetValue(checkOut.Id, out var outPlace) && !string.IsNullOrWhiteSpace(outPlace))
            placeName = outPlace;

        var selfieUrl = !string.IsNullOrWhiteSpace(checkIn?.SelfieUrl)
            ? checkIn!.SelfieUrl
            : checkOut?.SelfieUrl;

        var selfieSourceType = !string.IsNullOrWhiteSpace(checkIn?.SelfieUrl)
            ? "Punch In Selfie"
            : (!string.IsNullOrWhiteSpace(checkOut?.SelfieUrl) ? "Punch Out Selfie" : "");

        var selfieTimeStr = !string.IsNullOrWhiteSpace(checkIn?.SelfieUrl)
            ? IstTime.Format(checkIn!.PunchedAtUtc)
            : (checkOut != null ? IstTime.Format(checkOut.PunchedAtUtc) : "");

        return new AttendanceSessionRowVm
        {
            SessionKey = $"{checkIn?.Id ?? 0}-{checkOut?.Id ?? 0}",
            UserId = refPunch.UserId,
            EmployeeName = empName,
            Username = refPunch.Username,
            RoleName = roleName,
            PunchInId = checkIn?.Id ?? 0,
            PunchInTimeIst = inIst.HasValue ? IstTime.Format(checkIn!.PunchedAtUtc) : "Missing Punch In",
            PunchInTimeInput = inIst.HasValue ? inIst.Value.ToString("yyyy-MM-ddTHH:mm") : "",
            IsLateIn = isLateIn,
            PunchOutId = checkOut?.Id,
            PunchOutTimeIst = outIst.HasValue ? IstTime.Format(checkOut!.PunchedAtUtc) : "Not punched out yet",
            PunchOutTimeInput = outIst.HasValue ? outIst.Value.ToString("yyyy-MM-ddTHH:mm") : "",
            IsEarlyOut = isEarlyOut,
            DurationText = durationText,
            PlaceName = placeName,
            SelfieUrl = selfieUrl,
            SelfieLabel = string.IsNullOrWhiteSpace(selfieUrl) ? "" : $"{empName} • {selfieSourceType} • {selfieTimeStr}"
        };
    }

    private async Task<Dictionary<int, string>> ResolvePlacesForPunchesAsync(IEnumerable<AttendancePunch> punches)
    {
        var result = new Dictionary<int, string>();
        var list = punches.ToList();

        foreach (var p in list)
        {
            var place = await _locationResolver.ResolvePlaceNameAsync(p.Latitude, p.Longitude, p.LocationAddress);
            if (!string.IsNullOrWhiteSpace(place))
            {
                result[p.Id] = place;
                if (!string.Equals(p.LocationAddress, place, StringComparison.Ordinal))
                {
                    p.LocationAddress = place.Length > 350 ? place[..350] : place;
                }
            }
        }

        if (_context.ChangeTracker.HasChanges())
        {
            await _context.SaveChangesAsync();
        }

        return result;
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
        var shiftMap = await LoadShiftConfigsAsync(ctx.TenantId);
        var activeShift = effectiveUserId.HasValue
            ? ResolveShiftForUser(shiftMap, effectiveUserId.Value)
            : shiftMap[DefaultOfficeShiftKey];

        var nowIst = IstTime.ToIst(DateTime.UtcNow);
        var (parsedFromIst, parsedToIst) = NormalizeDateRange(fromDate, toDate, nowIst.Date.AddDays(-6), nowIst.Date);

        // Fetch slightly wider window (-1 day) so overnight punch-out pairs cleanly with previous day check-in
        var queryStartUtc = IstTime.IstToUtc(parsedFromIst.AddDays(-1));
        var rangeStartUtc = IstTime.IstToUtc(parsedFromIst);
        var rangeEndExclusiveUtc = IstTime.IstToUtc(parsedToIst.AddDays(1));

        var todayStartUtc = IstTime.IstToUtc(nowIst.Date);
        var todayEndExclusiveUtc = IstTime.IstToUtc(nowIst.Date.AddDays(1));

        var punches = await _context.AttendancePunches
            .IgnoreQueryFilters()
            .Include(p => p.User)
                .ThenInclude(u => u.Role)
            .Where(p => p.TenantId == ctx.TenantId &&
                        scopedUserIds.Contains(p.UserId) &&
                        p.PunchedAtUtc >= queryStartUtc &&
                        p.PunchedAtUtc < rangeEndExclusiveUtc)
            .OrderBy(p => p.PunchedAtUtc)
            .ToListAsync();

        var placeLookup = await ResolvePlacesForPunchesAsync(punches);
        var allSessions = BuildPairedSessions(punches, shiftMap, placeLookup);

        var filteredSessions = allSessions.Where(s =>
        {
            var dtCheck = DateTime.TryParse(s.PunchInTimeInput, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dIn)
                ? dIn.Date
                : (DateTime.TryParse(s.PunchOutTimeInput, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dOut) ? dOut.Date : nowIst.Date);

            if (dtCheck < parsedFromIst || dtCheck > parsedToIst)
                return false;

            if (!string.IsNullOrWhiteSpace(q))
            {
                var term = q.Trim();
                var matches = s.EmployeeName.Contains(term, StringComparison.OrdinalIgnoreCase)
                           || s.Username.Contains(term, StringComparison.OrdinalIgnoreCase)
                           || s.PlaceName.Contains(term, StringComparison.OrdinalIgnoreCase);
                if (!matches) return false;
            }

            return true;
        }).ToList();

        var totalSessions = filteredSessions.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalSessions / (double)DefaultPageSize));
        var safePage = Math.Clamp(page, 1, totalPages);
        var pagedRows = filteredSessions
            .Skip((safePage - 1) * DefaultPageSize)
            .Take(DefaultPageSize)
            .ToList();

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
            CanConfigureOfficeTiming = ctx.CanConfigureOfficeTiming,
            OfficeInTimeInput = activeShift.OfficeInIst.ToString(@"hh\:mm"),
            OfficeOutTimeInput = activeShift.OfficeOutTimeIst.ToString(@"hh\:mm"),
            GraceMinutes = activeShift.GraceMinutes,
            OfficeTimingSummary = $"{FormatTime12h(activeShift.OfficeInIst)} – {FormatTime12h(activeShift.OfficeOutTimeIst)} IST (Grace {activeShift.GraceMinutes}m)",
            FromDate = parsedFromIst.ToString("yyyy-MM-dd"),
            ToDate = parsedToIst.ToString("yyyy-MM-dd"),
            SelectedUserId = effectiveUserId,
            SearchQuery = q?.Trim(),
            TotalSessions = totalSessions,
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
            Rows = pagedRows
        };

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveOfficeTiming(
        string officeInTimeIst,
        string officeOutTimeIst,
        int graceMinutes = 15,
        int? shiftTargetUserId = null,
        string? fromDate = null,
        string? toDate = null,
        int? employeeId = null,
        string? q = null,
        int page = 1)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null)
            return Forbid();

        if (!ctx.CanConfigureOfficeTiming)
        {
            TempData["Error"] = "Only Admin or Manager can update office timings.";
            return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
        }

        if (!TimeSpan.TryParseExact(officeInTimeIst, new[] { @"hh\:mm", @"h\:mm" }, CultureInfo.InvariantCulture, out var parsedIn) ||
            !TimeSpan.TryParseExact(officeOutTimeIst, new[] { @"hh\:mm", @"h\:mm" }, CultureInfo.InvariantCulture, out var parsedOut))
        {
            TempData["Error"] = "Please enter valid Office In and Office Out times.";
            return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
        }

        if (parsedOut <= parsedIn)
        {
            TempData["Error"] = "Office Out time must be later than Office In time.";
            return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
        }

        int? targetUser = (shiftTargetUserId.HasValue && shiftTargetUserId.Value > 0 && ctx.AllowedUserIds.Contains(shiftTargetUserId.Value))
            ? shiftTargetUserId.Value
            : null;

        int safeGrace = Math.Clamp(graceMinutes, 0, 120);

        var existing = await _context.OfficeShiftSettings
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.TenantId == ctx.TenantId && s.UserId == targetUser && s.IsActive);

        if (existing == null)
        {
            _context.OfficeShiftSettings.Add(new OfficeShiftSetting
            {
                TenantId = ctx.TenantId,
                UserId = targetUser,
                ShiftName = targetUser.HasValue ? "Custom Employee Timing" : "Default Office Timing",
                OfficeInTimeIst = parsedIn,
                OfficeOutTimeIst = parsedOut,
                GraceMinutes = safeGrace,
                IsActive = true,
                UpdatedAtUtc = DateTime.UtcNow
            });
        }
        else
        {
            existing.OfficeInTimeIst = parsedIn;
            existing.OfficeOutTimeIst = parsedOut;
            existing.GraceMinutes = safeGrace;
            existing.UpdatedAtUtc = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();

        TempData["Success"] = $"Office timing updated to {FormatTime12h(parsedIn)} – {FormatTime12h(parsedOut)} IST (Grace: {safeGrace}m).";
        return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId = targetUser ?? employeeId, q, page });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditSessionTimes(
        int punchInId,
        int? punchOutId,
        string? newPunchInIst,
        string? newPunchOutIst,
        string? fromDate = null,
        string? toDate = null,
        int? employeeId = null,
        string? q = null,
        int page = 1)
    {
        var ctx = await BuildViewerScopeAsync();
        if (ctx == null)
            return Forbid();

        if (!ctx.CanConfigureOfficeTiming)
            return Forbid();

        var nowIst = IstTime.ToIst(DateTime.UtcNow);
        var maxAllowedIst = nowIst.AddMinutes(1);

        DateTime? parsedInIst = null;
        if (!string.IsNullOrWhiteSpace(newPunchInIst))
        {
            if (!DateTime.TryParse(newPunchInIst, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dtIn))
            {
                TempData["Error"] = "Please enter a valid Punch In date & time.";
                return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
            }
            if (dtIn > maxAllowedIst)
            {
                TempData["Error"] = "Punch In time cannot be in the future.";
                return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
            }
            parsedInIst = dtIn;
        }

        DateTime? parsedOutIst = null;
        if (!string.IsNullOrWhiteSpace(newPunchOutIst))
        {
            if (!DateTime.TryParse(newPunchOutIst, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dtOut))
            {
                TempData["Error"] = "Please enter a valid Punch Out date & time.";
                return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
            }
            if (dtOut > maxAllowedIst)
            {
                TempData["Error"] = "Punch Out time cannot be in the future.";
                return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
            }
            parsedOutIst = dtOut;
        }

        if (parsedInIst.HasValue && parsedOutIst.HasValue && parsedOutIst.Value <= parsedInIst.Value)
        {
            TempData["Error"] = "Punch Out time must be later than Punch In time.";
            return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
        }

        AttendancePunch? inPunch = null;
        if (punchInId > 0)
        {
            inPunch = await _context.AttendancePunches
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(p => p.Id == punchInId && p.TenantId == ctx.TenantId);

            if (inPunch == null || !ctx.AllowedUserIds.Contains(inPunch.UserId))
                return Forbid();
        }

        AttendancePunch? outPunch = null;
        if (punchOutId.HasValue && punchOutId.Value > 0)
        {
            outPunch = await _context.AttendancePunches
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(p => p.Id == punchOutId.Value && p.TenantId == ctx.TenantId);

            if (outPunch == null || !ctx.AllowedUserIds.Contains(outPunch.UserId))
                return Forbid();
        }

        var targetUserId = inPunch?.UserId ?? outPunch?.UserId ?? 0;
        if (targetUserId <= 0 || !ctx.AllowedUserIds.Contains(targetUserId))
            return Forbid();

        if (inPunch != null && parsedInIst.HasValue)
        {
            var newInUtc = IstTime.IstToUtc(parsedInIst.Value);
            var effectiveOutUtc = outPunch != null
                ? (parsedOutIst.HasValue ? IstTime.IstToUtc(parsedOutIst.Value) : outPunch.PunchedAtUtc)
                : (DateTime?)null;

            if (effectiveOutUtc.HasValue && newInUtc >= effectiveOutUtc.Value)
            {
                TempData["Error"] = "Punch In cannot be equal to or later than Punch Out.";
                return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
            }

            inPunch.PunchedAtUtc = newInUtc;
        }

        if (outPunch != null && parsedOutIst.HasValue)
        {
            var newOutUtc = IstTime.IstToUtc(parsedOutIst.Value);
            var effectiveInUtc = inPunch?.PunchedAtUtc;

            if (effectiveInUtc.HasValue && newOutUtc <= effectiveInUtc.Value)
            {
                TempData["Error"] = "Punch Out cannot be equal to or earlier than Punch In.";
                return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
            }

            outPunch.PunchedAtUtc = newOutUtc;
        }
        else if (outPunch == null && parsedOutIst.HasValue && inPunch != null)
        {
            var newOutUtc = IstTime.IstToUtc(parsedOutIst.Value);
            if (newOutUtc <= inPunch.PunchedAtUtc)
            {
                TempData["Error"] = "Punch Out cannot be earlier than Punch In.";
                return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
            }

            _context.AttendancePunches.Add(new AttendancePunch
            {
                TenantId = ctx.TenantId,
                UserId = inPunch.UserId,
                CompanySubdomain = inPunch.CompanySubdomain,
                Username = inPunch.Username,
                PunchType = "CheckOut",
                Latitude = inPunch.Latitude,
                Longitude = inPunch.Longitude,
                LocationAddress = inPunch.LocationAddress,
                AccuracyMeters = inPunch.AccuracyMeters,
                DeviceInfo = "Updated via Web Report",
                PunchedAtUtc = newOutUtc
            });
        }

        await _context.SaveChangesAsync();

        TempData["Success"] = "Punch In / Punch Out timing updated successfully.";
        return RedirectToAction(nameof(Index), new { fromDate, toDate, employeeId, q, page });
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
        var shiftMap = await LoadShiftConfigsAsync(ctx.TenantId);

        var nowIst = IstTime.ToIst(DateTime.UtcNow);
        var (parsedFromIst, parsedToIst) = NormalizeDateRange(fromDate, toDate, nowIst.Date.AddDays(-6), nowIst.Date);

        var queryStartUtc = IstTime.IstToUtc(parsedFromIst.AddDays(-1));
        var rangeEndExclusiveUtc = IstTime.IstToUtc(parsedToIst.AddDays(1));

        var punches = await _context.AttendancePunches
            .IgnoreQueryFilters()
            .Include(p => p.User)
                .ThenInclude(u => u.Role)
            .Where(p => p.TenantId == ctx.TenantId &&
                        scopedUserIds.Contains(p.UserId) &&
                        p.PunchedAtUtc >= queryStartUtc &&
                        p.PunchedAtUtc < rangeEndExclusiveUtc)
            .OrderBy(p => p.PunchedAtUtc)
            .ToListAsync();

        var placeLookup = await ResolvePlacesForPunchesAsync(punches);
        var sessions = BuildPairedSessions(punches, shiftMap, placeLookup).Where(s =>
        {
            var dtCheck = DateTime.TryParse(s.PunchInTimeInput, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dIn)
                ? dIn.Date
                : (DateTime.TryParse(s.PunchOutTimeInput, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dOut) ? dOut.Date : nowIst.Date);

            if (dtCheck < parsedFromIst || dtCheck > parsedToIst) return false;
            if (!string.IsNullOrWhiteSpace(q))
            {
                var term = q.Trim();
                return s.EmployeeName.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || s.Username.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || s.PlaceName.Contains(term, StringComparison.OrdinalIgnoreCase);
            }
            return true;
        }).ToList();

        var sb = new StringBuilder();
        sb.AppendLine("EmployeeName,Username,Role,PunchInTimeIST,PunchOutTimeIST,Duration,PlaceName,Status");

        foreach (var s in sessions)
        {
            var status = s.IsLateIn ? "Late In" : (s.IsEarlyOut ? "Early Out" : "Normal");
            sb.AppendLine(string.Join(",",
                Csv(s.EmployeeName),
                Csv(s.Username),
                Csv(s.RoleName),
                Csv(s.PunchInTimeIst),
                Csv(s.PunchOutTimeIst),
                Csv(s.DurationText),
                Csv(s.PlaceName),
                Csv(status)));
        }

        var fileName = $"Attendance_Sessions_{parsedFromIst:yyyyMMdd}_{parsedToIst:yyyyMMdd}.csv";
        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", fileName);
    }

    private static string Csv(string value)
    {
        var escaped = value.Replace("\"", "\"\"");
        return $"\"{escaped}\"";
    }

    private static string FormatTime12h(TimeSpan timeOfDay)
    {
        var dt = DateTime.Today.Add(timeOfDay);
        return dt.ToString("hh:mm tt", CultureInfo.InvariantCulture);
    }

    [HttpGet]
    public async Task<IActionResult> MonthlyReport(
        string? fromDate = null,
        string? toDate = null,
        int? employeeId = null,
        int page = 1,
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
        var shiftMap = await LoadShiftConfigsAsync(ctx.TenantId);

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
            var shift = ResolveShiftForUser(shiftMap, emp.Id);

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

            var lateCount = checkIns.Count(x => x.IstTimeVal.TimeOfDay > shift.LateCutoffIst);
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

        var totalSummaryPages = Math.Max(1, (int)Math.Ceiling(summaries.Count / (double)DefaultPageSize));
        var safeSummaryPage = Math.Clamp(page, 1, totalSummaryPages);
        var pagedSummaries = summaries
            .Skip((safeSummaryPage - 1) * DefaultPageSize)
            .Take(DefaultPageSize)
            .ToList();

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
            Summaries = pagedSummaries,
            DailyChart = dailyChart
        };

        ViewBag.SummaryPageNumber = safeSummaryPage;
        ViewBag.SummaryTotalPages = totalSummaryPages;
        ViewBag.SummaryTotalCount = summaries.Count;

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

    private static (List<User> AllowedUsers, string Scope, bool CanFilter, bool CanConfigureTiming) GetAllowedUsersForViewer(
        User viewer, List<User> allTenantUsers, int tenantId)
    {
        var roleName = (viewer.Role?.Name ?? "").Trim();
        var normalizedRole = roleName.Replace(" ", "", StringComparison.OrdinalIgnoreCase);
        var scope = (viewer.Role?.DataScope ?? "Own").Trim();
        int? roleLevel = viewer.Role?.Level;

        if (string.Equals(normalizedRole, "SuperAdmin", StringComparison.OrdinalIgnoreCase) ||
            (roleLevel.HasValue && roleLevel.Value <= 0))
        {
            return (new List<User>(), "None", false, false);
        }

        var sameTenantUsers = allTenantUsers
            .Where(u => u.TenantId == tenantId && u.IsActive)
            .ToList();

        if (string.Equals(roleName, "Admin", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(scope, "All", StringComparison.OrdinalIgnoreCase) ||
            roleLevel == 1)
        {
            return (sameTenantUsers, "All", true, true);
        }

        if (string.Equals(roleName, "Manager", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(scope, "Team", StringComparison.OrdinalIgnoreCase) ||
            roleLevel == 2)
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
            return (teamUsers, "Team", true, true);
        }

        var selfOnly = sameTenantUsers.Where(u => u.Id == viewer.Id).ToList();
        return (selfOnly, "Own", false, false);
    }
}