using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;

namespace MultiverseCRM.Services;

public class NumberSequenceService : INumberSequenceService
{
    private readonly AppDbContext _context;

    public NumberSequenceService(AppDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Generates next number like "QTN-2025-0001". Year-based reset.
    /// Thread-safe via unique index; retries on race condition.
    /// </summary>
    public async Task<string> NextAsync(string sequenceType, string prefix, CancellationToken ct = default)
    {
        var year = DateTime.UtcNow.Year;

        for (int attempt = 0; attempt < 5; attempt++)
        {
            var seq = await _context.NumberSequences
                .FirstOrDefaultAsync(s => s.SequenceType == sequenceType && s.Year == year, ct);

            if (seq == null)
            {
                seq = new NumberSequence
                {
                    SequenceType = sequenceType,
                    Year = year,
                    LastNumber = 1,
                    UpdatedAt = DateTime.UtcNow
                };
                _context.NumberSequences.Add(seq);
            }
            else
            {
                seq.LastNumber++;
                seq.UpdatedAt = DateTime.UtcNow;
            }

            try
            {
                await _context.SaveChangesAsync(ct);
                return $"{prefix}-{year}-{seq.LastNumber:D4}";
            }
            catch (DbUpdateException)
            {
                // Race condition — another request inserted same (type, year). Retry.
                _context.Entry(seq).State = EntityState.Detached;
                await Task.Delay(50 * (attempt + 1), ct);
            }
        }

        // Fallback — timestamp-based, practically unique
        return $"{prefix}-{year}-{DateTime.UtcNow.Ticks % 100000:D5}";
    }
}