using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Middleware;
using MultiverseCRM.Models;
using MultiverseCRM.Services;

namespace MultiverseCRM.Controllers;

[Authorize, RequireModule("Attendance"), AutoValidateAntiforgeryToken]
public class AttendancePunchController(AppDbContext db, IWebHostEnvironment env) : Controller
{
    private static readonly SemaphoreSlim Gate = new(1, 1); // blocks double punch (single server)

    public record PunchDto(string Type, double Latitude, double Longitude, double Accuracy, string? Selfie);

    [HttpGet]
    public async Task<IActionResult> Today()
    {
        var (t, me) = AttendanceRules.Ids(User);
        var now = DateTime.UtcNow;
        var today = IstTime.ToIst(now).Date;
        var (open, todays, missed) = await StateAsync(t, me);

        var shifts = await db.OfficeShiftSettings.IgnoreQueryFilters()
            .Where(s => s.TenantId == t && s.IsActive && (s.UserId == me || s.UserId == null)).ToListAsync();
        var shift = shifts.OrderByDescending(s => s.UserId).ThenByDescending(s => s.UpdatedAtUtc).FirstOrDefault()
            ?? new OfficeShiftSetting();
        var breaks = await db.ShiftBreaks.IgnoreQueryFilters().Where(b => b.TenantId == t)
            .Select(b => new { b.Id, b.Name, b.Minutes }).ToListAsync();
        var breakMin = breaks.Sum(b => b.Minutes);
        var required = Math.Max(0, (shift.OfficeOutTimeIst - shift.OfficeInTimeIst).TotalMinutes - breakMin);

        var checkIn = open ?? todays.FirstOrDefault(p => p.PunchType == "CheckIn");
        var checkOut = open == null ? todays.LastOrDefault(p => p.PunchType == "CheckOut") : null;
        double worked = 0;
        if (checkIn != null)
        {
            worked = ((checkOut?.PunchedAtUtc ?? now) - checkIn.PunchedAtUtc).TotalMinutes;
            if (worked > AttendanceRules.HalfDayHours * 60) worked -= breakMin;
        }

        string status;
        if (checkIn != null)
            status = checkOut == null ? "Present (working)"
                : worked >= required ? "Present (full day)"
                : worked >= required / 2 ? "Half day" : "Short hours";
        else if (await OnLeaveAsync(t, me, today)) status = "On leave";
        else if ((await AttendanceRules.HolidaysAsync(db, t, today, today)).Count > 0) status = "Holiday";
        else if (today.DayOfWeek == AttendanceRules.WeeklyOff) status = "Weekly off";
        else status = "Absent (not marked yet)";

        var user = await db.Users.IgnoreQueryFilters().Include(u => u.Role).FirstAsync(u => u.Id == me && u.TenantId == t);
        object? Show(AttendancePunch? p) => p == null ? null : new
        {
            time = IstTime.Format(p.PunchedAtUtc), place = p.LocationAddress, lat = p.Latitude, lng = p.Longitude
        };
        return Json(new
        {
            status, missed,
            next = open != null ? "out" : checkIn == null ? "in" : "done",
            checkIn = Show(checkIn), checkOut = Show(checkOut),
            worked = (int)Math.Max(0, worked), required = (int)required,
            breaks, isAdmin = AttendanceRules.IsAdmin(user)
        });
    }

    [HttpPost]
    public async Task<IActionResult> Punch([FromBody] PunchDto dto)
    {
        var (t, me) = AttendanceRules.Ids(User);
        if (!Request.Headers.UserAgent.ToString().Contains("MultiverseApp"))
            return Fail("Punch is allowed only from the mobile app.");
        if (dto.Latitude is < -90 or > 90 || dto.Longitude is < -180 or > 180 || dto.Accuracy <= 0)
            return Fail("Location is required.");
        if (dto.Accuracy > AttendanceRules.MaxGpsAccuracyMeters)
            return Fail($"GPS is weak ({dto.Accuracy:0} m). Go near a window or outside and retry.");

        var fences = await db.Geofences.IgnoreQueryFilters().Where(g => g.TenantId == t && g.IsActive).ToListAsync();
        if (fences.Count == 0) return Fail("Office geofence is not set. Contact admin.");
        var near = fences.Select(g => new { g, d = AttendanceRules.DistanceMeters(dto.Latitude, dto.Longitude, g.Latitude, g.Longitude) })
            .OrderBy(x => x.d - x.g.RadiusMeters).First();
        if (near.d > near.g.RadiusMeters)
            return Fail($"Outside geofence: {near.d:0} m from {near.g.Name} (allowed {near.g.RadiusMeters} m).");

        await Gate.WaitAsync();
        try
        {
            var (open, todays, _) = await StateAsync(t, me);
            var isIn = dto.Type == "in";
            byte[]? photo = null;
            if (isIn)
            {
                if (open != null) return Fail("You are already punched in.");
                if (todays.Any(p => p.PunchType == "CheckIn")) return Fail("Attendance is already marked for today.");
                if (await OnLeaveAsync(t, me, IstTime.ToIst(DateTime.UtcNow).Date))
                    return Fail("You have approved leave today. Cancel it first.");
                try { photo = Convert.FromBase64String(dto.Selfie ?? ""); } catch (FormatException) { }
                if (photo is not { Length: > 1000 and < 3_000_000 } || photo[0] != 0xFF || photo[1] != 0xD8)
                    return Fail("Selfie is required for punch in.");
            }
            else if (open == null) return Fail("No open punch in found.");

            string? url = null;
            if (photo != null)
            {
                var dir = Path.Combine(env.WebRootPath, "uploads", "attendance", t.ToString());
                Directory.CreateDirectory(dir);
                var file = $"{Guid.NewGuid():N}.jpg";
                await System.IO.File.WriteAllBytesAsync(Path.Combine(dir, file), photo);
                url = $"/uploads/attendance/{t}/{file}";
            }

            var emp = await db.Users.IgnoreQueryFilters().Include(u => u.Tenant).FirstAsync(u => u.Id == me && u.TenantId == t);
            db.AttendancePunches.Add(new AttendancePunch
            {
                TenantId = t, UserId = me, Username = emp.Username, CompanySubdomain = emp.Tenant.Subdomain,
                PunchType = isIn ? "CheckIn" : "CheckOut",
                Latitude = Math.Round((decimal)dto.Latitude, 6), Longitude = Math.Round((decimal)dto.Longitude, 6),
                AccuracyMeters = dto.Accuracy, SelfieUrl = url, DeviceInfo = "Mobile app",
                LocationAddress = $"{near.g.Name} (Inside, {near.d:0} m)"
            });
            await db.SaveChangesAsync();
            return Json(new { ok = true, message = isIn ? "Punched in." : "Punched out." });
        }
        finally { Gate.Release(); }
    }

    [HttpPost]
    public async Task<IActionResult> Break(int id, string? name, int minutes)
    {
        var (t, me) = AttendanceRules.Ids(User);
        var user = await db.Users.IgnoreQueryFilters().Include(u => u.Role).FirstAsync(u => u.Id == me && u.TenantId == t);
        if (!AttendanceRules.IsAdmin(user)) return Forbid();

        if (id > 0) // remove
            await db.ShiftBreaks.IgnoreQueryFilters().Where(b => b.Id == id && b.TenantId == t).ExecuteDeleteAsync();
        else
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 50 || minutes is < 5 or > 180)
                return Fail("Enter a break name and 5 to 180 minutes.");
            db.ShiftBreaks.Add(new ShiftBreak { TenantId = t, Name = name.Trim(), Minutes = minutes });
            await db.SaveChangesAsync();
        }
        return Json(new { ok = true, message = "Breaks updated." });
    }

    private async Task<(AttendancePunch? Open, List<AttendancePunch> Todays, bool Missed)> StateAsync(int t, int me)
    {
        var now = DateTime.UtcNow;
        var start = IstTime.IstToUtc(IstTime.ToIst(now).Date);
        var mine = db.AttendancePunches.IgnoreQueryFilters().Where(p => p.TenantId == t && p.UserId == me);
        var last = await mine.OrderByDescending(p => p.PunchedAtUtc).FirstOrDefaultAsync();
        var todays = await mine.Where(p => p.PunchedAtUtc >= start).OrderBy(p => p.PunchedAtUtc).ToListAsync();
        var isOpen = last?.PunchType == "CheckIn";
        var stale = isOpen && (now - last!.PunchedAtUtc).TotalHours > AttendanceRules.MaxShiftHours;
        return (isOpen && !stale ? last : null, todays, stale);
    }

    private Task<bool> OnLeaveAsync(int t, int me, DateTime day) =>
        db.LeaveRequests.IgnoreQueryFilters().AnyAsync(l => l.TenantId == t && l.UserId == me &&
            l.Status == "Approved" && l.FromDate <= day && l.ToDate >= day);

    private IActionResult Fail(string message) => Json(new { ok = false, message });
}