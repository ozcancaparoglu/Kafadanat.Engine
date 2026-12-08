namespace Domain;

// What a missing value (or a cost value of 0, which means "did not finish") is counted as, relative to the other
// horses of the same race and the same criterion.
public enum MissingValuePolicy
{
    // No better than the worst real performer. The Engine's behaviour since the beginning.
    Worst = 0,

    // The middle of the real values: the horse is neither rewarded nor punished for the gap.
    Median = 1,
}
