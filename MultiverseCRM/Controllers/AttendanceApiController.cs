using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;

namespace MultiverseCRM.Controllers;

[ApiController, Authorize, Route("api/attendance")]
public class AttendanceApiController(AppDbContext db, IPunchLocationResolver places, IWebHostEnvironment env) : ControllerBase
{
    private static readonly ConcurrentDictionary<int, SemaphoreSlim> Locks = new();

    public class PunchRequest
    {
        public string PunchType { get; set; } = "";   // CheckIn or CheckOut
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public double AccuracyMeters { get; set; }
        public bool IsMocked { get; set; }
        public string? DeviceInfo { get; set; }
        public IFormFile? Selfie { get; set; }
    }

    private IActionResult Fail(string message) => BadRequest(new { success = false, message });

    private Task<AttendancePunch?> LastPunchAsync(int tenantId, int userId) =>
        db.AttendancePunches.IgnoreQueryFilters()
            .Where(p => p.TenantId == tenantId && p.UserId == userId)
            .OrderByDescending(p => p.PunchedAtUtc).FirstOrDefaultAsync();

    private static bool IsOpen(AttendancePunch? p) =>
        p?.PunchType == "CheckIn" && p.PunchedAtUtc > DateTime.UtcNow.AddHours(-AttendanceRules.MaxShiftHours);

    [HttpGet("status")]
    public async Task<IActionResult> Status()
    {
        var (tenantId, userId) = AttendanceRules.Ids(User);
        var last = await LastPunchAsync(tenantId, userId);
        return Ok(new { nextAction = IsOpen(last) ? "CheckOut" : "CheckIn", lastPunchUtc = last?.PunchedAtUtc });
    }

    [HttpPost("punch"), RequestSizeLimit(6_000_000)]
    public async Task<IActionResult> Punch([FromForm] PunchRequest req)
    {
        var (tenantId, userId) = AttendanceRules.Ids(User);
        var user = await db.Users.IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.Id == userId && u.TenantId == tenantId && u.IsActive);
        if (user == null) return Unauthorized();

        if (req.PunchType is not ("CheckIn" or "CheckOut")) return Fail("Invalid punch type.");
        if (req.IsMocked) return Fail("Mock location detected. Turn it off and try again.");
        if (req.Latitude is < -90 or > 90 || req.Longitude is < -180 or > 180 || (req.Latitude == 0 && req.Longitude == 0))
            return Fail("Live location is required.");
        if (req.Selfie is not { Length: > 0 and <= 5_000_000 }) return Fail("A selfie (max 5 MB) is required.");

        // Only JPEG or PNG, checked by file content rather than name
        using var buffer = new MemoryStream();
        await req.Selfie.CopyToAsync(buffer);
        var bytes = buffer.ToArray();
        var ext = bytes.Length > 4 && bytes[0] == 0xFF && bytes[1] == 0xD8 ? ".jpg"
                : bytes.Length > 4 && bytes[0] == 0x89 && bytes[1] == 0x50 ? ".png" : null;
        if (ext == null) return Fail("Selfie must be a JPG or PNG photo.");

        var gate = Locks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(); // stops double taps creating two punches
        try
        {
            var open = IsOpen(await LastPunchAsync(tenantId, userId));
            if (req.PunchType == "CheckIn" && open) return Fail("You are already punched in.");
            if (req.PunchType == "CheckOut" && !open) return Fail("Punch in first.");

            // Geofence applies to punch-in only. Punch-out is allowed from anywhere.
            if (req.PunchType == "CheckIn")
            {
                var today = IstTime.ToIst(DateTime.UtcNow).Date;
                if (await db.LeaveRequests.AnyAsync(l => l.TenantId == tenantId && l.UserId == userId &&
                        l.Status == "Approved" && l.FromDate <= today && l.ToDate >= today))
                    return Fail("You are on approved leave today. Ask your manager to cancel it first.");
                if (req.AccuracyMeters <= 0 || req.AccuracyMeters > AttendanceRules.MaxGpsAccuracyMeters)
                    return Fail("GPS signal is weak. Move to an open area and try again.");

                var fences = await db.Geofences.Where(g => g.TenantId == tenantId && g.IsActive).ToListAsync();
                if (fences.Count == 0) return Fail("No geofence is marked yet. Contact your admin.");
                if (!fences.Any(g => AttendanceRules.DistanceMeters(req.Latitude, req.Longitude, g.Latitude, g.Longitude) <= g.RadiusMeters))
                    return Fail("Go to the appropriate location for punch-in.");
            }

            var dir = Path.Combine(env.ContentRootPath, "App_Data", "selfies", tenantId.ToString());
            Directory.CreateDirectory(dir);
            var file = $"{Guid.NewGuid():N}{ext}";
            await System.IO.File.WriteAllBytesAsync(Path.Combine(dir, file), bytes);

            var address = await places.ResolvePlaceNameAsync((decimal)req.Latitude, (decimal)req.Longitude, null);
            var punch = new AttendancePunch
            {
                TenantId = tenantId,
                UserId = userId,
                CompanySubdomain = User.FindFirst("CompanySubdomain")?.Value ?? "",
                Username = user.Username,
                PunchType = req.PunchType,
                Latitude = (decimal)req.Latitude,
                Longitude = (decimal)req.Longitude,
                AccuracyMeters = req.AccuracyMeters,
                LocationAddress = address?.Length > 350 ? address[..350] : address,
                DeviceInfo = req.DeviceInfo,
                SelfieUrl = $"/api/attendance/selfie/{file}",
                PunchedAtUtc = DateTime.UtcNow // server time, never the phone's
            };
            db.AttendancePunches.Add(punch);
            await db.SaveChangesAsync();
            return Ok(new { success = true, message = req.PunchType == "CheckIn" ? "Punched in." : "Punched out.",
                            punch.PunchedAtUtc, place = address });
        }
        finally { gate.Release(); }
    }

   [HttpGet("~/api/attendance/selfie/{file}"), Authorize(AuthenticationSchemes = "MyCookieAuth,MobileJwt")]
    public async Task<IActionResult> Selfie(string file)
    {
        var (tenantId, userId) = AttendanceRules.Ids(User);
        var url = $"/api/attendance/selfie/{file}";
        var punch = await db.AttendancePunches.IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.SelfieUrl == url);
        if (punch == null) return NotFound();
        if (punch.UserId != userId &&
            !(await AttendanceRules.ManagedUserIdsAsync(db, tenantId, userId)).Contains(punch.UserId)) return Forbid();
        var path = Path.Combine(env.ContentRootPath, "App_Data", "selfies", tenantId.ToString(), Path.GetFileName(file));
        return System.IO.File.Exists(path)
            ? PhysicalFile(path, file.EndsWith(".png") ? "image/png" : "image/jpeg") : NotFound();
    }

    // Day-by-day calendar for the app. DaysInMonth handles leap years.
    [HttpGet("month")]
    public async Task<IActionResult> Month(int year, int month)
    {
        if (year is < 2000 or > 2100 || month is < 1 or > 12) return Fail("Invalid month.");
        var (tenantId, userId) = AttendanceRules.Ids(User);
        var from = new DateTime(year, month, 1);
        var to = new DateTime(year, month, DateTime.DaysInMonth(year, month));
        var startUtc = IstTime.IstToUtc(from);
        var endUtc = IstTime.IstToUtc(to.AddDays(2)); // catches overnight punch-outs
        var punches = await db.AttendancePunches.IgnoreQueryFilters()
            .Where(p => p.TenantId == tenantId && p.UserId == userId && p.PunchedAtUtc >= startUtc && p.PunchedAtUtc < endUtc)
            .OrderBy(p => p.PunchedAtUtc).ToListAsync();
        var holidays = await AttendanceRules.HolidaysAsync(db, tenantId, from, to);
        var leaves = await db.LeaveRequests.Where(l => l.TenantId == tenantId && l.UserId == userId &&
            l.Status == "Approved" && l.FromDate <= to && l.ToDate >= from).ToListAsync();

        var hours = new Dictionary<DateTime, double>();
        AttendancePunch? open = null;
        foreach (var p in punches)
        {
            if (p.PunchType == "CheckIn") { open = p; hours.TryAdd(IstTime.ToIst(p.PunchedAtUtc).Date, 0); }
            else if (open != null)
            {
                var h = (p.PunchedAtUtc - open.PunchedAtUtc).TotalHours;
                if (h <= AttendanceRules.MaxShiftHours) hours[IstTime.ToIst(open.PunchedAtUtc).Date] += h;
                open = null;
            }
        }

        var today = IstTime.ToIst(DateTime.UtcNow).Date;
        var days = Enumerable.Range(0, to.Day).Select(i => from.AddDays(i)).Select(d =>
        {
            var worked = hours.TryGetValue(d, out var h);
            var status = worked && h >= AttendanceRules.FullDayHours ? "Present"
                : worked && h >= AttendanceRules.HalfDayHours ? "Half Day"
                : worked && d == today ? "Working"
                : worked && h == 0 ? "Missed Punch Out"
                : worked ? "Short Hours"
                : holidays.Contains(d) ? "Holiday"
                : d.DayOfWeek == AttendanceRules.WeeklyOff ? "Week Off"
                : leaves.Any(l => l.FromDate <= d && l.ToDate >= d) ? "Leave"
                : d >= today ? "" : "Absent";
            return new { date = d.ToString("yyyy-MM-dd"), status, hours = Math.Round(h, 2) };
        });
        return Ok(days);
    }
}
