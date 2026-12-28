using Pageside;

namespace Orders;

public enum OrderStatus { New, Shipped }

public record OrderRow(int Id, string Customer, decimal Total, OrderStatus Status, DateOnly Placed, string? Note);

[Page("Home/Index")]
public record HomeIndex(IReadOnlyList<OrderRow> Orders);

[Page("Orders/Index")]
public record OrdersIndex(IReadOnlyList<OrderRow> Orders);

[Page("Orders/Details")]
public record OrdersDetails(OrderRow Order);

public record Customer(string Id, string Name, string City);

[Page("Components/Index")]
public record ComponentsIndex(IReadOnlyList<Customer> Customers);

/// <summary>Stands in for a database.</summary>
public class OrderStore
{
    private readonly List<OrderRow> _orders =
    [
        new(1, "Åkessons Bageri", 1250.50m, OrderStatus.Shipped, new(2026, 12, 1), "Lämnas vid lastkajen"),
        new(2, "Fjäll & Friluft", 8990m, OrderStatus.Shipped, new(2026, 12, 4), null),
        new(3, "Norrlands Trä", 430m, OrderStatus.New, new(2026, 12, 15), "Ring före leverans"),
        new(4, "Östersunds Cykel", 2199m, OrderStatus.New, new(2026, 12, 18), null),
    ];

    private readonly Customer[] _customers =
    [
        new("k1", "Åkessons Bageri", "Luleå"),
        new("k2", "Boda Bygg", "Umeå"),
        new("k3", "Fjäll & Friluft", "Åre"),
        new("k4", "Gävle Glas", "Gävle"),
        new("k5", "Norrlands Trä", "Sundsvall"),
        new("k6", "Norrskenets Café", "Kiruna"),
        new("k7", "Skellefte Skor", "Skellefteå"),
        new("k8", "Östersunds Cykel", "Östersund"),
    ];

    public IReadOnlyList<OrderRow> GetOrders()
    {
        lock (_orders)
        {
            return [.. _orders];
        }
    }

    /// <summary>Changes an order, and tells whether it is there.</summary>
    public bool Change(int id, Func<OrderRow, OrderRow> change)
    {
        lock (_orders)
        {
            var i = _orders.FindIndex(o => o.Id == id);
            if (i < 0)
            {
                return false;
            }

            _orders[i] = change(_orders[i]);
            return true;
        }
    }

    /// <summary>Adds an order, unless the customer already has one from the same day.</summary>
    public bool Add(string customer, decimal total, DateOnly placed, string? note)
    {
        lock (_orders)
        {
            if (_orders.Exists(o => o.Customer == customer && o.Placed == placed))
            {
                return false;
            }

            _orders.Add(new(_orders.Max(o => o.Id) + 1, customer, total, OrderStatus.New, placed, note));
            return true;
        }
    }

    public IReadOnlyList<Customer> GetCustomers() => _customers;
}
