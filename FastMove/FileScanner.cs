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
    public bool IsSourceUsbHdd { get; init; }
    public bool IsDestUsb { get; init; }
    public bool IsDestUsbHdd { get; init; }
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
            IsSourceUsbHdd = DriveDetection.IsUsbHdd(sourceRoot),
            IsDestUsb = DriveDetection.IsRemovableDrive(destinationRoot),
            IsDestUsbHdd = DriveDetection.IsUsbHdd(destinationRoot),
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

    public static StreamingScan ScanStreaming(
        string sourceRoot, string destinationRoot,
        MoveOptions options, ProgressTracker tracker,
        CancellationToken ct) {
        var sourceDir = new DirectoryInfo(sourceRoot);
        var directories = new List<string>();

        // USB detection for both source and destination
        bool isUsb = DriveDetection.IsRemovableDrive(sourceRoot);
        bool isUsbHdd = isUsb && DriveDetection.IsUsbHdd(sourceRoot);
        bool isDestUsb = DriveDetection.IsRemovableDrive(destinationRoot);
        bool isDestUsbHdd = isDestUsb && DriveDetection.IsUsbHdd(destinationRoot);

        var enumOptions = new EnumerationOptions {
            RecurseSubdirectories = true,
            IgnoreInaccessible = options.IgnoreInaccessible,
            AttributesToSkip = FileAttributes.None
        };

        var channel = System.Threading.Channels.Channel.CreateBounded<FileEntry>(
            new System.Threading.Channels.BoundedChannelOptions(256) {
                SingleWriter = true,
                SingleReader = false,
                FullMode = System.Threading.Channels.BoundedChannelFullMode.Wait
            });

        var result = new StreamingScan {
            SourceRoot = sourceRoot,
            DestinationRoot = destinationRoot,
            IsSourceUsb = isUsb,
            IsSourceUsbHdd = isUsbHdd,
            IsDestUsb = isDestUsb,
            IsDestUsbHdd = isDestUsbHdd,
            Directories = directories,
            Files = channel.Reader
        };

        // Single background pass: directories + files via EnumerateFileSystemInfos
        // Directories are created at the destination as discovered, guaranteeing
        // parent dirs exist before child files arrive at the mover.
        result.Completion = Task.Run(async () => {
            try {
                Directory.CreateDirectory(destinationRoot);
                int scanned = 0;

                foreach (var entry in sourceDir.EnumerateFileSystemInfos("*", enumOptions)) {
                    if (++scanned % 5000 == 0)
                        ct.ThrowIfCancellationRequested();

                    if (entry is DirectoryInfo dir) {
                        if (!ShouldSkip(dir.Attributes, options)) {
                            var relPath = Path.GetRelativePath(sourceRoot, dir.FullName);
                            directories.Add(relPath);
                            Directory.CreateDirectory(Path.Combine(destinationRoot, relPath));
                        }
                        continue;
                    }

                    if (entry is FileInfo file) {
                        var skipReason = GetSkipReason(file.Attributes, options);
                        if (skipReason != null) {
                            result.RecordSkipped(
                                Path.GetRelativePath(sourceRoot, file.FullName), skipReason);
                            continue;
                        }

                        var size = file.Length;
                        var fileEntry = new FileEntry(Path.GetRelativePath(sourceRoot, file.FullName), size);

                        // Update tracker totals BEFORE writing so they're always >= bytes-copied
                        tracker.AddTotalBytes(size);
                        tracker.IncrementTotalFiles();
                        if (size >= LargeFileThreshold)
                            result.RecordLargeFile();

                        await channel.Writer.WriteAsync(fileEntry, ct);
                    }
                }
                channel.Writer.Complete();
            } catch (Exception ex) {
                channel.Writer.TryComplete(ex);
                throw;
            }
        }, ct);

        return result;
    }
}
