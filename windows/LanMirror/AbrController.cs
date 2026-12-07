namespace LanMirror;

public sealed class AbrController
{
    private static readonly int[] Tiers = [2_000_000, 3_500_000, 5_000_000, 6_500_000, 8_500_000, 10_000_000];
    private int ceilingBitrate;
    private int currentBitrate;
    private int congestedStreak;
    private int stableStreak;

    public AbrController(int initialBitrate)
    {
        ceilingBitrate = Math.Clamp(initialBitrate, 2_000_000, 16_000_000);
        currentBitrate = ceilingBitrate;
    }

    public int CeilingBitrate => ceilingBitrate;
    public int CurrentBitrate => currentBitrate;
    public bool IsSteppedDown => currentBitrate < ceilingBitrate;

    public void SetCeiling(int bitrate)
    {
        ceilingBitrate = Math.Clamp(bitrate, 2_000_000, 16_000_000);
        currentBitrate = ceilingBitrate;
        congestedStreak = 0;
        stableStreak = 0;
    }

    public void Reset()
    {
        currentBitrate = ceilingBitrate;
        congestedStreak = 0;
        stableStreak = 0;
    }

    public int? Observe(PlaybackStats stats)
    {
        var congested = stats.JitterBufferMs > 180 || stats.DroppedFrames >= 3 || stats.Freezes >= 1;
        var stable = stats.JitterBufferMs < 85 && stats.DroppedFrames == 0 && stats.Freezes == 0;

        if (congested)
        {
            congestedStreak++;
            stableStreak = 0;
            if (congestedStreak >= 3)
            {
                congestedStreak = 0;
                var lower = NextLowerTier(currentBitrate);
                if (lower < currentBitrate)
                {
                    currentBitrate = lower;
                    return currentBitrate;
                }
            }
            return null;
        }

        congestedStreak = 0;
        if (stable && currentBitrate < ceilingBitrate)
        {
            stableStreak++;
            if (stableStreak >= 15)
            {
                stableStreak = 0;
                var higher = Math.Min(ceilingBitrate, NextHigherTier(currentBitrate));
                if (higher > currentBitrate)
                {
                    currentBitrate = higher;
                    return currentBitrate;
                }
            }
        }
        else if (!stable)
        {
            stableStreak = 0;
        }

        return null;
    }

    private static int NextLowerTier(int bps)
    {
        for (var i = Tiers.Length - 1; i >= 0; i--)
            if (Tiers[i] < bps) return Tiers[i];
        return Tiers[0];
    }

    private static int NextHigherTier(int bps)
    {
        for (var i = 0; i < Tiers.Length; i++)
            if (Tiers[i] > bps) return Tiers[i];
        return bps;
    }
}
