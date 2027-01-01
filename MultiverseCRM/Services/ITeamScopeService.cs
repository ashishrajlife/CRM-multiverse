namespace MultiverseCRM.Services;

public interface ITeamScopeService
{
    Task<HashSet<int>> GetVisibleUserIdsAsync();
    Task<HashSet<string>> GetVisibleUsernamesAsync();
    bool IsAdmin { get; }
    bool IsManager { get; }
}