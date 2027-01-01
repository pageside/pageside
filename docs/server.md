# Calling the server from C#

A page gets what it shows from its endpoint. This is about what happens after that: saving something, searching, or sending a form
without loading the page again.

It is for components marked `[Client]`, or a page whose method `Page` is marked. [What the browser gets](rendering.md) explains the
mark. In React, you use `fetch` and ordinary endpoints instead.

There are three ways:

- [Methods of your own](#methods-of-your-own), when the page and the server belong together. This is the simplest one.
- [Forms](#forms), when the server should check what is filled in.
- [`HttpClient`](#httpclient), for an API that you already have.

A form can also be an ordinary `<form method="post" action="/orders">` to an endpoint, on a page without JavaScript. Then you take care
of the [antiforgery token](https://learn.microsoft.com/aspnet/core/security/anti-request-forgery#antiforgery-with-minimal-apis)
yourself.

## Methods of your own

Mark a class with `[Server]` and take it as a parameter of `Page`. The methods run on the server when the page calls them, and you
write no endpoint.

```csharp
// Pages/Orders/OrderActions.cs
[Server]
public class OrderActions(OrderStore store)
{
    public Task SetTotal(int id, [Range(0.0, 1_000_000.0, ErrorMessage = "Invalid total.")] decimal total) => …
}

// Pages/Orders/Index.csjsx
public static View Page(OrdersIndex model, OrderActions actions) =>
    <main>
        <h1>Orders</h1>
        <OrderList orders={model.Orders} actions={actions} />
    </main>;

[Client]
static View OrderList(IReadOnlyList<Order> orders, OrderActions actions)
{
    var error = Signal("");
    async Task Save(int id, decimal total)
    {
        try { await actions.SetTotal(id, total); }
        catch (HttpRequestException e) { error.Value = e.Message; }
    }
    …
}

// Program.cs
app.MapServerCalls();
```

**Protect the methods.** Anyone who can reach the app can call them with any values, and what protects the page doesn't protect
them. Put `[Authorize]` on the class or the method, and check that the user may change the very order that `id` points to. Pageside
stops calls from other websites, and methods that no page calls can't be reached.

During development, the log lists the methods that anyone can call when the app starts. Put `[AllowAnonymous]` on those that are meant for
everyone, and they are left out. So are all of them if the app has a `FallbackPolicy`.

A class can inherit methods from another class marked `[Server]`. What is on the class that the page uses, such as `[Authorize]`, then
applies to those methods too. If a page also uses the other class, only what is on that one applies there.

- Attributes such as `[Range]` and `[Required]` are checked before the method runs, inside objects and lists too. The answer has at
  most 200 errors. Throw a `ValidationException` for what you check yourself.
- An error becomes an `HttpRequestException` in the page. When a value isn't valid, `StatusCode` is 400 and `Message` is the text
  from the attribute. Otherwise `Message` only says which status code it was.
- Each call gets a new object. The constructor gets the app's services, and `ClaimsPrincipal` or `HttpContext` if it wants them.
- The method must return a `Task`. Only what the page reads in the answer is sent to the browser. An object that the page sends
  back to the server must be whole, so then all its properties are sent.
- Other attributes, such as `[EnableRateLimiting]`, work as on an endpoint. `app.MapServerCalls().RequireAuthorization()` applies
  to all methods.

## Forms

A form is sent to a method on the server, and what the server says is wrong is shown at the right field.

```csharp
public record NewOrder(
    [Required(ErrorMessage = "Choose a customer.")] string Customer,
    [Required(ErrorMessage = "Enter a total.")] decimal? Total);

// In the class OrderActions
public Task Add(NewOrder order) => …

// Pages/Orders/New.csjsx
var form = Form(new NewOrder("", null), "It could not be saved. Try again.");
var total = form.Field(order => order.Total);
…
<form {...form.Element(actions.Add)}>
    <label {...total.Label}>Total</label>
    <input {...total.Input} step="0.01" />
    <p {...total.Error}>{total.Message}</p>
    …
    <p {...form.Error}>{form.Message}</p>
    <button>{form.IsSending ? "Saving…" : "Save"}</button>
</form>
```

`Form` is given what the fields start with, and what the user reads when the server doesn't answer or something else goes wrong.
The whole example is on `/orders/new` in the sample app, in [`New.csjsx`](../samples/Orders.CSharp/Pages/Orders/New.csjsx).

- The first field with an error gets the focus, and the error is connected to the field for screen readers. It goes away when the
  field is changed. Errors that belong to no field on the page end up in `form.Message`.
- The type of the field comes from the property. A `decimal` becomes a field for numbers, a `DateOnly` a date and a `bool` a
  checkbox. `Input` also fits on `<select>` and `<textarea>`. Attributes that you write on the element yourself take precedence.
- Use a type that can be null, such as `decimal?`, for a field that starts empty. A `decimal` must always be filled in, and the
  browser says so in its own way.
- The browser checks rules in the HTML, such as `required` and `maxlength`, before anything is sent. The server always checks the
  rules in C#.
- If the method finds an error itself, it throws a `ValidationException` with the name of the property:
  `new ValidationException(new ValidationResult("There is no such customer.", [nameof(order.Customer)]), null, null)`.
- Give `Element` a method of your own if something should happen afterwards. `form.Reset()` fills in what the form started with.
  With `form.Value` and `total.Value` you read and change what is in the fields.
- Catch `HttpRequestException` in that method when you want to say something in particular, such as that the user has been signed
  out.
- You can just as well send to an API with `HttpClient`. Call `EnsureSuccessStatusCode`, and the errors from
  `Results.ValidationProblem` are shown at the fields.
- The form needs JavaScript. What is sent before the page is ready is kept, and sent when it is.
- Radio buttons, files and fields for the rows of a list have no support of their own yet.

## HttpClient

For APIs that you already have, take an `HttpClient` as a parameter of `Page`, and give it to the component:

```csharp
[Client]
static View Rates(HttpClient http)
…
var rates = await http.GetFromJsonAsync<List<Rate>>("/api/rates");
using var answer = await http.PostAsJsonAsync("/api/orders", order);
```

- There are `GetFromJsonAsync`, `GetStringAsync`, `GetAsync`, `PostAsJsonAsync`, `PutAsJsonAsync`, `PatchAsJsonAsync`,
  `DeleteAsync` and `ReadFromJsonAsync`, with the address as text. There are no headers of your own and no files yet.
- The browser makes the call. The user is signed in when it goes to your own app, and other servers must allow the page with CORS.
- JSON is read and written as with `JsonSerializerOptions.Web`, and `decimal` and `long` are exact. `[JsonPropertyName]`,
  `[JsonIgnore]` and `JsonStringEnumConverter` on an enum are followed, but no other converters.
- A `DateTime` in a page doesn't know whether it is in UTC. Use `DateTimeOffset` when it matters.

## Waiting for an answer

This searches while the user types:

```csharp
Effect(async cancellation =>
{
    var text = filter.Value;
    await Task.Delay(300, cancellation);
    found.Value = await actions.Search(text, cancellation);
});
```

- When `filter` changes, what is going on is canceled, on the server too. So here the page waits until the user stops typing, and
  an old answer never replaces a newer one.
- An `Effect` runs again when something changes that it read before its first `await`. Call `OnCleanup` before that too.
- A page can't wait while it is being rendered. Get what should show from the start in the endpoint.
- Show that something is going on with a `Signal<bool>`, as in [`Waiting.csjsx`](../tests/Csjsx.App/Pages/Waiting.csjsx).

## Next

- [Components](components.md): menus, dialogs, lists and tables.
- [In production](production.md): what happens to pages that are open when you replace the app, and Content-Security-Policy.
