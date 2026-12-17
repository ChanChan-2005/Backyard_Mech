using Backyard_Mech.Data;
using Backyard_Mech.Models;
using Microsoft.EntityFrameworkCore;

namespace Backyard_Mech.Services;

public static class StripePosInventory
{
    public static string HoldNote(int invoiceId) => $"Stripe POS hold {invoiceId}";

    public static async Task FinishAsync(ApplicationDbContext db, Invoice invoice, bool paid)
    {
        var lines = await db.InvoiceLineItems.Where(x => x.InvoiceId == invoice.InvoiceId).ToListAsync();
        var holds = await db.PartTransactions
            .Where(x => x.TransactionType == "POS Hold" && x.Notes == HoldNote(invoice.InvoiceId))
            .ToListAsync();
        if (lines.Count == 0 || lines.Count != holds.Count ||
            lines.Any(line => line.SourceType != "POS Part" || line.SourceId is null || line.Quantity is null ||
                holds.Count(hold => hold.PartId == line.SourceId && hold.Quantity == line.Quantity) != 1))
            throw new InvalidOperationException($"Stripe POS inventory hold for invoice {invoice.InvoiceId} needs reconciliation.");

        if (paid)
        {
            foreach (var hold in holds)
            {
                hold.TransactionType = "Sold";
                hold.Notes = $"Parts POS invoice {invoice.InvoiceNumber}";
            }
        }
        else
        {
            var ids = holds.Select(x => x.PartId!.Value).ToArray();
            var parts = await db.Parts.Where(x => ids.Contains(x.PartId)).ToDictionaryAsync(x => x.PartId);
            if (holds.Any(hold => !parts.ContainsKey(hold.PartId!.Value)))
                throw new InvalidOperationException($"Stripe POS part for invoice {invoice.InvoiceId} is missing.");
            foreach (var hold in holds)
            {
                parts[hold.PartId!.Value].QuantityOnHand = checked(parts[hold.PartId.Value].QuantityOnHand + hold.Quantity!.Value);
                hold.TransactionType = "POS Hold Released";
                hold.Notes = $"Released Stripe POS hold for invoice {invoice.InvoiceNumber}";
            }
            invoice.InvoiceStatus = "Voided";
            invoice.PaidUtc = null;
        }
    }
}
