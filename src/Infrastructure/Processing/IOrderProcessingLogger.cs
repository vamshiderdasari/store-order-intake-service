namespace Infrastructure.Processing;

/// <summary>Provides a replaceable logging seam for message processing.</summary>
public interface IOrderProcessingLogger
{
    /// <summary>Records a processing diagnostic without exposing raw message content.</summary>
    void Log(string message);
}
