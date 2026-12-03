using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Models;

namespace MultiverseCRM.Data;

public static class FollowUpExtensions
{
    /// <summary>
    /// Creates the lead's Pending follow-up, or updates it if one already exists
    /// (a lead can have only one Pending follow-up at a time).
    /// Does NOT call SaveChanges - the caller saves.
    /// </summary>
    public static async Task<FollowUp> UpsertPendingFollowUpAsync(
        this AppDbContext ctx,
        Lead lead,
        DateTime dueDate,
        string? remark,
        string? by,
        CancellationToken ct = default)
    {
        FollowUp? pending = null;

        if (lead.Id != 0)
        {
            pending = await ctx.FollowUps.FirstOrDefaultAsync(
                f => f.LeadId == lead.Id && f.Status == FollowUpStatus.Pending, ct);
        }

        if (pending == null)
        {
            pending = new FollowUp
            {
                Lead = lead,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = by
            };
            ctx.FollowUps.Add(pending);
        }

        pending.DueDate = dueDate.Date;
        pending.Remark = remark;
        pending.AssignedTo = lead.Staff;
        pending.Status = FollowUpStatus.Pending;
        pending.CompletedAt = null;
        pending.UpdatedAt = DateTime.UtcNow;

        return pending;
    }
}