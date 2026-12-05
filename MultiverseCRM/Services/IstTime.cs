using System.Globalization;

namespace MultiverseCRM.Services;

public static class IstTime
{
    private static readonly TimeSpan Offset = new(5, 30, 0);

    public static DateTime NowUtcMinute()
    {
        var n = DateTime.UtcNow;
        return new DateTime(n.Ticks - (n.Ticks % TimeSpan.TicksPerMinute), DateTimeKind.Utc);
    }

    public static DateTime ToIst(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Unspecified).Add(Offset);

    public static DateTime? ToIst(DateTime? utc) =>
        utc.HasValue ? ToIst(utc.Value) : null;

    public static DateTime IstToUtc(DateTime ist) =>
        DateTime.SpecifyKind(DateTime.SpecifyKind(ist, DateTimeKind.Unspecified).Subtract(Offset), DateTimeKind.Utc);

    // chosen IST date + start ka same time-of-day => UTC expiry
    public static DateTime ExpiryFromDate(DateTime istDate, DateTime startUtc) =>
        IstToUtc(istDate.Date + ToIst(startUtc).TimeOfDay);

    public static string Format(DateTime? utc) =>
        utc.HasValue
            ? ToIst(utc.Value).ToString("dd MMM yyyy, hh:mm tt", CultureInfo.InvariantCulture) + " IST"
            : "—";
}