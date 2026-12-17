namespace MultiverseCRM.Services;

public interface IPunchLocationResolver
{
    Task<string?> ResolvePlaceNameAsync(decimal latitude, decimal longitude, string? existingAddress, CancellationToken ct = default);
}