namespace MultiverseCRM.Mobile.Models;

public class MobileLoginResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    public string Token { get; set; } = "";

    public int UserId { get; set; }
    public int TenantId { get; set; }

    public string FullName { get; set; } = "";
    public string Username { get; set; } = "";
    public string Email { get; set; } = "";
    public string Role { get; set; } = "";
}