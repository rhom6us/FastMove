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
}

internal readonly record struct FileEntry(string RelativePath, long Size);

internal static class FileScanner {
    private const long LargeFileThreshold = 100L * 1024 * 1024;

    public static ScanResult Scan(string sourceRoot, string destinationRoot, CancellationToken ct) {
        var sourceDir = new DirectoryInfo(sourceRoot);
        var files = new List<FileEntry>();
        var directories = new List<string>();
        long totalBytes = 0;
        int largeCount = 0;
        int scanned = 0;

        // Collect directories sorted parent-first (natural enumeration order)
        foreach (var dir in sourceDir.EnumerateDirectories("*", SearchOption.AllDirectories)) {
            ct.ThrowIfCancellationRequested();
            var relativePath = Path.GetRelativePath(sourceRoot, dir.FullName);
            directories.Add(relativePath);
        }

        // Collect files
        foreach (var file in sourceDir.EnumerateFiles("*", SearchOption.AllDirectories)) {
            if (++scanned % 5000 == 0)
                ct.ThrowIfCancellationRequested();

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
            IsSourceUsb = DriveDetection.IsRemovableDrive(sourceRoot)
        };
    }
}
