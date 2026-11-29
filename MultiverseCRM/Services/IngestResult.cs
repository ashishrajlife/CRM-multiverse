namespace MultiverseCRM.Services;

public record IngestResult(bool Created, int? LeadId, string? Reason);