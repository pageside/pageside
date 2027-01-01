using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Pageside;

namespace Orders;

/// <summary>What the page can do on the server. Each call is a request, and what is not valid never gets here.</summary>
// Nobody signs in to this sample. An app where they do should have [Authorize] here instead.
[Server, AllowAnonymous]
public class OrderActions(OrderStore store)
{
    public Task SetTotal(int id, [Range(0.0, 1_000_000.0, ErrorMessage = "Summan måste vara mellan 0 och 1 000 000 kr.")] decimal total) =>
        Change(id, order => order with { Total = total });

    public Task SetNote(int id, [StringLength(200, ErrorMessage = "Noteringen får ha högst 200 tecken.")] string note) =>
        Change(id, order => order with { Note = note == "" ? null : note });

    public Task Add(NewOrder order) =>
        store.Add(order.Customer, order.Total!.Value, order.Placed, order.Note)
            ? Task.CompletedTask
            : throw new ValidationException(
                new ValidationResult("Kunden har redan en order med det datumet.", [nameof(order.Placed)]), null, null);

    private Task Change(int id, Func<OrderRow, OrderRow> change) =>
        store.Change(id, change) ? Task.CompletedTask : throw new ValidationException("Ordern finns inte längre.");
}
