using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;

namespace MultiverseCRM.Controllers;

[Authorize, AutoValidateAntiforgeryToken]
public class LeaveController(AppDbContext db) : Controller
{
    public async Task<IActionResult> Index()
    {
        var (t, me) = AttendanceRules.Ids(User);
        var team = await AttendanceRules.ManagedUserIdsAsync(db, t, me);
        var year = IstTime.ToIst(DateTime.UtcNow).Year;
        var mine = await db.LeaveRequests.Where(l => l.TenantId == t && l.UserId == me)
            .OrderByDescending(l => l.FromDate).ToListAsync();
        ViewBag.Balance = AttendanceRules.YearlyQuota.ToDictionary(q => q.Key,
            q => q.Value - mine.Where(l => l.LeaveType == q.Key && l.Status == "Approved" && l.FromDate.Year == year).Sum(l => l.Days));
        ViewBag.Team = await db.LeaveRequests
            .Where(l => l.TenantId == t && team.Contains(l.UserId) && l.Status != "Rejected" && l.ToDate >= DateTime.Today)
            .OrderBy(l => l.FromDate).ToListAsync();
        ViewBag.Names = await db.Users.IgnoreQueryFilters().Where(u => u.TenantId == t)
            .ToDictionaryAsync(u => u.Id, u => u.Username);
        ViewBag.Holidays = await db.Holidays.Where(h => h.TenantId == t && h.Date.Year >= year).OrderBy(h => h.Date).ToListAsync();
        var user = await db.Users.IgnoreQueryFilters().Include(u => u.Role).FirstAsync(u => u.Id == me && u.TenantId == t);
        ViewBag.IsAdmin = AttendanceRules.IsAdmin(user);
        return View(mine);
    }

    [HttpPost]
    public async Task<IActionResult> Apply(string leaveType, DateTime fromDate, DateTime toDate, string? reason)
    {
        var (t, me) = AttendanceRules.Ids(User);
        if (!AttendanceRules.YearlyQuota.TryGetValue(leaveType ?? "", out var quota) ||
            fromDate == default || toDate < fromDate || fromDate.Year != toDate.Year)
            return Back("Choose a valid type and dates within one calendar year.");
        if (await db.LeaveRequests.AnyAsync(l => l.TenantId == t && l.UserId == me && l.Status != "Rejected" &&
                l.FromDate <= toDate && l.ToDate >= fromDate))
            return Back("These dates overlap an existing request.");
        var days = AttendanceRules.WorkingDays(fromDate, toDate,
            await AttendanceRules.HolidaysAsync(db, t, fromDate, toDate));
        var used = await db.LeaveRequests.Where(l => l.TenantId == t && l.UserId == me && l.LeaveType == leaveType &&
            l.Status != "Rejected" && l.FromDate.Year == fromDate.Year).SumAsync(l => l.Days);
        if (days == 0 || used + days > quota) return Back("No working days selected, or not enough leave balance.");
        db.LeaveRequests.Add(new LeaveRequest { TenantId = t, UserId = me, LeaveType = leaveType!,
            FromDate = fromDate.Date, ToDate = toDate.Date, Days = days, Reason = reason ?? "" });
        await db.SaveChangesAsync();
        return Back($"Leave requested for {days} day(s).");
    }

    // approve = false also cancels an already approved leave
    [HttpPost]
    public async Task<IActionResult> Decide(int id, bool approve)
    {
        var (t, me) = AttendanceRules.Ids(User);
        var leave = await db.LeaveRequests.FirstOrDefaultAsync(l => l.Id == id && l.TenantId == t);
        if (leave == null || !(await AttendanceRules.ManagedUserIdsAsync(db, t, me)).Contains(leave.UserId)) return Forbid();
        leave.Status = approve ? "Approved" : "Rejected";
        leave.DecidedByUserId = me;
        await db.SaveChangesAsync();
        return Back($"Leave {leave.Status.ToLower()}.");
    }

    [HttpPost]
    public async Task<IActionResult> AddHoliday(DateTime date, string name)
    {
        var (t, me) = AttendanceRules.Ids(User);
        var user = await db.Users.IgnoreQueryFilters().Include(u => u.Role).FirstAsync(u => u.Id == me && u.TenantId == t);
        if (!AttendanceRules.IsAdmin(user)) return Forbid();
        if (date == default || string.IsNullOrWhiteSpace(name)) return Back("Enter a date and name.");
        if (!await db.Holidays.AnyAsync(h => h.TenantId == t && h.Date == date.Date))
            db.Holidays.Add(new Holiday { TenantId = t, Date = date.Date, Name = name.Trim() });
        await db.SaveChangesAsync();
        return Back("Holiday saved.");
    }

    private IActionResult Back(string message)
    {
        TempData["Message"] = message;
        return RedirectToAction(nameof(Index));
    }
}
