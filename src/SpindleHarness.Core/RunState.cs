namespace SpindleHarness.Core;

/// Explicit run lifecycle. The harness owns transitions; the model never does.
public enum RunState { Created, Running, WaitingForTool, WaitingForApproval, Verifying, Completed, Failed, Cancelled }

public sealed class Budget
{
    public int MaxModelCalls { get; init; } = 6;
    public int MaxOutputTokensPerCall { get; init; } = 1024;
    public TimeSpan MaxWallClock { get; init; } = TimeSpan.FromMinutes(5);
    public int ModelCallsUsed { get; private set; }
    private readonly DateTimeOffset _started = DateTimeOffset.UtcNow;
    public void ConsumeModelCall()
    {
        if (++ModelCallsUsed > MaxModelCalls) throw new BudgetExceededException("model calls");
        if (DateTimeOffset.UtcNow - _started > MaxWallClock) throw new BudgetExceededException("wall clock");
    }
}
public sealed class BudgetExceededException(string what) : Exception($"Budget exceeded: {what}");
