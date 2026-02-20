using Spectre.Console;

namespace FastMove;

internal sealed class CompletionReport {
    private readonly ScanResult _scan;
    private readonly FileMover _mover;
    private readonly MoveOptions _options;
    private readonly TimeSpan _elapsed;

    public CompletionReport(ScanResult scan, FileMover mover, MoveOptions options, TimeSpan elapsed) {
        _scan = scan;
        _mover = mover;
        _options = options;
        _elapsed = elapsed;
    }

    public string Action {
        get {
            if (_options.PreserveSource)
                return "copied";
            if (_mover.FailedCount > 0)
                return "moved with errors";
            return "moved";
        }
    }

    public void Print() {
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Completion Report[/]");
        AnsiConsole.MarkupLine($"  Files:   [blue]{_scan.FileCount}[/]");
        AnsiConsole.MarkupLine($"  Size:    [blue]{ProgressDisplay.FormatBytes(_scan.TotalBytes)}[/]");
        AnsiConsole.MarkupLine($"  Time:    [blue]{_elapsed.TotalSeconds:F1}s[/]");
        AnsiConsole.MarkupLine($"  Action:  [blue]{Markup.Escape(Action)}[/]");

        var skippedExisting = _mover.SkippedExisting;
        var allSkipped = new List<(string Path, string Reason)>(_scan.SkippedFiles);
        foreach (var path in skippedExisting)
            allSkipped.Add((path, "already exists at destination"));

        if (allSkipped.Count > 0) {
            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine($"[yellow]Skipped files ({allSkipped.Count}):[/]");
            foreach (var (path, reason) in allSkipped)
                AnsiConsole.MarkupLine($"  [dim]{Markup.Escape(path)}[/] — {Markup.Escape(reason)}");
        }

        var failedFiles = _mover.FailedFiles;
        if (failedFiles.Count > 0) {
            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine($"[red]Failed files ({failedFiles.Count}):[/]");
            foreach (var (path, reason) in failedFiles)
                AnsiConsole.MarkupLine($"  [red]{Markup.Escape(path)}[/] — {Markup.Escape(reason)}");
        }
    }

    public void SaveToFile(string path) {
        using var writer = new StreamWriter(path);
        writer.WriteLine("Completion Report");
        writer.WriteLine($"  Files:   {_scan.FileCount}");
        writer.WriteLine($"  Size:    {ProgressDisplay.FormatBytes(_scan.TotalBytes)}");
        writer.WriteLine($"  Time:    {_elapsed.TotalSeconds:F1}s");
        writer.WriteLine($"  Action:  {Action}");

        var skippedExisting = _mover.SkippedExisting;
        var allSkipped = new List<(string Path, string Reason)>(_scan.SkippedFiles);
        foreach (var p in skippedExisting)
            allSkipped.Add((p, "already exists at destination"));

        if (allSkipped.Count > 0) {
            writer.WriteLine();
            writer.WriteLine($"Skipped files ({allSkipped.Count}):");
            foreach (var (filePath, reason) in allSkipped)
                writer.WriteLine($"  {filePath} — {reason}");
        }

        var failedFiles = _mover.FailedFiles;
        if (failedFiles.Count > 0) {
            writer.WriteLine();
            writer.WriteLine($"Failed files ({failedFiles.Count}):");
            foreach (var (filePath, reason) in failedFiles)
                writer.WriteLine($"  {filePath} — {reason}");
        }
    }

    public string GenerateText() {
        using var writer = new StringWriter();
        writer.WriteLine("Completion Report");
        writer.WriteLine($"  Files:   {_scan.FileCount}");
        writer.WriteLine($"  Size:    {ProgressDisplay.FormatBytes(_scan.TotalBytes)}");
        writer.WriteLine($"  Time:    {_elapsed.TotalSeconds:F1}s");
        writer.WriteLine($"  Action:  {Action}");

        var skippedExisting = _mover.SkippedExisting;
        var allSkipped = new List<(string Path, string Reason)>(_scan.SkippedFiles);
        foreach (var p in skippedExisting)
            allSkipped.Add((p, "already exists at destination"));

        if (allSkipped.Count > 0) {
            writer.WriteLine();
            writer.WriteLine($"Skipped files ({allSkipped.Count}):");
            foreach (var (filePath, reason) in allSkipped)
                writer.WriteLine($"  {filePath} — {reason}");
        }

        var failedFiles = _mover.FailedFiles;
        if (failedFiles.Count > 0) {
            writer.WriteLine();
            writer.WriteLine($"Failed files ({failedFiles.Count}):");
            foreach (var (filePath, reason) in failedFiles)
                writer.WriteLine($"  {filePath} — {reason}");
        }

        return writer.ToString();
    }
}
