namespace MultiverseCRM.Models;

public class ShiftBreak
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public string Name { get; set; } = "";
    public int Minutes { get; set; }
}