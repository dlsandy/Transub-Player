namespace TransubPlayer.Core.Mt;

/// <summary>MT batch size: smaller while the next untranslated cue is near the playhead.</summary>
public static class MtBatchPolicy
{
    public const int CatchUpBatch = 4;
    public const int SteadyBatch = 8;
    public const double CatchUpWithinSec = 15;

    /// <param name="secondsUntilNextPending">Playhead to the next cue that still needs translation. Negative means overdue.</param>
    public static int BatchSizeForGap(double secondsUntilNextPending)
    {
        if (double.IsNaN(secondsUntilNextPending) || secondsUntilNextPending <= CatchUpWithinSec)
            return CatchUpBatch;
        return SteadyBatch;
    }
}
