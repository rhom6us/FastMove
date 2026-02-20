namespace FastMove;

internal sealed class MoveOptions {
    public bool SkipSystemFiles { get; init; }
    public bool SkipHiddenFiles { get; init; }
    public bool ContinueOnError { get; init; }
    public bool CopyOnFail { get; init; }

    public static MoveOptions Default { get; } = new();
}
