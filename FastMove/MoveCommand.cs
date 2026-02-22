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

        bool sourceUsb = DriveDetection.IsRemovableDrive(source);
        bool destUsb = DriveDetection.IsRemovableDrive(destination);

        AnsiConsole.MarkupLine($"[bold]FastMove[/]");
        AnsiConsole.MarkupLine($"  From: [blue]{Markup.Escape(source)}[/]{(sourceUsb ? " [yellow](USB/removable)[/]" : "")}");
        AnsiConsole.MarkupLine($"  To:   [blue]{Markup.Escape(destination)}[/]{(destUsb ? " [yellow](USB/removable)[/]" : "")}");
        if (!sourceUsb && !destUsb)
            AnsiConsole.MarkupLine("  [dim]No USB/removable drives detected[/]");
        if (options.AttributesToSkip != 0) AnsiConsole.MarkupLine($"  [dim]Skipping files with attributes: {Markup.Escape(options.AttributesToSkip.ToString())}[/]");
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
                    AnsiConsole.MarkupLine("[green]Strategy:[/] Same-volume metadata rename (destination doesn't exist, no data copy needed)");
                    ProgressDisplay.ShowSameVolumeMove(source, destination);
                    FileMover.MoveSameVolume(source, destination);
                    stopwatch.Stop();
                    ProgressDisplay.ShowSummary(0, 0, stopwatch.Elapsed, wasCancelled: false);
                    return 0;
                }
                AnsiConsole.MarkupLine("[green]Strategy:[/] Cross-volume merge (same volume but destination already exists)");
            }

            // Cross volume (or merge): concurrent scan + move
            var tracker = new ProgressTracker();
            var streamingScan = FileScanner.ScanStreaming(source, destination, options, tracker, cts.Token);

            bool eitherUsb = streamingScan.IsSourceUsb || streamingScan.IsDestUsb;
            bool eitherHdd = streamingScan.IsSourceUsbHdd || streamingScan.IsDestUsbHdd;

            if (eitherHdd) {
                AnsiConsole.MarkupLine("[green]Strategy:[/] USB HDD pipeline (serial large files, 3-way small files)");
            } else if (eitherUsb) {
                AnsiConsole.MarkupLine("[green]Strategy:[/] USB pipeline (3-way parallelism, double-buffered I/O)");
            } else if (!FileMover.IsSameVolume(source, destination)) {
                var parallelism = Math.Clamp(Environment.ProcessorCount, 2, 16);
                AnsiConsole.MarkupLine($"[green]Strategy:[/] Cross-volume parallel copy ({parallelism}-way parallelism, unbuffered I/O for large files)");
            }

            AnsiConsole.MarkupLine("[blue]Moving files...[/]");
            AnsiConsole.WriteLine();

            // Scan + move run concurrently — files start copying immediately
            await ProgressDisplay.RunWithProgress(
                tracker,
                (t, ct) => mover.MoveStreaming(streamingScan, t, options, ct),
                cts.Token);

            // Ensure scanner task has finished (it should be done — mover drained the channel)
            await streamingScan.Completion;

            stopwatch.Stop();

            if (streamingScan.SkippedCount > 0)
                AnsiConsole.MarkupLine($"  [dim]Skipped {streamingScan.SkippedCount} file(s) due to attributes[/]");

            // Generate completion report from accumulated scan totals
            var scanResult = streamingScan.ToScanResult(tracker);
            var report = new CompletionReport(scanResult, mover, options, stopwatch.Elapsed);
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
