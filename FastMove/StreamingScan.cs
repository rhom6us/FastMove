using System.Threading.Channels;

namespace FastMove;

internal sealed class StreamingScan {
    // Set at construction — directories fully populated before files start streaming
    public required string SourceRoot { get; init; }
    public required string DestinationRoot { get; init; }
    public required bool IsSourceUsb { get; init; }
    public required bool IsSourceUsbHdd { get; init; }
    public required bool IsDestUsb { get; init; }
    public required bool IsDestUsbHdd { get; init; }
    public required List<string> Directories { get; init; }
    public required ChannelReader<FileEntry> Files { get; init; }

    // Set after construction (scanner task captures this object via closure)
    public Task Completion { get; internal set; } = Task.CompletedTask;

    // Single-writer state (only the scanner background task writes these)
    private readonly List<(string Path, string Reason)> _skippedFiles = new();
    private int _skippedCount;
    private int _largeFileCount;

    internal void RecordSkipped(string path, string reason) {
        _skippedFiles.Add((path, reason));
        Interlocked.Increment(ref _skippedCount);
    }

    internal void RecordLargeFile() => Interlocked.Increment(ref _largeFileCount);

    public int SkippedCount => Volatile.Read(ref _skippedCount);

    // Build the final ScanResult for CompletionReport — only call after awaiting Completion
    public ScanResult ToScanResult(ProgressTracker tracker) => new() {
        SourceRoot = SourceRoot,
        DestinationRoot = DestinationRoot,
        Files = [],
        Directories = Directories,
        TotalBytes = tracker.TotalBytes,
        FileCount = tracker.TotalFiles,
        LargeFileCount = Volatile.Read(ref _largeFileCount),
        IsSourceUsb = IsSourceUsb,
        IsSourceUsbHdd = IsSourceUsbHdd,
        IsDestUsb = IsDestUsb,
        IsDestUsbHdd = IsDestUsbHdd,
        SkippedCount = SkippedCount,
        SkippedFiles = _skippedFiles
    };
}
