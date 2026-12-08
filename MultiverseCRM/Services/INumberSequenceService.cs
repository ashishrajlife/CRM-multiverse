namespace MultiverseCRM.Services;

public interface INumberSequenceService
{
    Task<string> NextAsync(string sequenceType, string prefix, CancellationToken ct = default);
}