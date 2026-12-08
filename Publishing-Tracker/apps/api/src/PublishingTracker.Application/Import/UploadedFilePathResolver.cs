namespace PublishingTracker.Application.Import;

/// <summary>
/// Validates and resolves an uploaded file's name and path against the two locations an upload
/// can legitimately land in (<c>temp_uploads</c> or the system temp dir), rejecting path
/// traversal and any path outside them. Shared by every import entry point - CSV and statement
/// alike - rather than duplicated per command, since this is the security boundary that stops a
/// crafted <c>FilePath</c> from reading an arbitrary file on disk.
/// </summary>
public static class UploadedFilePathResolver
{
    public static bool TryResolve(int userId, string fileName, string filePath, out string safeFileName, out string resolvedPath, out string? error)
    {
        safeFileName = string.Empty;
        resolvedPath = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(fileName))
        {
            error = "Invalid file name.";
            return false;
        }

        var trimmed = fileName.Trim();
        var candidateSafeFileName = Path.GetFileName(trimmed);
        if (!string.Equals(trimmed, candidateSafeFileName, StringComparison.Ordinal) ||
            trimmed.Contains("..", StringComparison.Ordinal) ||
            trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            trimmed is "." or "..")
        {
            error = "Invalid file name.";
            return false;
        }

        var tempDir = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "temp_uploads"));
        var expectedUploadPath = Path.GetFullPath(Path.Combine(tempDir, $"{userId}_{candidateSafeFileName}"));
        var systemTempDir = Path.GetFullPath(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var expectedSystemTempPath = Path.GetFullPath(Path.Combine(systemTempDir, candidateSafeFileName));
        var candidateResolvedPath = Path.GetFullPath(filePath);

        var isUploadFile = candidateResolvedPath.StartsWith(tempDir + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                           string.Equals(Path.GetDirectoryName(candidateResolvedPath), tempDir, StringComparison.Ordinal) &&
                           string.Equals(candidateResolvedPath, expectedUploadPath, StringComparison.Ordinal);
        var isSystemTempFile = candidateResolvedPath.StartsWith(systemTempDir + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                               string.Equals(Path.GetDirectoryName(candidateResolvedPath), systemTempDir, StringComparison.Ordinal) &&
                               string.Equals(candidateResolvedPath, expectedSystemTempPath, StringComparison.Ordinal);

        if (!isUploadFile && !isSystemTempFile)
        {
            error = "Invalid file path.";
            return false;
        }

        if (!File.Exists(candidateResolvedPath))
        {
            error = "Uploaded file not found. Please upload again.";
            return false;
        }

        safeFileName = candidateSafeFileName;
        resolvedPath = candidateResolvedPath;
        return true;
    }
}
