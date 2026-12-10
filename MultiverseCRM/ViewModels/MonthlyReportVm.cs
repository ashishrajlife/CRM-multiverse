using MultiverseCRM.Controllers;
using MultiverseCRM.Models;
using static MultiverseCRM.Controllers.AttendanceController;

namespace MultiverseCRM.ViewModels;
public class MonthlyReportVm
{
    public string TenantName { get; set; } = "";
    public string ViewerName { get; set; } = "";
    public string ViewerRole { get; set; } = "";
    public string AccessScope { get; set; } = "Own";
    public bool CanFilterEmployees { get; set; }
    public string FromDate { get; set; } = "";
    public string ToDate { get; set; } = "";
    public int? SelectedUserId { get; set; }
    public int TotalEmployeesInScope { get; set; }
    public int TotalPresentDays { get; set; }
    public double TotalWorkingHours { get; set; }
    public double AvgDailyHours { get; set; }
    public int TotalLateCheckIns { get; set; }
    public List<AttendanceController.EmployeeOptionVm> AllowedEmployees { get; set; } = new();
    public List<EmployeeMonthlySummaryVm> Summaries { get; set; } = new();
    public List<DailyChartPointVm> DailyChart { get; set; } = new();
}
