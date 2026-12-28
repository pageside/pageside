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

app.MapPage("/orders", (OrderStore store) => new OrdersIndex(store.GetOrders()));
app.MapPage("/components", (OrderStore store) => new ComponentsIndex(store.GetCustomers()));

app.Run();
