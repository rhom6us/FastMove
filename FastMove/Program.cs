using FastMove;
using Spectre.Console;

// Parse flags from args, leaving positional args
var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
var positional = new List<string>();
foreach (var arg in args) {
    if (arg.StartsWith("--"))
        flags.Add(arg);
    else
        positional.Add(arg);
}

if (positional.Count < 2) {
    AnsiConsole.MarkupLine("[bold]FastMove[/] - High-performance folder mover");
    AnsiConsole.MarkupLine("[dim]Usage:[/] fastmove [options] <source> <destination>");
    AnsiConsole.WriteLine();
    AnsiConsole.MarkupLine("[dim]Options:[/]");
    AnsiConsole.MarkupLine("  --skip-system        Skip system files");
    AnsiConsole.MarkupLine("  --skip-hidden        Skip hidden files");
    AnsiConsole.MarkupLine("  --continue-on-error  Continue copying when individual files fail");
    AnsiConsole.MarkupLine("  --copy-on-fail       If move fails, keep source intact (copy mode)");
    return 1;
}

var options = new MoveOptions {
    SkipSystemFiles = flags.Contains("--skip-system"),
    SkipHiddenFiles = flags.Contains("--skip-hidden"),
    ContinueOnError = flags.Contains("--continue-on-error"),
    CopyOnFail = flags.Contains("--copy-on-fail")
};

string source = Path.GetFullPath(positional[0]);
string destination = Path.GetFullPath(positional[1]);

// Validation
if (!Directory.Exists(source)) {
    ProgressDisplay.ShowError($"Source directory does not exist: {source}");
    return 1;
}

if (Directory.Exists(destination)) {
    ProgressDisplay.ShowError($"Destination already exists: {destination}");
    return 1;
}

AnsiConsole.MarkupLine($"[bold]FastMove[/]");
AnsiConsole.MarkupLine($"  From: [blue]{Markup.Escape(source)}[/]");
AnsiConsole.MarkupLine($"  To:   [blue]{Markup.Escape(destination)}[/]");
if (options.SkipSystemFiles) AnsiConsole.MarkupLine("  [dim]Skipping system files[/]");
if (options.SkipHiddenFiles) AnsiConsole.MarkupLine("  [dim]Skipping hidden files[/]");
if (options.ContinueOnError) AnsiConsole.MarkupLine("  [dim]Continuing on errors[/]");
if (options.CopyOnFail) AnsiConsole.MarkupLine("  [dim]Copy-on-fail mode (source preserved)[/]");
AnsiConsole.WriteLine();

// Setup cancellation
var cts = new CancellationTokenSource();
var mover = new FileMover();

Console.CancelKeyPress += (_, e) => {
    e.Cancel = true;
    mover.RequestCancel();
    cts.Cancel();
    AnsiConsole.MarkupLine("\n[yellow]Cancelling... please wait for current file to stop.[/]");
};

var stopwatch = System.Diagnostics.Stopwatch.StartNew();

try {
    // Same volume: instant metadata rename
    if (FileMover.IsSameVolume(source, destination)) {
        ProgressDisplay.ShowSameVolumeMove(source, destination);
        FileMover.MoveSameVolume(source, destination);
        stopwatch.Stop();
        ProgressDisplay.ShowSummary(0, 0, stopwatch.Elapsed, wasCancelled: false);
        return 0;
    }

    // Cross volume: scan + copy + delete
    AnsiConsole.MarkupLine("[blue]Scanning source directory...[/]");
    var scan = FileScanner.Scan(source, destination, options, cts.Token);
    ProgressDisplay.ShowScanResult(scan);

    if (scan.IsSourceUsb)
        AnsiConsole.MarkupLine("[yellow]USB/removable source detected — using optimized buffered pipeline[/]");

    if (scan.SkippedCount > 0)
        AnsiConsole.MarkupLine($"  [dim]Skipped {scan.SkippedCount} files (system/hidden)[/]");

    if (scan.FileCount == 0) {
        AnsiConsole.MarkupLine("[yellow]No files to move.[/]");
        // Still create the empty directory structure
        Directory.CreateDirectory(destination);
        foreach (var dir in scan.Directories)
            Directory.CreateDirectory(Path.Combine(destination, dir));
        Directory.Delete(source, recursive: true);
        return 0;
    }

    var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);

    await ProgressDisplay.RunWithProgress(
        scan, tracker,
        (t, ct) => mover.MoveCrossVolume(scan, t, options, ct),
        cts.Token);

    stopwatch.Stop();

    if (mover.FailedCount > 0) {
        AnsiConsole.MarkupLine($"\n[yellow]{mover.FailedCount} file(s) failed to copy:[/]");
        foreach (var f in mover.FailedFiles)
            AnsiConsole.MarkupLine($"  [red]{Markup.Escape(f)}[/]");
    }

    ProgressDisplay.ShowSummary(scan.TotalBytes, scan.FileCount, stopwatch.Elapsed, wasCancelled: false);
    return mover.FailedCount > 0 ? 1 : 0;
} catch (OperationCanceledException) {
    stopwatch.Stop();
    ProgressDisplay.ShowSummary(0, 0, stopwatch.Elapsed, wasCancelled: true);
    return 1;
} catch (Exception ex) {
    stopwatch.Stop();
    ProgressDisplay.ShowError(ex.Message);
    return 1;
}
