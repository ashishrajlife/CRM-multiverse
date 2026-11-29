using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using MultiverseCRM.Data;
using MultiverseCRM.Models;
using MultiverseCRM.Services;

namespace MultiverseCRM.Services;

public class SheetRowTracker : ISheetRowTracker
{
    private readonly AppDbContext _db;
    public SheetRowTracker(AppDbContext db) => _db = db;

    public async Task<bool> IsProcessedAsync(
        string spreadsheetId, int rowNumber, string phone, CancellationToken ct)
    {
        var hash = ComputeHash(spreadsheetId, rowNumber, phone);
        return await _db.SheetRowHashes.AnyAsync(h => h.Hash == hash, ct);
    }

    public async Task MarkProcessedAsync(
        string spreadsheetId, int rowNumber, string phone, CancellationToken ct)
    {
        var hash = ComputeHash(spreadsheetId, rowNumber, phone);
        if (await _db.SheetRowHashes.AnyAsync(h => h.Hash == hash, ct)) return;

        _db.SheetRowHashes.Add(new SheetRowHash
        {
            Hash = hash, SpreadsheetId = spreadsheetId,
            RowNumber = rowNumber, Phone = phone,
            SeenAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync(ct);
    }

    private static string ComputeHash(string sid, int row, string phone)
    {
        var raw = $"{sid}:{row}:{phone}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
    }
}