using Backyard_Mech.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Stripe;
using Stripe.Checkout;

namespace Backyard_Mech.Controllers;

public partial class OwnerController
{
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> StartStripeCheckout(int invoiceId, [FromServices] IConfiguration configuration)
    {
        var secret = configuration["Stripe:SecretKey"];
        var publicUrl = configuration["Stripe:PublicBaseUrl"];
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(configuration["Stripe:WebhookSecret"]) ||
            !Uri.TryCreate(publicUrl, UriKind.Absolute, out var publicUri) ||
            (publicUri.Scheme != Uri.UriSchemeHttps && !(publicUri.Scheme == Uri.UriSchemeHttp && publicUri.IsLoopback)) ||
            publicUri.AbsolutePath != "/" || publicUri.Query.Length > 0 || publicUri.Fragment.Length > 0)
        {
            TempData["OwnerMessage"] = "Stripe needs a secret key, webhook secret, and public base URL.";
            TempData["OwnerMessageTone"] = "error";
            return RedirectToAction(nameof(InvoiceDetails), new { id = invoiceId });
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        await _dbContext.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r = sys.sp_getapplock @Resource=N'BackyardMech.RepairWorkflow', @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r < 0 THROW 51000, 'Workflow busy. Please retry.', 1;");
        var invoice = await _dbContext.Invoices.AsNoTracking().FirstOrDefaultAsync(x => x.InvoiceId == invoiceId);
        if (invoice is null) return NotFound();
        if (invoice.InvoiceStatus == "Voided") return BadRequest("This invoice is voided.");
        if (invoice.WorkOrderId.HasValue && await _dbContext.WorkOrders.AnyAsync(x => x.WorkOrderId == invoice.WorkOrderId && x.ReleasedUtc != null))
            return BadRequest("Payments are locked for this invoice.");

        var paid = await _dbContext.Payments.Where(x => x.InvoiceId == invoiceId).SumAsync(x => x.Amount ?? 0);
        var balance = (invoice.Total ?? 0) - paid;
        if (balance < 0.50m || balance > 999999.99m) return BadRequest("The CAD balance must be between $0.50 and $999,999.99 for Stripe Checkout.");
        if (await _dbContext.StripeCheckoutAttempts.AnyAsync(x => x.InvoiceId == invoiceId && x.Status == "Pending"))
            return BadRequest("A Stripe checkout is already pending for this invoice.");

        var attempt = new StripeCheckoutAttempt
        {
            InvoiceId = invoiceId,
            AmountCents = checked((long)(balance * 100m)),
            CreatedUtc = DateTime.UtcNow
        };
        _dbContext.StripeCheckoutAttempts.Add(attempt);
        try { await _dbContext.SaveChangesAsync(); await transaction.CommitAsync(); }
        catch (DbUpdateException) { return Conflict("A Stripe checkout is already pending for this invoice."); }

        try
        {
            var service = new SessionService(new StripeClient(secret));
            var baseUrl = publicUri!.ToString().TrimEnd('/');
            var session = await service.CreateAsync(new SessionCreateOptions
            {
                Mode = "payment",
                AllowedPaymentMethodTypes = new List<string> { "card" },
                ClientReferenceId = invoiceId.ToString(),
                SuccessUrl = $"{baseUrl}{Url.Action(nameof(StripeCheckoutReturn), "Owner", new { id = invoiceId })}",
                CancelUrl = $"{baseUrl}{Url.Action(nameof(InvoiceDetails), "Owner", new { id = invoiceId })}",
                LineItems = new List<SessionLineItemOptions>
                {
                    new() { Quantity = 1, PriceData = new SessionLineItemPriceDataOptions
                    {
                        Currency = "cad", UnitAmount = attempt.AmountCents,
                        ProductData = new SessionLineItemPriceDataProductDataOptions { Name = $"Invoice {invoice.InvoiceNumber ?? invoiceId.ToString()}" }
                    } }
                }
            }, new RequestOptions { IdempotencyKey = $"invoice-checkout-{attempt.StripeCheckoutAttemptId}" });
            attempt.SessionId = session.Id;
            attempt.ExpiresUtc = session.ExpiresAt;
            await _dbContext.SaveChangesAsync();
            return Redirect(session.Url);
        }
        catch (StripeException)
        {
            attempt.Status = "Failed";
            await _dbContext.SaveChangesAsync();
            TempData["OwnerMessage"] = "Stripe Checkout could not be started. Please try again.";
            TempData["OwnerMessageTone"] = "error";
            return RedirectToAction(nameof(InvoiceDetails), new { id = invoiceId });
        }
    }

    [HttpGet]
    public IActionResult StripeCheckoutReturn(int id)
    {
        TempData["OwnerMessage"] = "Checkout finished. Your payment will appear once Stripe confirms it.";
        return RedirectToAction(nameof(InvoiceDetails), new { id });
    }
}
