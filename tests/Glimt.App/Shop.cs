using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Norrsken;

namespace GlimtApp;

public enum Shelf { Top, Bottom }

public record Tag([property: StringLength(5, ErrorMessage = "A tag has at most 5 letters.")] string Name);

/// <param name="Secret">No page reads it, so it must never leave the server.</param>
public record Goods(int Id, string Name, decimal Price, DateOnly Since, Shelf Shelf, long Code, string Secret, IReadOnlyList<Tag> Tags);

public record Label(int Id, [Required(ErrorMessage = "It needs a name.")] string Name, IReadOnlyList<Tag> Tags);

/// <param name="Lines">How many of each.</param>
public record Basket(string? Note, [MinLength(1, ErrorMessage = "The basket is empty.")] List<Line> Lines) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext context) =>
        Lines.Sum(l => l.Count) > 10 ? [new("At most 10 in all.", [nameof(Lines)])] : [];
}

public record Line(int Id, [Range(1, 9, ErrorMessage = "Between 1 and 9.")] int Count);

/// <summary>What the app has as long as it runs.</summary>
public class Stock
{
    public int Disposed;

    public int Canceled;

    public IReadOnlyList<Goods> Goods { get; } =
    [
        new(1, "Coffee & <tea>", 12.50m, new(2026, 12, 1), Shelf.Bottom, 9007199254740993, "hidden", [new("new")]),
        new(2, "Åäö", 0.10m, new(2025, 1, 2), Shelf.Top, 2, "hidden", []),
    ];
}

/// <summary>What the page Calls can call.</summary>
[Server]
public class Shop(Stock stock, ClaimsPrincipal user, HttpContext context) : IAsyncDisposable
{
    public async Task<IReadOnlyList<Goods>> Find(string text, CancellationToken cancellation)
    {
        try
        {
            await Task.Delay(text == "slow" ? 5000 : 1, cancellation);
        }
        catch (OperationCanceledException)
        {
            Interlocked.Increment(ref stock.Canceled);
            throw;
        }

        return [.. stock.Goods.Where(g => g.Name.Contains(text, StringComparison.OrdinalIgnoreCase))];
    }

    public ValueTask<Goods?> Get(int id) => ValueTask.FromResult(stock.Goods.FirstOrDefault(g => g.Id == id));

    /// <summary>The same as another, but with something else.</summary>
    public Task<string> Get(string name) => Task.FromResult($"{name} on {context.Request.Path}");

    public Task<decimal> Price(Basket basket) => Task.FromResult(basket.Lines.Sum(l => l.Count * stock.Goods.First(g => g.Id == l.Id).Price));

    public Task Rename(Label label) => label.Name == "taken" ? throw new ValidationException("The name is taken.") : Task.CompletedTask;

    public Task Check([Range(1, 5, ErrorMessage = "From 1 to 5.")] int number, string? comment) =>
        comment == "crash" ? throw new InvalidOperationException("A secret detail.") : Task.CompletedTask;

    [Authorize]
    public Task<string> Whoami() => Task.FromResult(user.Identity!.Name!);

    /// <summary>No page calls it, so nobody can.</summary>
    public Task<string> Unused() => Task.FromResult("unused");

    public ValueTask DisposeAsync()
    {
        Interlocked.Increment(ref stock.Disposed);
        return ValueTask.CompletedTask;
    }
}
