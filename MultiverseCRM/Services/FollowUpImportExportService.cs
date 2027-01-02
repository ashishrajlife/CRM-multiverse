using ClosedXML.Excel;
using MultiverseCRM.Models;
using System.Globalization;
using System.Text;

namespace MultiverseCRM.Services;

public sealed class FollowUpImportExportService : IFollowUpImportExportService
{
    // Hard cap so a huge/malicious file cannot exhaust memory.
    private const int MaxDataRows = 5000;

    // Export header order. Import reads the same headers back.
    private static readonly string[] LeadColumns =
{
    "FullName", "AltPhone", "Email", "City", "Location", "Priority", "LeadStatus",
    "Source", "PrimarySource", "Staff", "SecondaryStaff", "ChannelPartner", "Tags",
    "AdditionalRequirements", "Project", "ListingType", "PropertyType",
    "SpecificPropertyType", "BHK", "Furnished", "LookingFor", "AreaUnit",
    "MinPrice", "MaxPrice", "Price", "MinArea", "MaxArea", "AreaSqft",
    "CustomerType", "CustomerCategory", "BirthDate", "Properties", "Campaign",
    "AdSet", "SiteVisitCompleted"
};

private static readonly string[] Columns = new[] { "Phone" }
    .Concat(LeadColumns)
    .Concat(new[] { "AssignedTo", "DueDate", "Remark", "FollowUpStatus" })
    .ToArray();

private static System.Reflection.PropertyInfo LeadProp(string column) =>
    typeof(Lead).GetProperty(column == "LeadStatus" ? "Status" : column)!;
    // Normalised header (letters/digits, lower-case) -> canonical import column.
    // "Lead Status", "Due", "Lead Name" etc. are export-only and intentionally NOT mapped,
    // so "Lead Status" can never be confused with the follow-up "Status".
    private static readonly Dictionary<string, string> HeaderAliases = new(StringComparer.Ordinal)
    {
        ["phone"] = "Phone",
        ["phonenumber"] = "Phone",
        ["mobile"] = "Phone",
        ["mobilenumber"] = "Phone",

        ["duedate"] = "DueDate",
        ["followupdate"] = "DueDate",

        ["remark"] = "Remark",
        ["remarks"] = "Remark",

        ["assignedto"] = "AssignedTo",

        ["status"] = "Status",
        ["followupstatus"] = "Status"
    };

    private static readonly string[] DateFormats =
    {
        // date + time (12-hour with AM/PM)
        "d-MMM-yyyy h:mm tt", "d MMM yyyy h:mm tt", "d/M/yyyy h:mm tt",
        "d-M-yyyy h:mm tt",   "yyyy-MM-dd h:mm tt", "yyyy/MM/dd h:mm tt",
        // date + time (24-hour)
        "d-MMM-yyyy H:mm", "d MMM yyyy H:mm", "d/M/yyyy H:mm",
        "d-M-yyyy H:mm",   "yyyy-MM-dd H:mm", "yyyy-MM-ddTHH:mm", "yyyy/MM/dd H:mm",
        // sirf date
        "dd-MMM-yyyy", "d-MMM-yyyy", "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy",
        "dd-MM-yyyy", "d-M-yyyy", "dd MMM yyyy", "d MMM yyyy", "yyyy/MM/dd"
    };
    // ───────────────────────── EXPORT ─────────────────────────
    public byte[] Export(IEnumerable<FollowUp> followUps)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("FollowUps");

        for (var c = 0; c < Columns.Length; c++)
            ws.Cell(1, c + 1).SetValue(Columns[c]);

        var header = ws.Range(1, 1, 1, Columns.Length);
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#F1F5F9");

       var r = 2;
foreach (var f in followUps ?? Enumerable.Empty<FollowUp>())
{
    for (var c = 0; c < Columns.Length; c++)
    {
        var name = Columns[c];
        object? v = name switch
        {
            "Phone" => f.Lead?.Phone,
            "AssignedTo" => f.AssignedTo ?? f.Lead?.Staff,
            "DueDate" => f.DueDate,
            "Remark" => f.Remark,
            "FollowUpStatus" => f.Status,
            _ => f.Lead == null ? null : LeadProp(name).GetValue(f.Lead)
        };

        var cell = ws.Cell(r, c + 1);
        switch (v)
        {
            case DateTime d:
                cell.SetValue(d);
                cell.Style.DateFormat.Format =
                    name == "BirthDate" ? "dd-mmm-yyyy" : "dd-mmm-yyyy hh:mm AM/PM";
                break;
            case decimal m: cell.SetValue(m); break;
            case int n: cell.SetValue(n); break;
            case bool b: cell.SetValue(b ? "Yes" : "No"); break;
            default: cell.SetValue(v?.ToString() ?? ""); break;
        }
    }
    r++;
}

        // Size columns from the first rows only (full-sheet autosize is slow on big exports).
        ws.Columns().AdjustToContents(1, Math.Min(r, 200));
        ws.SheetView.FreezeRows(1);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    // ───────────────────────── IMPORT ─────────────────────────
    public async Task<FollowUpParseResult> ParseAsync(
        Stream stream, string fileName, CancellationToken ct = default)
    {
        var result = new FollowUpParseResult();
        var isCsv = fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);

        try
        {
            if (isCsv)
            {
                using var reader = new StreamReader(stream, Encoding.UTF8, true, 1024, leaveOpen: true);
                var text = await reader.ReadToEndAsync(ct);
                var table = ParseCsv(text);

                if (table.Count == 0)
                {
                    result.FileErrors.Add("The file is empty.");
                    return result;
                }

                using var csvBook = new XLWorkbook();
                var csvSheet = csvBook.Worksheets.Add("FollowUps");
                for (var r = 0; r < table.Count; r++)
                {
                    var cells = table[r];
                    for (var c = 0; c < cells.Count; c++)
                    {
                        // SetValue(string) keeps everything as text (no number/date guessing).
                        if (!string.IsNullOrEmpty(cells[c]))
                            csvSheet.Cell(r + 1, c + 1).SetValue(cells[c]);
                    }
                }

                return ParseWorksheet(csvSheet);
            }

            // ClosedXML needs a seekable stream; copy so the caller's stream is untouched.
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy, ct);
            copy.Position = 0;
            using var xlsx = new XLWorkbook(copy);
            return ParseWorksheet(xlsx.Worksheet(1));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            result.FileErrors.Add($"Unable to read the file: {ex.Message}");
            return result;
        }
    }

    private static FollowUpParseResult ParseWorksheet(IXLWorksheet sheet)
    {
        var result = new FollowUpParseResult();
        var lastColumn = sheet.Row(1).LastCellUsed()?.Address.ColumnNumber ?? 0;
        var headers = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var c = 1; c <= lastColumn; c++)
        {
            var raw = sheet.Cell(1, c).GetString().Trim();
            if (string.IsNullOrWhiteSpace(raw)) continue;

            if (HeaderAliases.TryGetValue(NormalizeHeader(raw), out var canonical))
                headers.TryAdd(canonical, c);   // first matching column wins
        }

        if (!headers.ContainsKey("Phone"))
        {
            result.FileErrors.Add("Required column missing: Phone.");
            return result;
        }

        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;
        if (lastRow < 2)
        {
            result.FileErrors.Add("The file has no data rows.");
            return result;
        }

        if (lastRow - 1 > MaxDataRows)
        {
            result.FileErrors.Add($"Too many rows. Maximum {MaxDataRows} rows per file.");
            return result;
        }

        for (var r = 2; r <= lastRow; r++)
        {
            if (sheet.Row(r).IsEmpty()) continue;   // skip fully blank rows

            var row = new FollowUpImportRow { RowNumber = r };

            string Read(string name) =>
                headers.TryGetValue(name, out var col) ? sheet.Cell(r, col).GetString().Trim() : "";

            row.Phone = CleanPhone(ReadPhone(sheet, r, headers));
            row.Remark = NullIfEmpty(Read("Remark"));
            row.AssignedTo = NullIfEmpty(Read("AssignedTo"));

            if (string.IsNullOrWhiteSpace(row.Phone))
                row.Errors.Add("Phone is required.");
            else if (row.Phone.Length != 10)
                row.Errors.Add("Phone must contain 10 digits.");

            if (headers.TryGetValue("DueDate", out var dateCol))
            {
                var cell = sheet.Cell(r, dateCol);
                if (!cell.IsEmpty())
                {
                    if (TryReadDate(cell, out var date))
                        row.DueDate = date;
                    else
                      row.Errors.Add("DueDate must be a valid date and time (e.g. 20-Dec-2026 03:30 PM).");
                }
            }

            var status = Read("Status");
            if (string.IsNullOrWhiteSpace(status))
                row.Status = FollowUpStatus.Pending;
            else if (status.Equals(FollowUpStatus.Pending, StringComparison.OrdinalIgnoreCase))
                row.Status = FollowUpStatus.Pending;
            else if (status.Equals(FollowUpStatus.Done, StringComparison.OrdinalIgnoreCase))
                row.Status = FollowUpStatus.Done;
            else
            {
                row.Status = status;
                row.Errors.Add("Status must be Pending or Done.");
            }

            for (var c = 1; c <= lastColumn; c++)
{
    var header = NormalizeHeader(sheet.Cell(1, c).GetString());
    var name = LeadColumns.FirstOrDefault(x => NormalizeHeader(x) == header);
    var cell = sheet.Cell(r, c);
    var text = cell.GetString().Trim();
    if (name == null || text.Length == 0) continue;   // blank cell kuch overwrite nahi karega

    var type = LeadProp(name).PropertyType;
    type = Nullable.GetUnderlyingType(type) ?? type;
    object? value = null;

    if (type == typeof(string)) value = text;
    else if (type == typeof(DateTime)) { if (TryReadDate(cell, out var d)) value = d; }
    else if (type == typeof(bool))
        value = text.Equals("Yes", StringComparison.OrdinalIgnoreCase) ? true
              : text.Equals("No", StringComparison.OrdinalIgnoreCase) ? false : null;
    else if (decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var num))
        value = type == typeof(int) ? (int)num : num;

    if (value == null) row.Errors.Add($"{name} is not valid.");
    else row.LeadValues[LeadProp(name).Name] = value;
}

            result.Rows.Add(row);
        }

        return result;
    }

    // Excel often stores phones as numbers (can look like 9.19877E+11 when formatted),
    // so read numeric cells as a plain integer string.
    private static string ReadPhone(IXLWorksheet sheet, int row, Dictionary<string, int> headers)
    {
        if (!headers.TryGetValue("Phone", out var col)) return "";
        var cell = sheet.Cell(row, col);
        return cell.DataType == XLDataType.Number
            ? cell.GetDouble().ToString("0", CultureInfo.InvariantCulture)
            : cell.GetString().Trim();
    }

    private static bool TryReadDate(IXLCell cell, out DateTime date)
    {
        date = default;

        try
        {
            switch (cell.DataType)
            {
                case XLDataType.DateTime:
                    date = cell.GetDateTime();
                    return IsSaneDate(date);

                case XLDataType.Number:
                    date = DateTime.FromOADate(cell.GetDouble());
                    return IsSaneDate(date);
            }
        }
        catch
        {
            return false;
        }

        var text = cell.GetString().Trim();
        if (text.Length == 0) return false;

        // Exact day-first formats first, so 05/06/2026 is 5 June (not May 6).
        if (DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out date))
        {
            return IsSaneDate(date);
        }

        if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            date = date.Date;
            return IsSaneDate(date);
        }

        return false;
    }

    private static bool IsSaneDate(DateTime d) => d.Year >= 2000 && d.Year <= 2100;

    private static string NormalizeHeader(string header)
    {
        var sb = new StringBuilder(header.Length);
        foreach (var ch in header)
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }

    private static string CleanPhone(string value)
    {
        var digits = new string((value ?? "").Where(char.IsDigit).ToArray());
        return digits.Length > 10 ? digits[^10..] : digits;
    }

    private static string? NullIfEmpty(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    // Full CSV parser: handles quoted commas, escaped quotes ("") and line breaks inside quotes.
    private static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var value = new StringBuilder();
        var quoted = false;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];

            if (quoted)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        value.Append('"');
                        i++;
                    }
                    else quoted = false;
                }
                else value.Append(ch);
                continue;
            }

            switch (ch)
            {
                case '"':
                    quoted = true;
                    break;
                case ',':
                    row.Add(value.ToString());
                    value.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    row.Add(value.ToString());
                    value.Clear();
                    rows.Add(row);
                    row = new List<string>();
                    break;
                default:
                    value.Append(ch);
                    break;
            }
        }

        if (value.Length > 0 || row.Count > 0)
        {
            row.Add(value.ToString());
            rows.Add(row);
        }

        return rows;
    }
}