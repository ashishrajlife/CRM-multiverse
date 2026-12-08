public interface IPlanFeatureService
{
    Task<Dictionary<string, bool>> GetFeaturesAsync();
}