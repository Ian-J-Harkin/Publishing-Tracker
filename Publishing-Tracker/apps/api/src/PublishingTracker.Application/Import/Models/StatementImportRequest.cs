namespace PublishingTracker.Application.Import.Models;

public record StatementImportRequest(
    int UserId,
    int JobId,
    string FilePath,
    string FileName);
