namespace TransubPlayer.Core.Asr;

/// <summary>One VOD ASR extract/recognize window on the adaptive chunk grid.</summary>
public readonly record struct VodAsrChunk(
    int WindowIndex,
    double Start,
    double Length,
    double OverlapFloor,
    double NextCursor);
