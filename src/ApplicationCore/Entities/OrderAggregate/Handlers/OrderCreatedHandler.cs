using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Azure.Messaging.ServiceBus;
using MediatR;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate.Events;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Net.Http;
using System.Net.Http.Json;

namespace Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate.Handlers;

public class OrderCreatedHandler : INotificationHandler<OrderCreatedEvent>
{
    private readonly ILogger<OrderCreatedHandler> _logger;
    private readonly IEmailSender _emailSender;
    private readonly IConfiguration _configuration;

    public OrderCreatedHandler(ILogger<OrderCreatedHandler> logger, 
                              IEmailSender emailSender, 
                              IConfiguration configuration)
    {
        _logger = logger;
        _emailSender = emailSender;
        _configuration = configuration;
    }

    public async Task Handle(OrderCreatedEvent domainEvent, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Order #{orderId} placed", domainEvent.Order.Id);

        await _emailSender.SendEmailAsync("to@test.com",
                                         "Order Created",
                                         $"Order with id {domainEvent.Order.Id} was created.");


        HttpClient? httpClient = new HttpClient();
        var functionBaseUrl = _configuration["FunctionApp2BaseUrl"];
        httpClient.BaseAddress = new System.Uri(functionBaseUrl);
        var response = await httpClient.PostAsJsonAsync("Function2", domainEvent.Order, cancellationToken);

        await SendOrderToServiceBus(domainEvent.Order, cancellationToken);
    }

    private async Task SendOrderToServiceBus(Order order, CancellationToken cancellationToken)
    {
        try
        {
            var connectionString = _configuration.GetConnectionString("ServiceBus");
            
            if (string.IsNullOrEmpty(connectionString))
            {
                _logger.LogWarning("Service Bus connection string not configured. Skipping warehouse notification for order {OrderId}", order.Id);
                return;
            }

            await using var client = new ServiceBusClient(connectionString);
            var sender = client.CreateSender("order-created");

            // Create message payload matching what the Azure Function expects
            var orderMessage = new
            {
                OrderId = order.Id,
                BuyerId = order.BuyerId,
                OrderItems = order.OrderItems.Select(oi => new
                {
                    ItemId = oi.ItemOrdered.CatalogItemId,
                    Quantity = oi.Units,
                    UnitPrice = oi.UnitPrice,
                    ProductName = oi.ItemOrdered.ProductName
                }).ToList(),
                TotalCost = order.Total()
            };

            var messageBody = JsonSerializer.Serialize(orderMessage);
            var message = new ServiceBusMessage(messageBody)
            {
                ContentType = "application/json",
                MessageId = Guid.NewGuid().ToString(),
                Subject = $"Order-{order.Id}"
            };

            await sender.SendMessageAsync(message, cancellationToken);
            
            _logger.LogInformation("Order {OrderId} successfully sent to Service Bus for warehouse processing", order.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send order {OrderId} to Service Bus for warehouse processing", order.Id);
            
            // Don't throw - we don't want to fail the entire order process if warehouse notification fails
            // You could implement additional fallback logic here if needed
        }
    }
}