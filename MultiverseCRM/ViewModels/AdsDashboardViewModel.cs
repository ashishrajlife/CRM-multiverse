using MultiverseCRM.Models;

namespace MultiverseCRM.ViewModels.Ads;

public class AdsDashboardViewModel
{
    public int TotalLeadsFromAds { get; set; }
    public int GoogleFormLeads { get; set; }
    public DateTime? LastGoogleFormSync { get; set; }
    public string? GoogleFormSyncStatus { get; set; }  // "Active", "Error", "Never"

    public List<SourceCard> Sources { get; set; } = new();
}

public class SourceCard
{
    public string Source { get; set; } = "";
    public string Icon { get; set; } = "bi-google";
    public string Color { get; set; } = "#2F5BEA";
    public int TotalLeads { get; set; }
    public int ThisWeekLeads { get; set; }
    public DateTime? LastSyncAt { get; set; }
    public string Status { get; set; } = "Not configured";
    public bool IsEnabled { get; set; }
    public string? ReportUrl { get; set; }
}

public class GoogleSheetReportViewModel
{
    public string Source { get; set; } = "Google Form";
    public int TotalLeads { get; set; }
    public int ThisWeek { get; set; }
    public int ThisMonth { get; set; }
    public DateTime? LastSyncAt { get; set; }
    public string? LastError { get; set; }
    public List<Lead> Leads { get; set; } = new();
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
    public int TotalFiltered { get; set; }
    public string? Search { get; set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalFiltered / (double)PageSize));
}