using System;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Ardalis.GuardClauses;
using Mediator;
using Microsoft.eShopWeb.ApplicationCore.Entities;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate.Events;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.ApplicationCore.Specifications;
using Microsoft.Extensions.Http;

namespace Microsoft.eShopWeb.ApplicationCore.Services;

public class OrderService : IOrderService
{
    private readonly IRepository<Order> _orderRepository;
    private readonly IUriComposer _uriComposer;
    private readonly IRepository<Basket> _basketRepository;
    private readonly IRepository<CatalogItem> _itemRepository;
    private readonly IMediator _mediator;
    private readonly IHttpClientFactory _httpClientFactory;

    public OrderService(IRepository<Basket> basketRepository,
        IRepository<CatalogItem> itemRepository,
        IRepository<Order> orderRepository,
        IUriComposer uriComposer,
        IMediator mediator,
        IHttpClientFactory httpClientFactory) // Added for making safe HTTP calls
    {
        _orderRepository = orderRepository;
        _uriComposer = uriComposer;
        _basketRepository = basketRepository;
        _itemRepository = itemRepository;
        _mediator = mediator;
        _httpClientFactory = httpClientFactory;
    }

    public async Task CreateOrderAsync(int basketId, Address shippingAddress)
    {
        var basketSpec = new BasketWithItemsSpecification(basketId);
        var basket = await _basketRepository.FirstOrDefaultAsync(basketSpec);

        Guard.Against.Null(basket, nameof(basket));
        Guard.Against.EmptyBasketOnCheckout(basket.Items);

        var catalogItemsSpecification = new CatalogItemsSpecification(basket.Items.Select(item => item.CatalogItemId).ToArray());
        var catalogItems = await _itemRepository.ListAsync(catalogItemsSpecification);

        var items = basket.Items.Select(basketItem =>
        {
            var catalogItem = catalogItems.First(c => c.Id == basketItem.CatalogItemId);
            var itemOrdered = new CatalogItemOrdered(catalogItem.Id, catalogItem.Name, _uriComposer.ComposePicUri(catalogItem.PictureUri));
            var orderItem = new OrderItem(itemOrdered, basketItem.UnitPrice, basketItem.Quantity);
            return orderItem;
        }).ToList();

        var order = new Order(basket.BuyerId, shippingAddress, items);

        // 1. Create order in the local database
        await _orderRepository.AddAsync(order);

        // 2. Publish the internal event structure
        OrderCreatedEvent orderCreatedEvent = new OrderCreatedEvent(order);
        await _mediator.Publish(orderCreatedEvent);

        // 3. Send HTTP Request to the Azure Function OrderItemsReserver service
        await SendOrderReservationRequestAsync(order);

        // Task 2 - Cosmos DB Delivery Service Function
        await SendOrderDeliveryRequestAsync(order);
    }

    private async Task SendOrderReservationRequestAsync(Order order)
    {
        try
        {
            var client = _httpClientFactory.CreateClient();

            // Format json containing explicit item details requested (item Id, quantity)
            var orderPayload = new
            {
                orderId = order.Id,
                items = order.OrderItems.Select(i => new
                {
                    itemId = i.ItemOrdered.CatalogItemId,
                    quantity = i.Units
                }).ToList()
            };

            string jsonPayload = JsonSerializer.Serialize(orderPayload);
            var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

            // Update this port configuration to match your local running Azure Function environment
            //string functionUrl = "http://localhost:7071/api/OrderItemsReserver";
            string functionUrl = "https://orderitemreserver-aygzf9adfaebfhdm.canadacentral-01.azurewebsites.net/api/OrderItemsReserver";


            HttpResponseMessage response = await client.PostAsync(functionUrl, content);

            if (!response.IsSuccessStatusCode)
            {
                // Captured for local debug output windows during development iterations
                System.Diagnostics.Debug.WriteLine($"Azure Function returned an error status code: {response.StatusCode}");
            }
        }
        catch (System.Exception ex)
        {
            // Safeguard checkout pipeline execution if Azure Function endpoint fails to resolve
            System.Diagnostics.Debug.WriteLine($"Failed to contact OrderItemsReserver: {ex.Message}");
        }
    }
    private async Task SendOrderDeliveryRequestAsync(Order order)
    {
        try
        {
            var client = _httpClientFactory.CreateClient();

            var deliveryPayload = new
            {
                id = Guid.NewGuid().ToString(),

                orderId = order.Id,

                finalPrice = order.OrderItems.Sum(
        i => i.UnitPrice * i.Units),

                shippingAddress = new
                {
                    street = order.ShipToAddress.Street,
                    city = order.ShipToAddress.City,
                    state = order.ShipToAddress.State,
                    country = order.ShipToAddress.Country,
                    zipCode = order.ShipToAddress.ZipCode
                },

                items = order.OrderItems.Select(i => new
                {
                    itemId = i.ItemOrdered.CatalogItemId,
                    quantity = i.Units
                }).ToList()
            };

            string jsonPayload =
                JsonSerializer.Serialize(deliveryPayload);

            System.Diagnostics.Debug.WriteLine($"Sending OrderDeliveryService Payload: {jsonPayload}");

            var content =
                new StringContent(
                    jsonPayload,
                    Encoding.UTF8,
                    "application/json");

            string functionUrl =
                "https://orderdeliveryservice-f3badjh5c5awe9d8.canadacentral-01.azurewebsites.net/api/OrderDeliveryService";

            HttpResponseMessage response =
                await client.PostAsync(
                    functionUrl,
                    content);

            string responseBody =await response.Content.ReadAsStringAsync();
       System.Diagnostics.Debug.WriteLine($"OrderDeliveryService Response: {response.StatusCode}");
      System.Diagnostics.Debug.WriteLine($"OrderDeliveryService Body: {responseBody}");

        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Failed to contact OrderDeliveryService: {ex.Message}");
        }
    }
}
