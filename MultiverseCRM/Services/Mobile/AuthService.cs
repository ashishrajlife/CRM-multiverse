using System.Net.Http.Json;
using System.Text.Json;
using MultiverseCRM.Mobile.Models;
using MultiverseCRM.Models.Mobile;

namespace MultiverseCRM.Services.Mobile;

public class AuthService
{
    private readonly HttpClient _httpClient;

    public AuthService()
    {
        _httpClient = new HttpClient
        {
            BaseAddress = new Uri("http://localhost:5234")
        };
    }

    public async Task<MobileLoginResponse> LoginAsync(
        MobileLoginRequest request)
    {
        var response = await _httpClient.PostAsJsonAsync(
            "api/mobile/auth/login", request);

        var result = await response.Content.ReadFromJsonAsync
            <MobileLoginResponse>(
                new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

        return result ?? new MobileLoginResponse
        {
            Success = false,
            Message = "Unable to process login response."
        };
    }
}