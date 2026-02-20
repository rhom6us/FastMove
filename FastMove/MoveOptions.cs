namespace FastMove;

internal sealed class MoveOptions {
    public FileAttributes AttributesToSkip { get; init; }
    public bool IgnoreInaccessible { get; init; } = true;
    public bool TerminateOnError { get; init; }
    public bool PreserveSource { get; init; }
    public bool Overwrite { get; init; }

    public static MoveOptions Default { get; } = new();
}
