using Orders;
using Pageside;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddPageside();
builder.Services.AddSingleton<OrderStore>();

var app = builder.Build();
// The pages are in Swedish. It also decides how numbers and dates are written, both on the server and in the browser.
app.UseRequestLocalization("sv");
app.UsePageside();
app.MapServerCalls();
app.MapBrowserErrors();

// Only the server has the page, but for the search on it.
app.MapPage("/", (OrderStore store) => new HomeIndex(store.GetOrders()));
// All of these are in the browser too.
app.MapPage("/orders", (OrderStore store) => new OrdersIndex(store.GetOrders()));
app.MapPage("/orders/new", (OrderStore store) =>
    new OrdersNew(DateOnly.FromDateTime(DateTime.Today), [.. store.GetCustomers().Select(c => c.Name)]));
app.MapPage("/components", (OrderStore store) => new ComponentsIndex(store.GetCustomers()));
// Only the server has the page, so it comes without JavaScript.
app.MapPage("/orders/{id:int}", (OrderStore store, int id) =>
    store.GetOrders().FirstOrDefault(o => o.Id == id) is { } order ? (object)new OrdersDetails(order) : Results.NotFound());

app.Run();
