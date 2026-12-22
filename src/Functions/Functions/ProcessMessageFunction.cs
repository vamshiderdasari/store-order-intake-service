using Infrastructure.Processing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.AspNetCore.Http;

namespace Functions;

/// <summary>
/// Adapts HTTP requests to Infrastructure; the empty host route prefix keeps routes unprefixed.
/// </summary>
public sealed class ProcessMessageFunction(OrderProcessingService processingService)
{
    /// <summary>Processes one message and maps its shared processing result to HTTP.</summary>
    [Function("ProcessMessage")]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "messages")]
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(request.Body, leaveOpen: true);
        var input = await reader.ReadToEndAsync(cancellationToken);
        var result = await processingService.ProcessSingleAsync(input, cancellationToken);

        if (result.Status == "dead-letter")
        {
            return new BadRequestObjectResult(new
            {
                error = "Unreadable or uncorrelatable message."
            });
        }

        if (result.Status == "stale")
        {
            return new OkObjectResult(new
            {
                status = result.Status,
                messageId = result.MessageId,
                orderId = result.OrderId,
                version = result.Version
            });
        }

        if (result.Decision is null)
        {
            throw new InvalidOperationException(
                $"Message processing returned an unexpected '{result.Status}' result.");
        }

        return new OkObjectResult(result.Decision);
    }
}
