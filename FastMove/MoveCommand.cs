using Spectre.Console;
using Spectre.Console.Cli;
using System.Diagnostics;

namespace FastMove;

internal sealed class MoveCommand : AsyncCommand<MoveSettings> {
    public override ValidationResult Validate(CommandContext context, MoveSettings settings) {
        var source = Path.GetFullPath(settings.Source);
        if (!Directory.Exists(source))
            return ValidationResult.Error($"Source directory does not exist: {source}");

        return ValidationResult.Success();
    }

    public override async Task<int> ExecuteAsync(CommandContext context, MoveSettings settings, CancellationToken cancellation) {
        var options = settings.ToMoveOptions();
        string source = Path.GetFullPath(settings.Source);
        string destination = Path.GetFullPath(settings.Destination);

        AnsiConsole.MarkupLine($"[bold]FastMove[/]");
        AnsiConsole.MarkupLine($"  From: [blue]{Markup.Escape(source)}[/]");
        AnsiConsole.MarkupLine($"  To:   [blue]{Markup.Escape(destination)}[/]");
        if (options.SkipSystemFiles) AnsiConsole.MarkupLine("  [dim]Skipping system files[/]");
        if (options.SkipHiddenFiles) AnsiConsole.MarkupLine("  [dim]Skipping hidden files[/]");
        if (options.TerminateOnError) AnsiConsole.MarkupLine("  [dim]Terminating on first error[/]");
        if (options.PreserveSource) AnsiConsole.MarkupLine("  [dim]Preserving source (copy mode)[/]");
        if (options.Overwrite) AnsiConsole.MarkupLine("  [dim]Overwriting existing files[/]");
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

        var stopwatch = Stopwatch.StartNew();

        try {
            // Same volume: instant metadata rename (unless preserve-source, which needs a copy)
            if (FileMover.IsSameVolume(source, destination) && !options.PreserveSource) {
                if (!Directory.Exists(destination)) {
                    ProgressDisplay.ShowSameVolumeMove(source, destination);
                    FileMover.MoveSameVolume(source, destination);
                    stopwatch.Stop();
                    ProgressDisplay.ShowSummary(0, 0, stopwatch.Elapsed, wasCancelled: false);
                    return 0;
                }
                // If destination exists on same volume, fall through to cross-volume merge logic
            }

            // Cross volume (or merge): scan + copy + delete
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
                if (!options.PreserveSource)
                    Directory.Delete(source, recursive: true);
                return 0;
            }

            var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);

            await ProgressDisplay.RunWithProgress(
                scan, tracker,
                (t, ct) => mover.MoveCrossVolume(scan, t, options, ct),
                cts.Token);

            stopwatch.Stop();

            // Generate completion report
            var report = new CompletionReport(scan, mover, options, stopwatch.Elapsed);
            report.Print();

            if (settings.ReportPath != null)
                report.SaveToFile(settings.ReportPath);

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
    }
}
