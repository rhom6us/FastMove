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

        // Collect directories sorted parent-first (natural enumeration order)
        foreach (var dir in sourceDir.EnumerateDirectories("*", SearchOption.AllDirectories)) {
            ct.ThrowIfCancellationRequested();

            if (ShouldSkip(dir.Attributes, options))
                continue;

            var relativePath = Path.GetRelativePath(sourceRoot, dir.FullName);
            directories.Add(relativePath);
        }

        // Collect files
        foreach (var file in sourceDir.EnumerateFiles("*", SearchOption.AllDirectories)) {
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
        if (options.SkipHiddenFiles && (attrs & FileAttributes.Hidden) != 0)
            return "hidden";
        if (options.SkipSystemFiles && (attrs & FileAttributes.System) != 0)
            return "system";
        return null;
    }

    private static bool ShouldSkip(FileAttributes attrs, MoveOptions options) {
        if (options.SkipHiddenFiles && (attrs & FileAttributes.Hidden) != 0)
            return true;
        if (options.SkipSystemFiles && (attrs & FileAttributes.System) != 0)
            return true;
        return false;
    }
}
