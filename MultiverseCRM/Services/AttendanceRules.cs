using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;

namespace MultiverseCRM.Services;

public static class AttendanceRules
{
    // Change these to match your HR policy
    public static readonly Dictionary<string, int> YearlyQuota = new() { ["Casual"] = 12, ["Sick"] = 12, ["Earned"] = 15 };
    public const DayOfWeek WeeklyOff = DayOfWeek.Sunday;
    public const double FullDayHours = 8, HalfDayHours = 4;
    public const double MaxGpsAccuracyMeters = 100;
    public const int MaxShiftHours = 20; // an older open punch-in counts as a missed punch-out

    public static (int TenantId, int UserId) Ids(ClaimsPrincipal u)
    {
        int.TryParse(u.FindFirstValue("TenantId"), out var t);
        int.TryParse(u.FindFirstValue(ClaimTypes.NameIdentifier) ?? u.FindFirstValue("UserId"), out var id);
        return (t, id);
    }

    public static double DistanceMeters(double lat1, double lon1, double lat2, double lon2)
    {
        static double Rad(double d) => d * Math.PI / 180;
        var a = Math.Pow(Math.Sin(Rad(lat2 - lat1) / 2), 2) +
                Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Pow(Math.Sin(Rad(lon2 - lon1) / 2), 2);
        return 6371000 * 2 * Math.Asin(Math.Sqrt(Math.Min(1, a)));
    }

    public static async Task<HashSet<DateTime>> HolidaysAsync(AppDbContext db, int tenantId, DateTime from, DateTime to) =>
        (await db.Holidays.Where(h => h.TenantId == tenantId && h.Date >= from && h.Date <= to)
            .Select(h => h.Date).ToListAsync()).ToHashSet();

    public static int WorkingDays(DateTime from, DateTime to, HashSet<DateTime> holidays)
    {
        var days = 0;
        for (var d = from.Date; d <= to.Date; d = d.AddDays(1))
            if (d.DayOfWeek != WeeklyOff && !holidays.Contains(d)) days++;
        return days;
    }

    // Admin: everyone in the tenant. Others: their direct reports. Nobody manages themselves.
    public static async Task<List<int>> ManagedUserIdsAsync(AppDbContext db, int tenantId, int userId)
    {
        var users = await db.Users.IgnoreQueryFilters().Include(u => u.Role)
            .Where(u => u.TenantId == tenantId && u.IsActive).ToListAsync();
        var me = users.FirstOrDefault(u => u.Id == userId);
        if (me == null) return new();
        var admin = IsAdmin(me);
        return users.Where(u => u.Id != userId && (admin || u.ReportsToUserId == userId)).Select(u => u.Id).ToList();
    }

    public static bool IsAdmin(User u) => u.Role?.Name == "Admin" || u.Role?.DataScope == "All" || u.Role?.Level == 1;
}
