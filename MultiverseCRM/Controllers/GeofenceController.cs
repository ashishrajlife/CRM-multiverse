using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;

namespace MultiverseCRM.Controllers;

[Authorize]
public class GeofenceController(AppDbContext db) : Controller
{
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Mark(string name, double latitude, double longitude, int radiusMeters)
    {
        var (t, me) = AttendanceRules.Ids(User);
        var user = await db.Users.IgnoreQueryFilters().Include(u => u.Role).FirstOrDefaultAsync(u => u.Id == me && u.TenantId == t);
        if (user == null || !AttendanceRules.IsAdmin(user)) return Forbid();

        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(name) || latitude is < -90 or > 90 ||
            longitude is < -180 or > 180 || (latitude == 0 && longitude == 0))
            TempData["Error"] = "Enter a name and a valid location.";
        else
        {
            // Same name updates that site; a new name adds another site
            var fence = await db.Geofences.FirstOrDefaultAsync(g => g.TenantId == t && g.Name == name.Trim());
            if (fence == null) db.Geofences.Add(fence = new Geofence { TenantId = t, Name = name.Trim() });
            fence.Latitude = latitude;
            fence.Longitude = longitude;
            fence.RadiusMeters = Math.Clamp(radiusMeters, 30, 1000);
            fence.IsActive = true;
            await db.SaveChangesAsync();
            TempData["Success"] = "Geofence marked.";
        }
        return RedirectToAction("Index", "Attendance");
    }
}
