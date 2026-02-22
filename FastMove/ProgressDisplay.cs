using Spectre.Console;
using Spectre.Console.Rendering;

namespace FastMove;

internal static class ProgressDisplay {
    private const int DescWidth = 48;

    public static async Task RunWithProgress(
        ScanResult scan,
        ProgressTracker tracker,
        Func<ProgressTracker, CancellationToken, Task> copyAction,
        CancellationToken ct) {
        await AnsiConsole.Progress()
            .AutoClear(false)
            .HideCompleted(false)
            .Columns(
                new TaskDescriptionColumn(),
                new ProgressBarColumn(),
                new PercentageColumn(),
                new DownloadedColumn(),
                new TransferSpeedColumn(),
                new LabeledElapsedColumn(),
                new LabeledRemainingColumn())
            .StartAsync(async ctx => {
                var overallTask = ctx.AddTask(
                    PadMarkup($"Moving {scan.FileCount} files", bold: true),
                    maxValue: Math.Max(scan.TotalBytes, 1));

                var fileTask = ctx.AddTask(PadPlain("Preparing..."), maxValue: 100);

                var copyWork = copyAction(tracker, ct);

                // Poll tracker at ~20 Hz and update Spectre progress tasks
                while (!copyWork.IsCompleted) {
                    UpdateTasks(overallTask, fileTask, tracker, scan);
                    try {
                        await Task.Delay(50, CancellationToken.None);
                    } catch (TaskCanceledException) {
                        break;
                    }
                }

                // Final update
                UpdateTasks(overallTask, fileTask, tracker, scan);

                await copyWork; // propagate exceptions
            });
    }

    private static void UpdateTasks(
        ProgressTask overallTask, ProgressTask fileTask,
        ProgressTracker tracker, ScanResult scan) {
        var bytesCopied = tracker.BytesCopied;
        overallTask.Value = bytesCopied;
        overallTask.Description =
            PadMarkup($"Moving {tracker.FilesCopied}/{scan.FileCount} files", bold: true);

        var cfSize = tracker.CurrentFileSize;
        if (cfSize > 0) {
            fileTask.MaxValue = cfSize;
            fileTask.Value = Math.Min(tracker.CurrentFileBytes, cfSize);
            fileTask.Description = FixedWidthName(tracker.CurrentFileName, DescWidth);
        }
    }

    // Streaming overload: totals grow dynamically as the scanner discovers files
    public static async Task RunWithProgress(
        ProgressTracker tracker,
        Func<ProgressTracker, CancellationToken, Task> copyAction,
        CancellationToken ct) {
        await AnsiConsole.Progress()
            .AutoClear(false)
            .HideCompleted(false)
            .Columns(
                new TaskDescriptionColumn(),
                new ProgressBarColumn(),
                new PercentageColumn(),
                new DownloadedColumn(),
                new TransferSpeedColumn(),
                new LabeledElapsedColumn(),
                new LabeledRemainingColumn())
            .StartAsync(async ctx => {
                var overallTask = ctx.AddTask(PadMarkup("Moving files", bold: true), maxValue: 1);
                var fileTask = ctx.AddTask(PadPlain("Scanning..."), maxValue: 100);

                var copyWork = copyAction(tracker, ct);

                // Poll tracker at ~20 Hz; MaxValue grows as scanner discovers more files
                while (!copyWork.IsCompleted) {
                    UpdateStreamingTasks(overallTask, fileTask, tracker);
                    try {
                        await Task.Delay(50, CancellationToken.None);
                    } catch (TaskCanceledException) {
                        break;
                    }
                }

                UpdateStreamingTasks(overallTask, fileTask, tracker);
                await copyWork; // propagate exceptions
            });
    }

    private static void UpdateStreamingTasks(
        ProgressTask overallTask, ProgressTask fileTask,
        ProgressTracker tracker) {
        var totalBytes = tracker.TotalBytes;
        overallTask.MaxValue = Math.Max(totalBytes, 1);
        overallTask.Value = tracker.BytesCopied;
        overallTask.Description =
            PadMarkup($"Moving {tracker.FilesCopied}/{tracker.TotalFiles} files", bold: true);

        var cfSize = tracker.CurrentFileSize;
        if (cfSize > 0) {
            fileTask.MaxValue = cfSize;
            fileTask.Value = Math.Min(tracker.CurrentFileBytes, cfSize);
            fileTask.Description = FixedWidthName(tracker.CurrentFileName, DescWidth);
        }
    }

    public static void ShowScanResult(ScanResult scan) {
        var sizeStr = FormatBytes(scan.TotalBytes);
        AnsiConsole.MarkupLine($"  Found [green]{scan.FileCount}[/] files ({sizeStr}) in [green]{scan.Directories.Count}[/] directories");
        if (scan.LargeFileCount > 0 && !scan.IsSourceUsb)
            AnsiConsole.MarkupLine($"  [yellow]{scan.LargeFileCount}[/] large files (>100 MB) will use unbuffered I/O");
        AnsiConsole.WriteLine();
    }

    public static void ShowSameVolumeMove(string source, string destination) {
        AnsiConsole.MarkupLine("[green]Same volume detected - performing instant metadata rename...[/]");
    }

    public static void ShowSummary(long totalBytes, int fileCount, TimeSpan elapsed, bool wasCancelled) {
        AnsiConsole.WriteLine();
        if (wasCancelled) {
            AnsiConsole.MarkupLine("[yellow]Operation cancelled by user.[/]");
            AnsiConsole.MarkupLine($"  Elapsed: [blue]{elapsed.TotalSeconds:F1}s[/]");
            AnsiConsole.MarkupLine("  [dim]Source directory was NOT deleted (partial copy may exist at destination).[/]");
        } else if (totalBytes == 0 && fileCount == 0) {
            // Same-volume instant move
            AnsiConsole.MarkupLine($"[green]Move completed instantly![/] ({elapsed.TotalMilliseconds:F0} ms)");
        } else {
            var avgSpeed = elapsed.TotalSeconds > 0 ? totalBytes / elapsed.TotalSeconds : 0;
            AnsiConsole.MarkupLine("[green]Move completed successfully![/]");
            AnsiConsole.MarkupLine($"  Files:   [blue]{fileCount}[/]");
            AnsiConsole.MarkupLine($"  Size:    [blue]{FormatBytes(totalBytes)}[/]");
            AnsiConsole.MarkupLine($"  Time:    [blue]{elapsed.TotalSeconds:F1}s[/]");
            AnsiConsole.MarkupLine($"  Speed:   [blue]{FormatBytes((long)avgSpeed)}/s[/]");
        }
    }

    public static void ShowError(string message) {
        AnsiConsole.MarkupLine($"[red]Error:[/] {Markup.Escape(message)}");
    }

    // Pad plain text to DescWidth, then Markup.Escape it
    private static string PadPlain(string text) {
        if (text.Length > DescWidth)
            text = "..." + text[^(DescWidth - 3)..];
        return Markup.Escape(text.PadRight(DescWidth));
    }

    // Pad plain text to DescWidth, wrap in [bold]
    private static string PadMarkup(string text, bool bold) {
        var padded = Markup.Escape(
            text.Length > DescWidth
                ? "..." + text[^(DescWidth - 3)..]
                : text.PadRight(DescWidth));
        return bold ? $"[bold]{padded}[/]" : padded;
    }

    // Truncate + pad a filename to exactly `width` visible characters
    internal static string FixedWidthName(string name, int width) {
        if (name.Length > width)
            name = "..." + name[^(width - 3)..];
        return Markup.Escape(name.PadRight(width));
    }

    internal static string TruncateName(string name, int maxLen) {
        if (name.Length <= maxLen) return Markup.Escape(name);
        return Markup.Escape("..." + name[^(maxLen - 3)..]);
    }

    internal static string FormatBytes(long bytes) {
        return bytes switch {
            >= 1L << 40 => $"{bytes / (double)(1L << 40):F2} TB",
            >= 1L << 30 => $"{bytes / (double)(1L << 30):F2} GB",
            >= 1L << 20 => $"{bytes / (double)(1L << 20):F2} MB",
            >= 1L << 10 => $"{bytes / (double)(1L << 10):F2} KB",
            _ => $"{bytes} B"
        };
    }
}

sealed class LabeledElapsedColumn : ProgressColumn {
    protected override bool NoWrap => true;

    public override IRenderable Render(RenderOptions options, ProgressTask task, TimeSpan deltaTime) {
        var elapsed = task.ElapsedTime;
        if (elapsed == null)
            return new Markup("[dim]Elapsed --:--:--[/]");
        if (elapsed.Value.TotalHours > 99)
            return new Markup("[blue]Elapsed **:**:**[/]");
        return new Markup($"[blue]Elapsed {elapsed.Value:hh\\:mm\\:ss}[/]");
    }

    public override int? GetColumnWidth(RenderOptions options) => 16;
}

sealed class LabeledRemainingColumn : ProgressColumn {
    protected override bool NoWrap => true;

    public override IRenderable Render(RenderOptions options, ProgressTask task, TimeSpan deltaTime) {
        var remaining = task.RemainingTime;
        if (remaining == null)
            return new Markup("[dim]ETA --:--:--[/]");
        if (remaining.Value.TotalHours > 99)
            return new Markup("[yellow]ETA **:**:**[/]");
        return new Markup($"[yellow]ETA {remaining.Value:hh\\:mm\\:ss}[/]");
    }

    public override int? GetColumnWidth(RenderOptions options) => 12;
}
