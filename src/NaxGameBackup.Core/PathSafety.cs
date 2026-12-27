using System.Text;

namespace NaxGameBackup.Core;

public static class PathSafety
{
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        var expanded = ExpandPortableTokenPath(path.Trim());
        var full = Path.GetFullPath(expanded);
        var root = Path.GetPathRoot(full);
        if (!string.IsNullOrEmpty(root) && string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            return full;

        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public static string ToPortableTokenPath(string absolutePath)
    {
        if (string.IsNullOrWhiteSpace(absolutePath))
            return string.Empty;

        var normalized = NormalizePath(absolutePath);
        var localAppData = NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        var appData = NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        var documents = NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        var userProfile = NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        var replacements = new (string Prefix, string Token)[]
        {
            (localAppData, "%LOCALAPPDATA%"),
            (appData, "%APPDATA%"),
            (documents, "%DOCUMENTS%"),
            (userProfile, "%USERPROFILE%")
        };

        foreach (var (prefix, token) in replacements)
        {
            if (string.IsNullOrEmpty(prefix))
                continue;

            if (string.Equals(normalized, prefix, StringComparison.OrdinalIgnoreCase))
                return token;

            if (normalized.StartsWith(prefix + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return token + normalized[prefix.Length..];
        }

        return normalized;
    }

    public static string ExpandPortableTokenPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        var result = path;
        if (result.StartsWith("%DOCUMENTS%", StringComparison.OrdinalIgnoreCase))
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            result = docs + result["%DOCUMENTS%".Length..];
        }

        return Environment.ExpandEnvironmentVariables(result);
    }

    public static string SanitizeFolderName(string name, string fallback = "Game")
    {
        if (string.IsNullOrWhiteSpace(name))
            return fallback;

        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name.Trim())
        {
            if (Array.IndexOf(invalid, ch) >= 0 || ch < 32)
                sb.Append('_');
            else
                sb.Append(ch);
        }

        var cleaned = sb.ToString().Trim().TrimEnd('.', ' ');
        while (cleaned.Contains("..", StringComparison.Ordinal))
            cleaned = cleaned.Replace("..", "_", StringComparison.Ordinal);

        if (string.IsNullOrWhiteSpace(cleaned) || ReservedNames.Contains(cleaned))
            return fallback;

        return cleaned.Length > 96 ? cleaned[..96].TrimEnd('.', ' ') : cleaned;
    }

    public static bool IsSubPathOf(string candidatePath, string rootPath)
    {
        if (string.IsNullOrWhiteSpace(candidatePath) || string.IsNullOrWhiteSpace(rootPath))
            return false;

        var candidate = NormalizePath(candidatePath);
        var root = NormalizePath(rootPath);

        if (string.Equals(candidate, root, StringComparison.OrdinalIgnoreCase))
            return true;

        var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;

        return candidate.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsOverlapping(string pathA, string pathB)
    {
        if (string.IsNullOrWhiteSpace(pathA) || string.IsNullOrWhiteSpace(pathB))
            return false;

        return IsSubPathOf(pathA, pathB) || IsSubPathOf(pathB, pathA);
    }

    public static string EnsurePathWithinRoot(string candidatePath, string rootPath)
    {
        var fullCandidate = NormalizePath(candidatePath);
        var fullRoot = NormalizePath(rootPath);

        if (!IsSubPathOf(fullCandidate, fullRoot))
            throw new InvalidOperationException($"Path '{candidatePath}' escapes root '{rootPath}'.");

        return fullCandidate;
    }

    public static string CombineSafeRelative(string rootPath, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            throw new InvalidOperationException("Relative path cannot be empty.");

        if (Path.IsPathRooted(relativePath))
            throw new InvalidOperationException($"Relative path '{relativePath}' must not be rooted.");

        var segments = relativePath.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var segment in segments)
        {
            if (segment == "." || segment == "..")
                throw new InvalidOperationException($"Relative path '{relativePath}' contains traversal segment '{segment}'.");
        }

        var combined = Path.Combine(rootPath, Path.Combine(segments));
        return EnsurePathWithinRoot(combined, rootPath);
    }

    public static bool IsReparsePoint(FileSystemInfo info)
    {
        return (info.Attributes & FileAttributes.ReparsePoint) != 0;
    }
}
