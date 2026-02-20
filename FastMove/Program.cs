using FastMove;
using Spectre.Console;

if (args.Length < 2) {
    AnsiConsole.MarkupLine("[bold]FastMove[/] - High-performance folder mover");
    AnsiConsole.MarkupLine("[dim]Usage:[/] fastmove <source> <destination>");
    return 1;
}

string source = Path.GetFullPath(args[0]);
string destination = Path.GetFullPath(args[1]);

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
    var scan = FileScanner.Scan(source, destination, cts.Token);
    ProgressDisplay.ShowScanResult(scan);

    if (scan.IsSourceUsb)
        AnsiConsole.MarkupLine("[yellow]USB/removable source detected — using optimized buffered pipeline[/]");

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
        (t, ct) => mover.MoveCrossVolume(scan, t, ct),
        cts.Token);

    stopwatch.Stop();
    ProgressDisplay.ShowSummary(scan.TotalBytes, scan.FileCount, stopwatch.Elapsed, wasCancelled: false);
    return 0;
} catch (OperationCanceledException) {
    stopwatch.Stop();
    ProgressDisplay.ShowSummary(0, 0, stopwatch.Elapsed, wasCancelled: true);
    return 1;
} catch (Exception ex) {
    stopwatch.Stop();
    ProgressDisplay.ShowError(ex.Message);
    return 1;
}
