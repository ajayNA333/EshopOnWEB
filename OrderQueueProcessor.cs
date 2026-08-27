using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace OrderItemsReserver;

public class OrderQueueProcessor
{
    private readonly ILogger<OrderQueueProcessor> _logger;

    public OrderQueueProcessor(
        ILogger<OrderQueueProcessor> logger)
    {
        _logger = logger;
    }

    [Function("OrderQueueProcessor")]
    public void Run(
        [ServiceBusTrigger(
            "orders",
            Connection = "ServiceBusConnection")]
        string message)
    {
        _logger.LogInformation(
            $"Received Service Bus message: {message}");
    }
}
