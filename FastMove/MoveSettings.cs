using System.ComponentModel;
using Spectre.Console.Cli;

namespace FastMove;

internal sealed class MoveSettings : CommandSettings {
    [CommandArgument(0, "<SOURCE>")]
    [Description("Source directory to move/copy")]
    public string Source { get; init; } = string.Empty;

    [CommandArgument(1, "<DESTINATION>")]
    [Description("Destination directory")]
    public string Destination { get; init; } = string.Empty;

    [CommandOption("-s|--skip <ATTRIBUTES>")]
    [Description("Skip files/directories with specified attributes (e.g. Hidden, System, ReadOnly). Can be repeated or comma-separated.")]
    public string[]? Skip { get; init; }

    [CommandOption("--ignore-inaccessible|--no-ignore-inaccessible")]
    [Description("Silently skip files/directories that throw access-denied errors (default: true). Use --no-ignore-inaccessible to surface errors.")]
    public bool? IgnoreInaccessible { get; init; }

    [CommandOption("-t|--terminate-on-error")]
    [Description("Stop immediately on first error instead of continuing")]
    public bool TerminateOnError { get; init; }

    [CommandOption("-p|--preserve-source")]
    [Description("Keep source directory after copying (copy mode)")]
    public bool PreserveSource { get; init; }

    [CommandOption("-o|--overwrite")]
    [Description("Overwrite existing files at destination instead of skipping")]
    public bool Overwrite { get; init; }

    [CommandOption("-r|--report <PATH>")]
    [Description("Save completion report to file")]
    public string? ReportPath { get; init; }

    public MoveOptions ToMoveOptions() {
        var attributesToSkip = FileAttributes.None;
        if (Skip != null) {
            foreach (var token in Skip.SelectMany(s => s.Split(','))) {
                var trimmed = token.Trim();
                if (trimmed.Length > 0 && Enum.TryParse<FileAttributes>(trimmed, ignoreCase: true, out var attr))
                    attributesToSkip |= attr;
            }
        }

        return new MoveOptions {
            AttributesToSkip = attributesToSkip,
            IgnoreInaccessible = IgnoreInaccessible ?? true,
            TerminateOnError = TerminateOnError,
            PreserveSource = PreserveSource,
            Overwrite = Overwrite
        };
    }
}
