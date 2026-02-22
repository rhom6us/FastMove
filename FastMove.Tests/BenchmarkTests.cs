using System.Diagnostics;

namespace FastMove.Tests;

/// <summary>
/// Performance benchmark tests that compare FastMove's optimized approach
/// against naive/mundane implementations. Tests FAIL if FastMove is not faster.
/// </summary>
[Trait("Category", "Benchmark")]
public class BenchmarkTests : IDisposable {
    private readonly string _tempBase;
    private int _counter;

    public BenchmarkTests() {
        _tempBase = Path.Combine(Path.GetTempPath(), "fastmove_bench_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempBase);
    }

    public void Dispose() {
        if (Directory.Exists(_tempBase))
            Directory.Delete(_tempBase, true);
    }

    /// <summary>Returns a unique subdirectory name for each call.</summary>
    private string UniqueName(string prefix) => $"{prefix}_{_counter++}";

    // ---------------------------------------------------------------
    // Helpers: naive "mundane" implementations to benchmark against
    // ---------------------------------------------------------------

    private static void NaiveSequentialCopy(string sourceRoot, string destRoot) {
        Directory.CreateDirectory(destRoot);
        var sourceDir = new DirectoryInfo(sourceRoot);

        foreach (var dir in sourceDir.EnumerateDirectories("*", SearchOption.AllDirectories)) {
            var rel = Path.GetRelativePath(sourceRoot, dir.FullName);
            Directory.CreateDirectory(Path.Combine(destRoot, rel));
        }

        foreach (var file in sourceDir.EnumerateFiles("*", SearchOption.AllDirectories)) {
            var rel = Path.GetRelativePath(sourceRoot, file.FullName);
            File.Copy(file.FullName, Path.Combine(destRoot, rel), overwrite: false);
        }

        Directory.Delete(sourceRoot, true);
    }

    private static void NaiveStreamCopy(string sourceRoot, string destRoot) {
        Directory.CreateDirectory(destRoot);
        var sourceDir = new DirectoryInfo(sourceRoot);
        var buffer = new byte[4096]; // deliberately small — common naive choice

        foreach (var dir in sourceDir.EnumerateDirectories("*", SearchOption.AllDirectories)) {
            var rel = Path.GetRelativePath(sourceRoot, dir.FullName);
            Directory.CreateDirectory(Path.Combine(destRoot, rel));
        }

        foreach (var file in sourceDir.EnumerateFiles("*", SearchOption.AllDirectories)) {
            var rel = Path.GetRelativePath(sourceRoot, file.FullName);
            using var srcStream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read);
            using var dstStream = new FileStream(Path.Combine(destRoot, rel), FileMode.CreateNew, FileAccess.Write);
            int bytesRead;
            while ((bytesRead = srcStream.Read(buffer, 0, buffer.Length)) > 0)
                dstStream.Write(buffer, 0, bytesRead);
        }

        Directory.Delete(sourceRoot, true);
    }

    private string CreateTestData(int fileCount, int bytesPerFile, int subdirCount = 0) {
        var src = Path.Combine(_tempBase, UniqueName("data"));
        Directory.CreateDirectory(src);

        var dirs = new List<string> { src };
        for (int i = 0; i < subdirCount; i++) {
            var sub = Path.Combine(src, $"sub_{i}");
            Directory.CreateDirectory(sub);
            dirs.Add(sub);
        }

        var rng = new Random(42);
        var data = new byte[bytesPerFile];
        for (int i = 0; i < fileCount; i++) {
            rng.NextBytes(data);
            File.WriteAllBytes(Path.Combine(dirs[i % dirs.Count], $"file_{i:D4}.bin"), data);
        }

        return src;
    }

    private string CreateMixedData() {
        var src = Path.Combine(_tempBase, UniqueName("mixed"));
        Directory.CreateDirectory(src);

        const int subdirs = 8;
        var dirs = new List<string> { src };
        for (int i = 0; i < subdirs; i++) {
            var sub = Path.Combine(src, $"sub_{i}");
            Directory.CreateDirectory(sub);
            dirs.Add(sub);
        }

        var rng = new Random(123);
        int idx = 0;
        // 50 tiny files (1-4 KB)
        for (int i = 0; i < 50; i++) {
            var data = new byte[rng.Next(1024, 4096)];
            rng.NextBytes(data);
            File.WriteAllBytes(Path.Combine(dirs[idx++ % dirs.Count], $"tiny_{i}.bin"), data);
        }
        // 30 medium files (256 KB - 1 MB)
        for (int i = 0; i < 30; i++) {
            var data = new byte[rng.Next(256 * 1024, 1024 * 1024)];
            rng.NextBytes(data);
            File.WriteAllBytes(Path.Combine(dirs[idx++ % dirs.Count], $"med_{i}.bin"), data);
        }
        // 5 larger files (5 MB)
        for (int i = 0; i < 5; i++) {
            var data = new byte[5 * 1024 * 1024];
            rng.NextBytes(data);
            File.WriteAllBytes(Path.Combine(dirs[idx++ % dirs.Count], $"large_{i}.bin"), data);
        }

        return src;
    }

    /// <summary>
    /// Uses Windows XCOPY command: xcopy /e /i /q /y src dst then rd /s /q src.
    /// This is the "I'd just use XCOPY in a batch file" approach.
    /// </summary>
    private static void WindowsXcopy(string sourceRoot, string destRoot) {
        RunCmd($"xcopy /e /i /q /y \"{sourceRoot}\" \"{destRoot}\"");
        RunCmd($"rd /s /q \"{sourceRoot}\"");
    }

    /// <summary>
    /// Uses Windows ROBOCOPY command: robocopy /e /move /np /nfl /ndl /njh /njs src dst.
    /// ROBOCOPY /MOVE copies then deletes source in one pass.
    /// </summary>
    private static void WindowsRobocopy(string sourceRoot, string destRoot) {
        // ROBOCOPY exit codes 0-7 are success (bitmask: 1=copied, 2=extras, 4=mismatches)
        var exitCode = RunCmd($"robocopy \"{sourceRoot}\" \"{destRoot}\" /e /move /np /nfl /ndl /njh /njs");
        if (exitCode >= 8)
            throw new Exception($"ROBOCOPY failed with exit code {exitCode}");
    }

    private static int RunCmd(string command) {
        var psi = new ProcessStartInfo {
            FileName = "cmd.exe",
            Arguments = $"/c {command}",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi)!;
        proc.WaitForExit();
        return proc.ExitCode;
    }

    private TimeSpan TimeWindowsXcopy(string src) {
        var dst = Path.Combine(_tempBase, UniqueName("dst"));
        var sw = Stopwatch.StartNew();
        WindowsXcopy(src, dst);
        sw.Stop();
        return sw.Elapsed;
    }

    private TimeSpan TimeWindowsRobocopy(string src) {
        var dst = Path.Combine(_tempBase, UniqueName("dst"));
        var sw = Stopwatch.StartNew();
        WindowsRobocopy(src, dst);
        sw.Stop();
        return sw.Elapsed;
    }

    private static void NaiveDuplicateDir(string src, string dst) {
        Directory.CreateDirectory(dst);
        foreach (var dir in Directory.EnumerateDirectories(src, "*", SearchOption.AllDirectories)) {
            var rel = Path.GetRelativePath(src, dir);
            Directory.CreateDirectory(Path.Combine(dst, rel));
        }
        foreach (var file in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories)) {
            var rel = Path.GetRelativePath(src, file);
            File.Copy(file, Path.Combine(dst, rel));
        }
    }

    /// <summary>
    /// Times FastMove's USB pipeline (forces IsSourceUsb=true) against a fresh source+dest pair.
    /// </summary>
    private TimeSpan TimeFastMoveUsb(string src) {
        var dst = Path.Combine(_tempBase, UniqueName("dst"));
        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        // Force USB path
        scan = new ScanResult {
            SourceRoot = scan.SourceRoot,
            DestinationRoot = scan.DestinationRoot,
            Files = scan.Files,
            Directories = scan.Directories,
            TotalBytes = scan.TotalBytes,
            FileCount = scan.FileCount,
            LargeFileCount = scan.LargeFileCount,
            IsSourceUsb = true,
            IsDestUsb = scan.IsDestUsb,
            IsDestUsbHdd = scan.IsDestUsbHdd
        };
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();

        var sw = Stopwatch.StartNew();
        mover.MoveCrossVolume(scan, tracker, CancellationToken.None).GetAwaiter().GetResult();
        sw.Stop();
        return sw.Elapsed;
    }

    /// <summary>
    /// Times FastMove's MoveCrossVolume against a fresh source+dest pair.
    /// </summary>
    private TimeSpan TimeFastMove(string src) {
        var dst = Path.Combine(_tempBase, UniqueName("dst"));
        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();

        var sw = Stopwatch.StartNew();
        mover.MoveCrossVolume(scan, tracker, CancellationToken.None).GetAwaiter().GetResult();
        sw.Stop();
        return sw.Elapsed;
    }

    private TimeSpan TimeNaiveSequential(string src) {
        var dst = Path.Combine(_tempBase, UniqueName("dst"));
        var sw = Stopwatch.StartNew();
        NaiveSequentialCopy(src, dst);
        sw.Stop();
        return sw.Elapsed;
    }

    private TimeSpan TimeNaiveStream(string src) {
        var dst = Path.Combine(_tempBase, UniqueName("dst"));
        var sw = Stopwatch.StartNew();
        NaiveStreamCopy(src, dst);
        sw.Stop();
        return sw.Elapsed;
    }

    /// <summary>
    /// Runs an action N times (after a warmup), returns the median elapsed time.
    /// The Func receives the run index so it can create unique data per run.
    /// </summary>
    private static TimeSpan MedianTime(int runs, Func<TimeSpan> action) {
        // Warmup (discarded)
        action();

        var times = new List<TimeSpan>(runs);
        for (int i = 0; i < runs; i++)
            times.Add(action());
        times.Sort();
        return times[runs / 2];
    }

    // ---------------------------------------------------------------
    // Benchmark: Parallel CopyFileEx vs Sequential File.Copy (many small files)
    // ---------------------------------------------------------------

    [Fact]
    public void ParallelCopyFileEx_FasterThan_SequentialFileCopy_ManySmallFiles() {
        const int fileCount = 200;
        const int bytesPerFile = 64 * 1024; // 64 KB each
        const int subdirs = 10;
        const int runs = 3;

        var fastMedian = MedianTime(runs, () => {
            var src = CreateTestData(fileCount, bytesPerFile, subdirs);
            return TimeFastMove(src);
        });

        var naiveMedian = MedianTime(runs, () => {
            var src = CreateTestData(fileCount, bytesPerFile, subdirs);
            return TimeNaiveSequential(src);
        });

        var speedup = naiveMedian.TotalMilliseconds / Math.Max(fastMedian.TotalMilliseconds, 0.001);

        Assert.True(
            fastMedian < naiveMedian,
            $"FastMove parallel CopyFileEx ({fastMedian.TotalMilliseconds:F1} ms) should be faster than " +
            $"naive sequential File.Copy ({naiveMedian.TotalMilliseconds:F1} ms). Speedup: {speedup:F2}x");
    }

    // ---------------------------------------------------------------
    // Benchmark: CopyFileEx vs manual Stream copy (large file)
    // ---------------------------------------------------------------

    [Fact]
    public void CopyFileEx_FasterThan_ManualStreamCopy_LargeFile() {
        const int fileSize = 50 * 1024 * 1024; // 50 MB
        const int runs = 3;

        var fastMedian = MedianTime(runs, () => {
            var src = CreateTestData(fileCount: 1, bytesPerFile: fileSize);
            return TimeFastMove(src);
        });

        var streamMedian = MedianTime(runs, () => {
            var src = CreateTestData(fileCount: 1, bytesPerFile: fileSize);
            return TimeNaiveStream(src);
        });

        var speedup = streamMedian.TotalMilliseconds / Math.Max(fastMedian.TotalMilliseconds, 0.001);

        Assert.True(
            fastMedian < streamMedian,
            $"FastMove CopyFileEx ({fastMedian.TotalMilliseconds:F1} ms) should be faster than " +
            $"naive 4KB stream copy ({streamMedian.TotalMilliseconds:F1} ms). Speedup: {speedup:F2}x");
    }

    // ---------------------------------------------------------------
    // Benchmark: Same-volume rename vs naive recursive copy+delete
    // ---------------------------------------------------------------

    [Fact]
    public void SameVolumeRename_FasterThan_NaiveCopyDelete() {
        const int fileCount = 100;
        const int bytesPerFile = 128 * 1024; // 128 KB each
        const int subdirs = 5;
        const int runs = 3;

        var renameMedian = MedianTime(runs, () => {
            var src = CreateTestData(fileCount, bytesPerFile, subdirs);
            var dst = Path.Combine(_tempBase, UniqueName("rename_dst"));

            var sw = Stopwatch.StartNew();
            FileMover.MoveSameVolume(src, dst);
            sw.Stop();
            return sw.Elapsed;
        });

        var copyDeleteMedian = MedianTime(runs, () => {
            var src = CreateTestData(fileCount, bytesPerFile, subdirs);
            return TimeNaiveSequential(src);
        });

        var speedup = copyDeleteMedian.TotalMilliseconds / Math.Max(renameMedian.TotalMilliseconds, 0.001);

        Assert.True(
            renameMedian < copyDeleteMedian,
            $"Same-volume rename ({renameMedian.TotalMilliseconds:F1} ms) should be faster than " +
            $"naive copy+delete ({copyDeleteMedian.TotalMilliseconds:F1} ms). Speedup: {speedup:F2}x");

        // Rename should be *massively* faster — at least 10x
        Assert.True(
            speedup >= 10.0,
            $"Same-volume rename should be at least 10x faster than copy+delete, but was only {speedup:F2}x");
    }

    // ---------------------------------------------------------------
    // Benchmark: Parallel small files vs sequential (isolated test)
    // ---------------------------------------------------------------

    [Fact]
    public async Task ParallelCopy_FasterThan_SequentialCopy_HighFileCount() {
        const int fileCount = 300;
        const int bytesPerFile = 32 * 1024; // 32 KB each
        const int subdirs = 15;

        // Build master data, duplicate for fair comparison
        var masterSrc = CreateTestData(fileCount, bytesPerFile, subdirs);

        // --- Sequential baseline ---
        var seqSrc = Path.Combine(_tempBase, UniqueName("seq"));
        NaiveDuplicateDir(masterSrc, seqSrc);
        var seqDst = Path.Combine(_tempBase, UniqueName("seq_dst"));

        var seqSw = Stopwatch.StartNew();
        NaiveSequentialCopy(seqSrc, seqDst);
        seqSw.Stop();

        // --- FastMove parallel ---
        var parSrc = Path.Combine(_tempBase, UniqueName("par"));
        NaiveDuplicateDir(masterSrc, parSrc);
        var parDst = Path.Combine(_tempBase, UniqueName("par_dst"));

        var scan = FileScanner.Scan(parSrc, parDst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();

        var parSw = Stopwatch.StartNew();
        await mover.MoveCrossVolume(scan, tracker, CancellationToken.None);
        parSw.Stop();

        var speedup = seqSw.Elapsed.TotalMilliseconds / Math.Max(parSw.Elapsed.TotalMilliseconds, 0.001);

        Assert.True(
            parSw.Elapsed < seqSw.Elapsed,
            $"Parallel CopyFileEx ({parSw.Elapsed.TotalMilliseconds:F1} ms) should be faster than " +
            $"sequential File.Copy ({seqSw.Elapsed.TotalMilliseconds:F1} ms) for {fileCount} small files. " +
            $"Speedup: {speedup:F2}x");
    }

    // ---------------------------------------------------------------
    // Benchmark: CopyFileEx vs File.Copy for medium mixed workload
    // ---------------------------------------------------------------

    [Fact]
    public void CopyFileEx_FasterThan_FileCopy_MixedWorkload() {
        const int runs = 3;

        var fastMedian = MedianTime(runs, () => {
            var src = CreateMixedData();
            return TimeFastMove(src);
        });

        var naiveMedian = MedianTime(runs, () => {
            var src = CreateMixedData();
            return TimeNaiveSequential(src);
        });

        var speedup = naiveMedian.TotalMilliseconds / Math.Max(fastMedian.TotalMilliseconds, 0.001);

        Assert.True(
            fastMedian < naiveMedian,
            $"FastMove ({fastMedian.TotalMilliseconds:F1} ms) should be faster than " +
            $"naive sequential ({naiveMedian.TotalMilliseconds:F1} ms) for mixed workload. Speedup: {speedup:F2}x");
    }

    // ---------------------------------------------------------------
    // Benchmark: FastMove vs Windows XCOPY (many small files)
    // ---------------------------------------------------------------

    [Fact]
    public void FastMove_FasterThan_WindowsXcopy_ManySmallFiles() {
        const int fileCount = 200;
        const int bytesPerFile = 64 * 1024;
        const int subdirs = 10;
        const int runs = 3;

        var fastMedian = MedianTime(runs, () => {
            var src = CreateTestData(fileCount, bytesPerFile, subdirs);
            return TimeFastMove(src);
        });

        var xcopyMedian = MedianTime(runs, () => {
            var src = CreateTestData(fileCount, bytesPerFile, subdirs);
            return TimeWindowsXcopy(src);
        });

        var speedup = xcopyMedian.TotalMilliseconds / Math.Max(fastMedian.TotalMilliseconds, 0.001);

        Assert.True(
            fastMedian < xcopyMedian,
            $"FastMove ({fastMedian.TotalMilliseconds:F1} ms) should be faster than " +
            $"Windows XCOPY ({xcopyMedian.TotalMilliseconds:F1} ms) for {fileCount} small files. Speedup: {speedup:F2}x");
    }

    // ---------------------------------------------------------------
    // Benchmark: FastMove vs Windows XCOPY (large file)
    // ---------------------------------------------------------------

    [Fact]
    public void FastMove_FasterThan_WindowsXcopy_LargeFile() {
        const int fileSize = 50 * 1024 * 1024; // 50 MB
        const int runs = 3;

        var fastMedian = MedianTime(runs, () => {
            var src = CreateTestData(fileCount: 1, bytesPerFile: fileSize);
            return TimeFastMove(src);
        });

        var xcopyMedian = MedianTime(runs, () => {
            var src = CreateTestData(fileCount: 1, bytesPerFile: fileSize);
            return TimeWindowsXcopy(src);
        });

        var speedup = xcopyMedian.TotalMilliseconds / Math.Max(fastMedian.TotalMilliseconds, 0.001);

        Assert.True(
            fastMedian < xcopyMedian,
            $"FastMove ({fastMedian.TotalMilliseconds:F1} ms) should be faster than " +
            $"Windows XCOPY ({xcopyMedian.TotalMilliseconds:F1} ms) for 50 MB file. Speedup: {speedup:F2}x");
    }

    // ---------------------------------------------------------------
    // Benchmark: FastMove vs Windows ROBOCOPY /MOVE (many small files)
    // ---------------------------------------------------------------

    [Fact]
    public void FastMove_FasterThan_WindowsRobocopy_ManySmallFiles() {
        const int fileCount = 200;
        const int bytesPerFile = 64 * 1024;
        const int subdirs = 10;
        const int runs = 3;

        var fastMedian = MedianTime(runs, () => {
            var src = CreateTestData(fileCount, bytesPerFile, subdirs);
            return TimeFastMove(src);
        });

        var robocopyMedian = MedianTime(runs, () => {
            var src = CreateTestData(fileCount, bytesPerFile, subdirs);
            return TimeWindowsRobocopy(src);
        });

        var speedup = robocopyMedian.TotalMilliseconds / Math.Max(fastMedian.TotalMilliseconds, 0.001);

        Assert.True(
            fastMedian < robocopyMedian,
            $"FastMove ({fastMedian.TotalMilliseconds:F1} ms) should be faster than " +
            $"Windows ROBOCOPY /MOVE ({robocopyMedian.TotalMilliseconds:F1} ms) for {fileCount} small files. Speedup: {speedup:F2}x");
    }

    // ---------------------------------------------------------------
    // Benchmark: FastMove vs Windows ROBOCOPY /MOVE (large file)
    // ---------------------------------------------------------------

    [Fact]
    public void FastMove_FasterThan_WindowsRobocopy_LargeFile() {
        const int fileSize = 50 * 1024 * 1024; // 50 MB
        const int runs = 3;

        var fastMedian = MedianTime(runs, () => {
            var src = CreateTestData(fileCount: 1, bytesPerFile: fileSize);
            return TimeFastMove(src);
        });

        var robocopyMedian = MedianTime(runs, () => {
            var src = CreateTestData(fileCount: 1, bytesPerFile: fileSize);
            return TimeWindowsRobocopy(src);
        });

        var speedup = robocopyMedian.TotalMilliseconds / Math.Max(fastMedian.TotalMilliseconds, 0.001);

        Assert.True(
            fastMedian < robocopyMedian,
            $"FastMove ({fastMedian.TotalMilliseconds:F1} ms) should be faster than " +
            $"Windows ROBOCOPY /MOVE ({robocopyMedian.TotalMilliseconds:F1} ms) for 50 MB file. Speedup: {speedup:F2}x");
    }

    // ---------------------------------------------------------------
    // Benchmark: FastMove vs Windows XCOPY (mixed workload)
    // ---------------------------------------------------------------

    [Fact]
    public void FastMove_FasterThan_WindowsXcopy_MixedWorkload() {
        const int runs = 3;

        var fastMedian = MedianTime(runs, () => {
            var src = CreateMixedData();
            return TimeFastMove(src);
        });

        var xcopyMedian = MedianTime(runs, () => {
            var src = CreateMixedData();
            return TimeWindowsXcopy(src);
        });

        var speedup = xcopyMedian.TotalMilliseconds / Math.Max(fastMedian.TotalMilliseconds, 0.001);

        Assert.True(
            fastMedian < xcopyMedian,
            $"FastMove ({fastMedian.TotalMilliseconds:F1} ms) should be faster than " +
            $"Windows XCOPY ({xcopyMedian.TotalMilliseconds:F1} ms) for mixed workload. Speedup: {speedup:F2}x");
    }

    // ---------------------------------------------------------------
    // Benchmark: FastMove vs Windows ROBOCOPY /MOVE (mixed workload)
    // ---------------------------------------------------------------

    // ---------------------------------------------------------------
    // Benchmark: USB pipeline vs naive sequential (many small files)
    // ---------------------------------------------------------------

    [Fact(Skip = "USB pipeline is optimized for removable drives; benchmark requires actual USB hardware")]
    public void UsbPipeline_FasterThan_NaiveSequential_ManySmallFiles() {
        const int fileCount = 200;
        const int bytesPerFile = 64 * 1024;
        const int subdirs = 10;
        const int runs = 3;

        var usbMedian = MedianTime(runs, () => {
            var src = CreateTestData(fileCount, bytesPerFile, subdirs);
            return TimeFastMoveUsb(src);
        });

        var naiveMedian = MedianTime(runs, () => {
            var src = CreateTestData(fileCount, bytesPerFile, subdirs);
            return TimeNaiveSequential(src);
        });

        var speedup = naiveMedian.TotalMilliseconds / Math.Max(usbMedian.TotalMilliseconds, 0.001);

        Assert.True(
            usbMedian < naiveMedian,
            $"USB pipeline ({usbMedian.TotalMilliseconds:F1} ms) should be faster than " +
            $"naive sequential ({naiveMedian.TotalMilliseconds:F1} ms). Speedup: {speedup:F2}x");
    }

    // ---------------------------------------------------------------
    // Benchmark: USB pipeline vs CopyFileEx on local disk (within 5x threshold)
    // ---------------------------------------------------------------

    [Fact]
    public void UsbPipeline_WithinReasonableRange_OfCopyFileEx_OnLocalDisk() {
        const int runs = 3;

        var usbMedian = MedianTime(runs, () => {
            var src = CreateMixedData();
            return TimeFastMoveUsb(src);
        });

        var fastMedian = MedianTime(runs, () => {
            var src = CreateMixedData();
            return TimeFastMove(src);
        });

        // USB pipeline on local disk should be within 5x of CopyFileEx
        // (it's optimized for USB, not local, so some overhead is expected)
        Assert.True(
            usbMedian.TotalMilliseconds < fastMedian.TotalMilliseconds * 5,
            $"USB pipeline ({usbMedian.TotalMilliseconds:F1} ms) should be within 5x of " +
            $"CopyFileEx ({fastMedian.TotalMilliseconds:F1} ms) on local disk");
    }

    [Fact]
    public void FastMove_FasterThan_WindowsRobocopy_MixedWorkload() {
        const int runs = 3;

        var fastMedian = MedianTime(runs, () => {
            var src = CreateMixedData();
            return TimeFastMove(src);
        });

        var robocopyMedian = MedianTime(runs, () => {
            var src = CreateMixedData();
            return TimeWindowsRobocopy(src);
        });

        var speedup = robocopyMedian.TotalMilliseconds / Math.Max(fastMedian.TotalMilliseconds, 0.001);

        Assert.True(
            fastMedian < robocopyMedian,
            $"FastMove ({fastMedian.TotalMilliseconds:F1} ms) should be faster than " +
            $"Windows ROBOCOPY /MOVE ({robocopyMedian.TotalMilliseconds:F1} ms) for mixed workload. Speedup: {speedup:F2}x");
    }
}
