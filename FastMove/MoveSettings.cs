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

    [CommandOption("-s|--skip-system")]
    [Description("Skip system files")]
    public bool SkipSystemFiles { get; init; }

    [CommandOption("--skip-hidden")]
    [Description("Skip hidden files and directories")]
    public bool SkipHiddenFiles { get; init; }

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

    public MoveOptions ToMoveOptions() => new() {
        SkipSystemFiles = SkipSystemFiles,
        SkipHiddenFiles = SkipHiddenFiles,
        TerminateOnError = TerminateOnError,
        PreserveSource = PreserveSource,
        Overwrite = Overwrite
    };
}
