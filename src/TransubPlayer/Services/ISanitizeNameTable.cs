namespace TransubPlayer.Services;

/// <summary>Name-loop stem tables for preview sanitize (full table is release-only).</summary>
internal interface ISanitizeNameTable
{
    IReadOnlyList<string> MultiLoopStems { get; }
    IReadOnlyList<string> SingleLoopStems { get; }
}

internal sealed class NoopSanitizeNameTable : ISanitizeNameTable
{
    public static NoopSanitizeNameTable Instance { get; } = new();

    public IReadOnlyList<string> MultiLoopStems { get; } = [];
    public IReadOnlyList<string> SingleLoopStems { get; } = [];
}
