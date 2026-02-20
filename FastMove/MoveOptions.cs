namespace FastMove;

internal sealed class MoveOptions {
    public bool SkipSystemFiles { get; init; }
    public bool SkipHiddenFiles { get; init; }
    public bool TerminateOnError { get; init; }
    public bool PreserveSource { get; init; }
    public bool Overwrite { get; init; }

    public static MoveOptions Default { get; } = new();
}
