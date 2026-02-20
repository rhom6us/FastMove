namespace FastMove.Tests;

public class ProgressTrackerTests {
    [Fact]
    public void InitialState_IsZero() {
        var tracker = new ProgressTracker(1000, 10);

        Assert.Equal(0, tracker.BytesCopied);
        Assert.Equal(0, tracker.FilesCopied);
        Assert.Equal(1000, tracker.TotalBytes);
        Assert.Equal(10, tracker.TotalFiles);
        Assert.Equal("", tracker.CurrentFileName);
        Assert.Equal(0, tracker.CurrentFileSize);
        Assert.Equal(0, tracker.CurrentFileBytes);
    }

    [Fact]
    public void AddBytes_AccumulatesCorrectly() {
        var tracker = new ProgressTracker(1000, 5);

        tracker.AddBytes(100);
        tracker.AddBytes(250);
        tracker.AddBytes(50);

        Assert.Equal(400, tracker.BytesCopied);
    }

    [Fact]
    public void ReportFileComplete_IncrementsFileCount() {
        var tracker = new ProgressTracker(1000, 5);

        tracker.ReportFileComplete();
        tracker.ReportFileComplete();
        tracker.ReportFileComplete();

        Assert.Equal(3, tracker.FilesCopied);
    }

    [Fact]
    public void ReportFileComplete_ResetsCurrentFileBytes() {
        var tracker = new ProgressTracker(1000, 5);

        tracker.SetCurrentFileProgress(500);
        Assert.Equal(500, tracker.CurrentFileBytes);

        tracker.ReportFileComplete();
        Assert.Equal(0, tracker.CurrentFileBytes);
    }

    [Fact]
    public void SetCurrentFile_UpdatesAllFields() {
        var tracker = new ProgressTracker(1000, 5);

        tracker.SetCurrentFile("test.bin", 2048);

        Assert.Equal("test.bin", tracker.CurrentFileName);
        Assert.Equal(2048, tracker.CurrentFileSize);
        Assert.Equal(0, tracker.CurrentFileBytes);
    }

    [Fact]
    public void SetCurrentFile_ResetsPreviousFileProgress() {
        var tracker = new ProgressTracker(1000, 5);

        tracker.SetCurrentFile("file1.bin", 500);
        tracker.SetCurrentFileProgress(300);
        Assert.Equal(300, tracker.CurrentFileBytes);

        tracker.SetCurrentFile("file2.bin", 800);
        Assert.Equal(0, tracker.CurrentFileBytes);
    }

    [Fact]
    public async Task ConcurrentAddBytes_IsThreadSafe() {
        var tracker = new ProgressTracker(1_000_000, 100);
        const int threads = 10;
        const int incrementsPerThread = 1000;
        const long bytesPerIncrement = 100;

        var tasks = Enumerable.Range(0, threads).Select(_ =>
            Task.Run(() => {
                for (int i = 0; i < incrementsPerThread; i++)
                    tracker.AddBytes(bytesPerIncrement);
            })).ToArray();

        await Task.WhenAll(tasks);

        Assert.Equal(threads * incrementsPerThread * bytesPerIncrement, tracker.BytesCopied);
    }

    [Fact]
    public async Task ConcurrentReportFileComplete_IsThreadSafe() {
        var tracker = new ProgressTracker(1_000_000, 1000);
        const int threads = 10;
        const int completionsPerThread = 100;

        var tasks = Enumerable.Range(0, threads).Select(_ =>
            Task.Run(() => {
                for (int i = 0; i < completionsPerThread; i++)
                    tracker.ReportFileComplete();
            })).ToArray();

        await Task.WhenAll(tasks);

        Assert.Equal(threads * completionsPerThread, tracker.FilesCopied);
    }
}
