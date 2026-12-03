using ClosedXML.Excel;
using MultiverseCRM.Models;
using System.Globalization;
using System.Text;

namespace MultiverseCRM.Services;

public sealed class FollowUpImportExportService : IFollowUpImportExportService
{
    private static readonly string[] Columns =
    {
        "Phone", "DueDate", "Remark", "AssignedTo", "Status"
    };

    public byte[] Export(IReadOnlyList<FollowUp> followUps)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("FollowUps");

        for (var c = 0; c < Columns.Length; c++)
        {
            var cell = sheet.Cell(1, c + 1);
            cell.Value = Columns[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#EEF2FF");
            cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        }

        var row = 2;
        foreach (var followUp in followUps)
        {
            sheet.Cell(row, 1).Value = followUp.Lead?.Phone ?? "";
            sheet.Cell(row, 2).Value = followUp.DueDate.Date;
            sheet.Cell(row, 2).Style.DateFormat.Format = "yyyy-mm-dd";
            sheet.Cell(row, 3).Value = followUp.Remark ?? "";
            sheet.Cell(row, 4).Value = followUp.AssignedTo ?? "";
            sheet.Cell(row, 5).Value = followUp.Status ?? FollowUpStatus.Pending;
            row++;
        }

        sheet.Columns().AdjustToContents();
        sheet.SheetView.FreezeRows(1);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    public async Task<FollowUpParseResult> ParseAsync(
        Stream stream, string fileName, CancellationToken ct = default)
    {
        var result = new FollowUpParseResult();
        var isCsv = fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);

        using var workbook = new XLWorkbook();
        IXLWorksheet sheet;

        try
        {
            if (isCsv)
            {
                using var reader = new StreamReader(stream, Encoding.UTF8, true, 1024, leaveOpen: true);
                var lines = new List<string>();
                string? line;
                while ((line = await reader.ReadLineAsync(ct)) != null)
                    lines.Add(line);

                if (lines.Count == 0)
                {
                    result.FileErrors.Add("The file is empty.");
                    return result;
                }

                sheet = workbook.Worksheets.Add("FollowUps");
                for (var r = 0; r < lines.Count; r++)
                {
                    var cells = ParseCsvLine(lines[r]);
                    for (var c = 0; c < cells.Count; c++)
                        sheet.Cell(r + 1, c + 1).Value = cells[c];
                }
            }
            else
            {
                // ClosedXML loads XLSX directly. Copying avoids disposing the caller's stream.
                using var copy = new MemoryStream();
                await stream.CopyToAsync(copy, ct);
                copy.Position = 0;
                using var xlsx = new XLWorkbook(copy);
                sheet = xlsx.Worksheet(1);
                return ParseWorksheet(sheet);
            }
        }
        catch (Exception ex)
        {
            result.FileErrors.Add($"Unable to read the file: {ex.Message}");
            return result;
        }

        return ParseWorksheet(sheet);
    }

    private static FollowUpParseResult ParseWorksheet(IXLWorksheet sheet)
    {
        var result = new FollowUpParseResult();
        var lastColumn = sheet.Row(1).LastCellUsed()?.Address.ColumnNumber ?? 0;
        var headers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (var c = 1; c <= lastColumn; c++)
        {
            var header = sheet.Cell(1, c).GetString().Trim();
            if (!string.IsNullOrWhiteSpace(header))
                headers[header] = c;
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

        for (var r = 2; r <= lastRow; r++)
        {
            var row = new FollowUpImportRow { RowNumber = r };
            string Read(string name) =>
                headers.TryGetValue(name, out var col) ? sheet.Cell(r, col).GetString().Trim() : "";

            row.Phone = CleanPhone(Read("Phone"));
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
                    if (cell.TryGetValue<DateTime>(out var date))
                        row.DueDate = date.Date;
                    else if (DateTime.TryParse(cell.GetString(), CultureInfo.InvariantCulture,
                                 DateTimeStyles.AssumeLocal, out date))
                        row.DueDate = date.Date;
                    else
                        row.Errors.Add("DueDate must be a valid date (yyyy-MM-dd).");
                }
            }

            var status = Read("Status");
            row.Status = string.IsNullOrWhiteSpace(status) ? FollowUpStatus.Pending : status;
            if (!row.Status.Equals(FollowUpStatus.Pending, StringComparison.OrdinalIgnoreCase) &&
                !row.Status.Equals(FollowUpStatus.Done, StringComparison.OrdinalIgnoreCase))
                row.Errors.Add("Status must be Pending or Done.");

            if (!string.IsNullOrWhiteSpace(row.Phone) || !string.IsNullOrWhiteSpace(row.Remark))
                result.Rows.Add(row);
        }

        return result;
    }

    private static string CleanPhone(string value)
    {
        var digits = new string((value ?? "").Where(char.IsDigit).ToArray());
        return digits.Length > 10 ? digits[^10..] : digits;
    }

    private static string? NullIfEmpty(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private static List<string> ParseCsvLine(string line)
    {
        var values = new List<string>();
        var value = new StringBuilder();
        var quoted = false;

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"')
                {
                    value.Append('"');
                    i++;
                }
                else quoted = !quoted;
            }
            else if (ch == ',' && !quoted)
            {
                values.Add(value.ToString());
                value.Clear();
            }
            else value.Append(ch);
        }

        values.Add(value.ToString());
        return values;
    }
}
