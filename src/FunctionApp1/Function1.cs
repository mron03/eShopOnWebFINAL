using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Net.Http;
using System.Text;
using Azure.Storage.Blobs;

namespace FunctionApp1;

public class Function1
{
    private readonly ILogger<Function1> _logger;

    public Function1(ILogger<Function1> logger)
    {
        _logger = logger;
    }

    [Function("Function1")]
    public async Task Run(
        [ServiceBusTrigger("order-created", "orderitemsreserver-subscription", 
                          Connection = "ServiceBusConnection")] 
        string message,
        FunctionContext context)
    {
        _logger.LogInformation("Processing order message: {Message}", message);

        try
        {
            // test the EMAIL FUNCTIONALITY

            var orderData = JsonSerializer.Deserialize<OrderMessage>(message);
            if (orderData == null)
            {
                throw new ArgumentException("Invalid message format");
            }

            if (orderData.TotalCost <= 8.5m)
            {
                _logger.LogWarning("Simulating failure for order {OrderId} with total cost {TotalCost}", orderData.OrderId, orderData.TotalCost);
                await SendFailureEmail(orderData, new Exception("Simulated failure for testing email fallback"));
                return;
            }

            var orderRequest = new OrderRequestDocument
            {
                id = Guid.NewGuid().ToString(),
                OrderId = orderData.OrderId,
                BuyerId = orderData.BuyerId,
                Items = orderData.OrderItems.Select(oi => new OrderRequestItem
                {
                    ItemId = oi.ItemId,
                    Quantity = oi.Quantity,
                    ProductName = oi.ProductName
                }).ToList(),
                TotalCost = orderData.TotalCost,
                RequestedAt = DateTime.UtcNow,
                Status = "Pending"
            };

            await SaveOrderToBlobStorage(orderRequest);
            _logger.LogInformation("Successfully processed order {OrderId}", orderData.OrderId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing order message: {Message}", message);
            
            var orderData = JsonSerializer.Deserialize<OrderMessage>(message);
            if (orderData != null)
            {
                await SendFailureEmail(orderData, ex);
            }
            
            throw;
        }
    }

    private async Task SendFailureEmail(OrderMessage orderData, Exception error)
    {
        try
        {
            var logicAppUrl = Environment.GetEnvironmentVariable("FallbackEmailUrl");
            if (string.IsNullOrEmpty(logicAppUrl))
            {
                _logger.LogWarning("Fallback email URL not configured for order {OrderId}", orderData.OrderId);
                return;
            }

            using var httpClient = new HttpClient();

            var emailPayload = new
            {
                OrderId = orderData.OrderId,
                BuyerId = orderData.BuyerId,
                TotalCost = orderData.TotalCost,
                OrderItems = orderData.OrderItems.Select(oi => $"Item {oi.ItemId}: {oi.ProductName} (Qty: {oi.Quantity})").ToList(),
                Error = error.Message,
                Timestamp = DateTime.UtcNow
            };

            var jsonContent = JsonSerializer.Serialize(emailPayload);
            var httpContent = new StringContent(jsonContent, Encoding.UTF8, "application/json");
            var response = await httpClient.PostAsync(logicAppUrl, httpContent);
            
            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation("Fallback email sent for order {OrderId}", orderData.OrderId);
            }
            else
            {
                _logger.LogWarning("Failed to send fallback email for order {OrderId}. Status: {StatusCode}", 
                                 orderData.OrderId, response.StatusCode);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception sending fallback email for order {OrderId}", orderData.OrderId);
        }
    }

    private async Task SaveOrderToBlobStorage(OrderRequestDocument orderRequest)
    {
        try
        {
            var connectionString = Environment.GetEnvironmentVariable("BlobStorageConnection");
            var containerName = Environment.GetEnvironmentVariable("BlobContainerName") ?? "order-requests";
            
            var blobServiceClient = new BlobServiceClient(connectionString);
            var containerClient = blobServiceClient.GetBlobContainerClient(containerName);
            await containerClient.CreateIfNotExistsAsync();

            var blobName = $"order-{orderRequest.OrderId}-{orderRequest.id}.json";
            var blobClient = containerClient.GetBlobClient(blobName);

            var jsonContent = JsonSerializer.Serialize(orderRequest, new JsonSerializerOptions
            {
                WriteIndented = true
            });

            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(jsonContent));
            await blobClient.UploadAsync(stream, overwrite: true);

            _logger.LogInformation("Order {OrderId} saved to blob storage as {BlobName}", orderRequest.OrderId, blobName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save order {OrderId} to blob storage", orderRequest.OrderId);
            throw;
        }
    }

    public class OrderMessage
    {
        public int OrderId { get; set; }
        public string? BuyerId { get; set; }
        public List<OrderItemMessage> OrderItems { get; set; } = new();
        public decimal TotalCost { get; set; }
    }

    public class OrderItemMessage
    {
        public int ItemId { get; set; }
        public int Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public string? ProductName { get; set; }
    }

    public class OrderRequestDocument
    {
        public string id { get; set; } = string.Empty;
        public int OrderId { get; set; }
        public string? BuyerId { get; set; }
        public List<OrderRequestItem> Items { get; set; } = new();
        public decimal TotalCost { get; set; }
        public DateTime RequestedAt { get; set; }
        public string Status { get; set; } = "Pending";
    }

    public class OrderRequestItem
    {
        public int ItemId { get; set; }
        public int Quantity { get; set; }
        public string? ProductName { get; set; }
    }
}