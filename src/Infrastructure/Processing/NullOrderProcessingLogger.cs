namespace Infrastructure.Processing;

public sealed class NullOrderProcessingLogger : IOrderProcessingLogger
{
    public void Log(string message)
    {
    }
}
