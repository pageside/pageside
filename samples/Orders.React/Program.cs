using System.Text.Json;
using System.Text.Json.Serialization;
using Orders;
using Pageside;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddPageside(options => options.Language = "sv");
builder.Services.AddPagesideJavaScript();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
builder.Services.AddSingleton<OrderStore>();

var app = builder.Build();
app.UsePageside();
app.MapBrowserErrors();

// Only the server has the page, but for the search on it.
app.MapPage("/", (OrderStore store) => new HomeIndex(store.GetOrders()));
// All of these are in the browser too.
app.MapPage("/orders", (OrderStore store) => new OrdersIndex(store.GetOrders()));
app.MapPage("/components", (OrderStore store) => new ComponentsIndex(store.GetCustomers()));
// Only the server has the page, so it comes without JavaScript.
app.MapPage("/orders/{id:int}", (OrderStore store, int id) =>
    store.GetOrders().FirstOrDefault(o => o.Id == id) is { } order ? (object)new OrdersDetails(order) : Results.NotFound());

app.Run();
