namespace FastMove;

internal sealed class ProgressTracker {
    private readonly long _totalBytes;
    private readonly int _totalFiles;
    private long _bytesCopied;
    private int _filesCopied;
    private long _currentFileBytes;
    private long _currentFileSize;
    private volatile string _currentFileName = "";

    public ProgressTracker(long totalBytes, int totalFiles) {
        _totalBytes = totalBytes;
        _totalFiles = totalFiles;
    }

    public void AddBytes(long delta) {
        Interlocked.Add(ref _bytesCopied, delta);
    }

    public void SetCurrentFileProgress(long bytesTransferred) {
        Interlocked.Exchange(ref _currentFileBytes, bytesTransferred);
    }

    public void ReportFileComplete() {
        Interlocked.Increment(ref _filesCopied);
        Interlocked.Exchange(ref _currentFileBytes, 0);
    }

    public void SetCurrentFile(string fileName, long fileSize) {
        _currentFileName = fileName;
        Interlocked.Exchange(ref _currentFileSize, fileSize);
        Interlocked.Exchange(ref _currentFileBytes, 0);
    }

    public long BytesCopied => Interlocked.Read(ref _bytesCopied);
    public int FilesCopied => Interlocked.CompareExchange(ref _filesCopied, 0, 0);
    public long TotalBytes => _totalBytes;
    public int TotalFiles => _totalFiles;
    public string CurrentFileName => _currentFileName;
    public long CurrentFileSize => Interlocked.Read(ref _currentFileSize);
    public long CurrentFileBytes => Interlocked.Read(ref _currentFileBytes);
}
