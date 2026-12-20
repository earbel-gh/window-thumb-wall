using System.IO;

namespace WindowThumbWall;

internal static class PackageExecutableIdentity
{
    internal static bool Matches(string savedPath, string currentPath, string? currentPackageFullName,
        string? currentPackageFamilyName) =>
        Matches(savedPath, currentPath, currentPackageFullName, currentPackageFamilyName,
            NativeMethods.GetPackageFamilyNameFromFullName);

    internal static bool Matches(string savedPath, string currentPath, string? currentPackageFullName,
        string? currentPackageFamilyName, Func<string, string?> familyResolver)
    {
        if (string.IsNullOrEmpty(currentPackageFullName) || string.IsNullOrEmpty(currentPackageFamilyName) ||
            !TryGetSegments(savedPath, out string? savedRoot, out string[] saved) ||
            !TryGetSegments(currentPath, out string? currentRoot, out string[] current) ||
            !string.Equals(savedRoot, currentRoot, StringComparison.OrdinalIgnoreCase) ||
            saved.Length != current.Length)
            return false;

        int packageIndex = -1;
        for (int i = 0; i < current.Length - 1; i++)
        {
            if (!string.Equals(current[i], currentPackageFullName, StringComparison.OrdinalIgnoreCase))
                continue;
            if (packageIndex >= 0)
                return false;
            packageIndex = i;
        }

        if (packageIndex < 0)
            return false;

        for (int i = 0; i < current.Length; i++)
        {
            if (i != packageIndex && !string.Equals(saved[i], current[i], StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return string.Equals(familyResolver(currentPackageFullName), currentPackageFamilyName,
                   StringComparison.OrdinalIgnoreCase) &&
               string.Equals(familyResolver(saved[packageIndex]), currentPackageFamilyName,
                   StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetSegments(string path, out string? root, out string[] segments)
    {
        root = null;
        segments = [];
        if (string.IsNullOrEmpty(path) || path.Contains('/') || path.StartsWith(@"\\?\", StringComparison.Ordinal) ||
            path.StartsWith(@"\\.\", StringComparison.Ordinal) || !Path.IsPathFullyQualified(path))
            return false;

        try
        {
            root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root) ||
                !string.Equals(path, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                return false;

            bool isUnc = root.StartsWith(@"\\", StringComparison.Ordinal);
            if (isUnc)
            {
                string[] rootParts = root[2..].TrimEnd('\\').Split('\\');
                if (rootParts.Length != 2 || rootParts.Any(part => !IsValidSegment(part)))
                    return false;
            }
            else if (root.Length != 3 || !char.IsAsciiLetter(root[0]) || root[1] != ':' || root[2] != '\\')
                return false;

            string tail = path[root.Length..];
            if (isUnc)
            {
                if (!tail.StartsWith('\\'))
                    return false;
                tail = tail[1..];
            }
            segments = tail.Split('\\');
            if (segments.Length < 2)
                return false;

            foreach (string segment in segments)
            {
                if (!IsValidSegment(segment))
                    return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static bool IsValidSegment(string segment) =>
        segment.Length > 0 && !segment.EndsWith(' ') && !segment.EndsWith('.') &&
        segment.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !IsDeviceName(segment);

    private static bool IsDeviceName(string segment)
    {
        string name = segment.Split('.')[0].TrimEnd(' ');
        if (name.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("CONIN$", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase))
            return true;

        return name.Length == 4 &&
               (name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
               (name[3] is >= '1' and <= '9' or '¹' or '²' or '³');
    }
}
