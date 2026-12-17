using Backyard_Mech.Data;
using Backyard_Mech.Models;
using Backyard_Mech.Services;
using Microsoft.EntityFrameworkCore;

await VerifyAsync(paid: true);
await VerifyAsync(paid: false);
await VerifyMismatchAsync();
await StripeCheckoutSettlementChecks.RunAsync();
Console.WriteLine("Stripe POS inventory checks passed.");

static async Task VerifyAsync(bool paid)
{
    var options = new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase($"stripe-pos-{Guid.NewGuid()}").Options;
    await using var db = new ApplicationDbContext(options);
    var invoice = new Invoice { InvoiceId = 17, InvoiceNumber = "INV-TEST", InvoiceStatus = "Issued", Total = 25m };
    db.Invoices.Add(invoice);
    db.Parts.Add(new Part { PartId = 3, Name = "Test part", QuantityOnHand = 6 });
    db.InvoiceLineItems.Add(new InvoiceLineItem { InvoiceId = 17, SourceType = "POS Part", SourceId = 3, Quantity = 2 });
    db.PartTransactions.Add(new PartTransaction
    {
        PartId = 3, TransactionType = "POS Hold", Quantity = 2,
        Notes = StripePosInventory.HoldNote(17)
    });
    await db.SaveChangesAsync();
    db.ChangeTracker.Clear();

    invoice = await db.Invoices.SingleAsync();
    await StripePosInventory.FinishAsync(db, invoice, paid);
    await db.SaveChangesAsync();
    db.ChangeTracker.Clear();
    var part = await db.Parts.SingleAsync();
    var hold = await db.PartTransactions.SingleAsync();
    invoice = await db.Invoices.SingleAsync();
    if (part.QuantityOnHand != (paid ? 6 : 8) ||
        hold.TransactionType != (paid ? "Sold" : "POS Hold Released") ||
        invoice.InvoiceStatus != (paid ? "Issued" : "Voided"))
        throw new Exception($"Incorrect Stripe POS {(paid ? "payment" : "expiration")} transition.");
}

static async Task VerifyMismatchAsync()
{
    var options = new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase($"stripe-pos-mismatch-{Guid.NewGuid()}").Options;
    await using var db = new ApplicationDbContext(options);
    var invoice = new Invoice { InvoiceId = 18, InvoiceNumber = "INV-MISMATCH", InvoiceStatus = "Issued" };
    db.Invoices.Add(invoice);
    db.Parts.Add(new Part { PartId = 4, QuantityOnHand = 6 });
    db.InvoiceLineItems.Add(new InvoiceLineItem { InvoiceId = 18, SourceType = "POS Part", SourceId = 4, Quantity = 2 });
    db.PartTransactions.Add(new PartTransaction
    {
        PartId = 4, TransactionType = "POS Hold", Quantity = 1,
        Notes = StripePosInventory.HoldNote(18)
    });
    await db.SaveChangesAsync();
    try
    {
        await StripePosInventory.FinishAsync(db, invoice, paid: true);
        throw new Exception("Mismatched stock hold was accepted.");
    }
    catch (InvalidOperationException)
    {
        // Reconciliation must stop before applying a payment or changing stock.
    }
}
