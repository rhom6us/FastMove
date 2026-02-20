namespace FastMove;

internal sealed class ScanResult {
    public required string SourceRoot { get; init; }
    public required string DestinationRoot { get; init; }
    public required List<FileEntry> Files { get; init; }
    public required List<string> Directories { get; init; }
    public long TotalBytes { get; init; }
    public int FileCount { get; init; }
    public int LargeFileCount { get; init; }
    public bool IsSourceUsb { get; init; }
    public int SkippedCount { get; init; }
    public List<(string Path, string Reason)> SkippedFiles { get; init; } = new();
}

internal readonly record struct FileEntry(string RelativePath, long Size);

internal static class FileScanner {
    private const long LargeFileThreshold = 100L * 1024 * 1024;

    public static ScanResult Scan(string sourceRoot, string destinationRoot, CancellationToken ct)
        => Scan(sourceRoot, destinationRoot, MoveOptions.Default, ct);

    public static ScanResult Scan(string sourceRoot, string destinationRoot, MoveOptions options, CancellationToken ct) {
        var sourceDir = new DirectoryInfo(sourceRoot);
        var files = new List<FileEntry>();
        var directories = new List<string>();
        var skippedFiles = new List<(string Path, string Reason)>();
        long totalBytes = 0;
        int largeCount = 0;
        int scanned = 0;

        // AttributesToSkip defaults to Hidden|System in .NET — set to None so we control filtering manually
        // (we need to record skip reasons for the completion report)
        var enumOptions = new EnumerationOptions {
            RecurseSubdirectories = true,
            IgnoreInaccessible = options.IgnoreInaccessible,
            AttributesToSkip = FileAttributes.None
        };

        // Collect directories sorted parent-first (natural enumeration order)
        foreach (var dir in sourceDir.EnumerateDirectories("*", enumOptions)) {
            ct.ThrowIfCancellationRequested();

            if (ShouldSkip(dir.Attributes, options))
                continue;

            var relativePath = Path.GetRelativePath(sourceRoot, dir.FullName);
            directories.Add(relativePath);
        }

        // Collect files
        foreach (var file in sourceDir.EnumerateFiles("*", enumOptions)) {
            if (++scanned % 5000 == 0)
                ct.ThrowIfCancellationRequested();

            var skipReason = GetSkipReason(file.Attributes, options);
            if (skipReason != null) {
                skippedFiles.Add((Path.GetRelativePath(sourceRoot, file.FullName), skipReason));
                continue;
            }

            var relativePath = Path.GetRelativePath(sourceRoot, file.FullName);
            var size = file.Length;
            files.Add(new FileEntry(relativePath, size));
            totalBytes += size;

            if (size >= LargeFileThreshold)
                largeCount++;
        }

        return new ScanResult {
            SourceRoot = sourceRoot,
            DestinationRoot = destinationRoot,
            Files = files,
            Directories = directories,
            TotalBytes = totalBytes,
            FileCount = files.Count,
            LargeFileCount = largeCount,
            IsSourceUsb = DriveDetection.IsRemovableDrive(sourceRoot),
            SkippedCount = skippedFiles.Count,
            SkippedFiles = skippedFiles
        };
    }

    private static string? GetSkipReason(FileAttributes attrs, MoveOptions options) {
        var matched = attrs & options.AttributesToSkip;
        if (matched == 0)
            return null;
        // Return the name of the first matching attribute bit
        foreach (FileAttributes bit in Enum.GetValues<FileAttributes>()) {
            if (bit != 0 && (matched & bit) == bit)
                return Enum.GetName(bit);
        }
        return matched.ToString();
    }

    private static bool ShouldSkip(FileAttributes attrs, MoveOptions options)
        => (attrs & options.AttributesToSkip) != 0;
}
