using Norrsken;
using Orders;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddNorrsken();
builder.Services.AddSingleton<OrderStore>();

var app = builder.Build();
// The pages are in Swedish. It also decides how numbers and dates are written, both on the server and in the browser.
app.UseRequestLocalization("sv");
app.UseNorrsken();
app.MapServerCalls();
app.MapBrowserErrors();

app.MapPage("/orders", (OrderStore store) => new OrdersIndex(store.GetOrders()));
app.MapPage("/orders/new", (OrderStore store) =>
    new OrdersNew(DateOnly.FromDateTime(DateTime.Today), [.. store.GetCustomers().Select(c => c.Name)]));
app.MapPage("/components", (OrderStore store) => new ComponentsIndex(store.GetCustomers()));

app.Run();
