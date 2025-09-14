using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Extensions.CosmosDB;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Microsoft.Extensions.Logging;
using FromBodyAttribute = Microsoft.Azure.Functions.Worker.Http.FromBodyAttribute;

namespace FunctionApp2;

public class Function2
{
    private readonly ILogger<Function2> _logger;

    public Function2(ILogger<Function2> logger)
    {
        _logger = logger;
    }

    [Function("Function2")]
    [CosmosDBOutput("%CosmosDBDatabaseName%", "%CosmosDBContainerName%", Connection = "CosmosDBConnection", CreateIfNotExists = true)]
    public OrderOutput? Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post")] HttpRequest req, 
        [FromBody] OrderInput? orderDetails)
    {
        _logger.LogInformation("{request}", orderDetails);
        if (orderDetails != null)
        {
            // Calculate total using domain logic
            var calculatedTotal = CalculateTotalFromOrderItems(orderDetails.OrderItems);
            
            return new OrderOutput() 
            { 
                id = Guid.NewGuid().ToString(),
                BuyerId = orderDetails.BuyerId,
                ShipToAddress = orderDetails.ShipToAddress,
                OrderItems = orderDetails.OrderItems,
                TotalCost = calculatedTotal
            };
        }

        _logger.LogError("Order details are null.");
        req.HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
        return null;
    }

    private decimal CalculateTotalFromOrderItems(List<OrderItemDto> orderItems)
    {
        var total = 0m;
        foreach (var item in orderItems)
        {
            total += item.UnitPrice * item.Units;
        }
        return total;
    }

    public class OrderOutput
    {
        public string id { get; set; } = string.Empty;
        public string? BuyerId { get; set; }
        public AddressDto? ShipToAddress { get; set; }
        public List<OrderItemDto> OrderItems { get; set; } = new List<OrderItemDto>();
        public decimal TotalCost { get; set; }
    }

    public class OrderInput
    {
        public string? BuyerId { get; set; }
        public AddressDto? ShipToAddress { get; set; }
        public List<OrderItemDto> OrderItems { get; set; } = new List<OrderItemDto>();
        public decimal TotalCost { get; set; }
    }

    public class AddressDto
    {
        public string? Street { get; set; }
        public string? City { get; set; }
        public string? State { get; set; }
        public string? Country { get; set; }
        public string? ZipCode { get; set; }
    }

    public class OrderItemDto
    {
        public CatalogItemOrderedDto? ItemOrdered { get; set; }
        public decimal UnitPrice { get; set; }
        public int Units { get; set; }
    }

    public class CatalogItemOrderedDto
    {
        public int CatalogItemId { get; set; }
        public string? ProductName { get; set; }
        public string? PictureUri { get; set; }
    }
}