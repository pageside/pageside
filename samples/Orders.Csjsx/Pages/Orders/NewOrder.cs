using System.ComponentModel.DataAnnotations;
using Pageside;

namespace Orders;

[Page("Orders/New")]
public record OrdersNew(DateOnly Today, IReadOnlyList<string> Customers);

/// <summary>What the form for a new order fills in. The server checks the rules.</summary>
public record NewOrder(
    [Required(ErrorMessage = "Välj en kund.")] string Customer,
    [Required(ErrorMessage = "Skriv en summa.")]
    [Range(0.0, 1_000_000.0, ErrorMessage = "Summan måste vara mellan 0 och 1 000 000 kr.")] decimal? Total,
    DateOnly Placed,
    [StringLength(200, ErrorMessage = "Noteringen får ha högst 200 tecken.")] string? Note);
