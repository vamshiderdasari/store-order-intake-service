namespace Infrastructure.Processing;

/// <summary>Discards processing diagnostics when no logger is configured.</summary>
public sealed class NullOrderProcessingLogger : IOrderProcessingLogger
{
    /// <summary>Accepts a diagnostic without producing output.</summary>
    public void Log(string message)
    {
    }
}
