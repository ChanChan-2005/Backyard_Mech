using Backyard_Mech.Data;
using Backyard_Mech.Models;
using Microsoft.EntityFrameworkCore;
using Stripe.Checkout;

namespace Backyard_Mech.Services;

public static class StripeCheckoutSettlement
{
    // Call inside the shared billing transaction lock. Repeated webhook deliveries are harmless.
    public static async Task ApplyAsync(ApplicationDbContext db, StripeCheckoutAttempt attempt, Session session)
    {
        if (attempt.Status != "Pending") return;
        if (string.IsNullOrWhiteSpace(attempt.SessionId) || session.Id != attempt.SessionId ||
            session.ClientReferenceId != attempt.InvoiceId.ToString() || session.Currency != "cad" ||
            session.AmountTotal != attempt.AmountCents)
            throw new InvalidOperationException($"Stripe session for invoice {attempt.InvoiceId} failed identity or amount verification.");

        if (session.Status == "expired")
        {
            if (session.PaymentStatus != "unpaid")
                throw new InvalidOperationException($"Expired Stripe session for invoice {attempt.InvoiceId} requires reconciliation.");
            if (attempt.IsPos)
            {
                var posInvoice = await db.Invoices.SingleAsync(x => x.InvoiceId == attempt.InvoiceId);
                await StripePosInventory.FinishAsync(db, posInvoice, paid: false);
            }
            attempt.Status = "Expired";
            return;
        }

        if (session.Status != "complete" || session.PaymentStatus != "paid") return;
        var invoice = await db.Invoices.SingleOrDefaultAsync(x => x.InvoiceId == attempt.InvoiceId);
        var paid = await db.Payments.Where(x => x.InvoiceId == attempt.InvoiceId).SumAsync(x => x.Amount ?? 0);
        if (invoice is null || invoice.InvoiceStatus == "Voided" ||
            (invoice.Total ?? 0) - paid != attempt.AmountCents / 100m)
            throw new InvalidOperationException($"Paid Stripe session for invoice {attempt.InvoiceId} requires reconciliation.");

        PartTransaction? posHold = null;
        if (attempt.IsPos)
        {
            posHold = await db.PartTransactions.AsNoTracking().FirstOrDefaultAsync(x =>
                x.TransactionType == "POS Hold" && x.Notes == StripePosInventory.HoldNote(invoice.InvoiceId));
            await StripePosInventory.FinishAsync(db, invoice, paid: true);
        }
        var payment = new Payment
        {
            InvoiceId = invoice.InvoiceId,
            Amount = attempt.AmountCents / 100m,
            AmountTendered = 0,
            ChangeGiven = 0,
            PaymentMethod = "Stripe",
            ReferenceNumber = session.PaymentIntentId ?? session.Id,
            PaidUtc = DateTime.UtcNow,
            ReceivedByUserId = posHold?.PerformedByUserId,
            ReceivedByName = posHold?.PerformedByName ?? "Stripe Checkout",
            Notes = attempt.IsPos ? "Parts POS Stripe Checkout card payment" : "Stripe Checkout card payment"
        };
        db.Payments.Add(payment);
        await db.SaveChangesAsync();
        payment.ReceiptNumber = $"RCP-{invoice.InvoiceNumber}-{payment.PaymentId:0000}";
        invoice.InvoiceStatus = "Paid";
        invoice.PaidUtc = DateTime.UtcNow;
        attempt.Status = "Paid";
    }
}
