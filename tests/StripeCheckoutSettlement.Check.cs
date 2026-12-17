using Backyard_Mech.Data;
using Backyard_Mech.Models;
using Backyard_Mech.Services;
using Microsoft.EntityFrameworkCore;
using Stripe.Checkout;

internal static class StripeCheckoutSettlementChecks
{
public static async Task RunAsync()
{
    await VerifyInvoiceLifecycleAsync();
    await VerifyPosExpirationAsync();
    Console.WriteLine("Stripe checkout settlement checks passed.");
}

static Session SessionFor(int invoiceId, string status, string paymentStatus, long amount = 2500) => new()
{
    Id = "cs_test_local",
    ClientReferenceId = invoiceId.ToString(),
    Currency = "cad",
    AmountTotal = amount,
    Status = status,
    PaymentStatus = paymentStatus,
    PaymentIntentId = "pi_test_local"
};

static async Task VerifyInvoiceLifecycleAsync()
{
    var options = new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase($"stripe-settlement-{Guid.NewGuid()}").Options;
    await using var db = new ApplicationDbContext(options);
    var invoice = new Invoice { InvoiceId = 21, InvoiceNumber = "INV-21", Total = 25m, InvoiceStatus = "Issued" };
    var attempt = new StripeCheckoutAttempt { InvoiceId = 21, SessionId = "cs_test_local", AmountCents = 2500, Status = "Pending" };
    db.Invoices.Add(invoice);
    db.StripeCheckoutAttempts.Add(attempt);
    await db.SaveChangesAsync();

    await StripeCheckoutSettlement.ApplyAsync(db, attempt, SessionFor(21, "open", "unpaid"));
    if (attempt.Status != "Pending" || await db.Payments.AnyAsync()) throw new Exception("Open checkout was settled.");

    try
    {
        await StripeCheckoutSettlement.ApplyAsync(db, attempt, SessionFor(21, "expired", "unpaid", amount: 2400));
        throw new Exception("Mismatched amount was accepted.");
    }
    catch (InvalidOperationException) { }
    if (attempt.Status != "Pending") throw new Exception("Mismatched checkout changed state.");

    await StripeCheckoutSettlement.ApplyAsync(db, attempt, SessionFor(21, "complete", "paid"));
    await db.SaveChangesAsync();
    await StripeCheckoutSettlement.ApplyAsync(db, attempt, SessionFor(21, "complete", "paid"));
    await db.SaveChangesAsync();
    if (attempt.Status != "Paid" || invoice.InvoiceStatus != "Paid" || await db.Payments.CountAsync() != 1)
        throw new Exception("Paid checkout was not settled exactly once.");
}

static async Task VerifyPosExpirationAsync()
{
    var options = new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase($"stripe-pos-expiration-{Guid.NewGuid()}").Options;
    await using var db = new ApplicationDbContext(options);
    var invoice = new Invoice { InvoiceId = 22, InvoiceNumber = "INV-22", Total = 25m, InvoiceStatus = "Issued" };
    var attempt = new StripeCheckoutAttempt { InvoiceId = 22, SessionId = "cs_test_local", AmountCents = 2500, Status = "Pending", IsPos = true };
    db.Invoices.Add(invoice);
    db.StripeCheckoutAttempts.Add(attempt);
    db.Parts.Add(new Part { PartId = 2, QuantityOnHand = 6 });
    db.InvoiceLineItems.Add(new InvoiceLineItem { InvoiceId = 22, SourceType = "POS Part", SourceId = 2, Quantity = 2 });
    db.PartTransactions.Add(new PartTransaction { PartId = 2, Quantity = 2, TransactionType = "POS Hold", Notes = StripePosInventory.HoldNote(22) });
    await db.SaveChangesAsync();

    await StripeCheckoutSettlement.ApplyAsync(db, attempt, SessionFor(22, "expired", "unpaid"));
    await db.SaveChangesAsync();
    if (attempt.Status != "Expired" || invoice.InvoiceStatus != "Voided" ||
        (await db.Parts.SingleAsync()).QuantityOnHand != 8 || await db.Payments.AnyAsync())
        throw new Exception("Expired POS checkout did not restore stock without payment.");
}
}
