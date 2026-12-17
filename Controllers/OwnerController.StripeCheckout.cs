using Backyard_Mech.Models;
using Backyard_Mech.Services;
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
        var configurationError = StripeConfigurationError(configuration, out var secret, out var publicUri);
        if (configurationError is not null)
        {
            TempData["OwnerMessage"] = configurationError;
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

    private static string? StripeConfigurationError(IConfiguration configuration, out string secret, out Uri? publicUri)
    {
        secret = configuration["Stripe:SecretKey"] ?? "";
        publicUri = null;
        if (string.IsNullOrWhiteSpace(secret)) return "Stripe secret key is missing on this server (Stripe__SecretKey).";
        if (string.IsNullOrWhiteSpace(configuration["Stripe:WebhookSecret"]))
            return "Stripe webhook secret is missing on this server (Stripe__WebhookSecret).";
        if (!Uri.TryCreate(configuration["Stripe:PublicBaseUrl"], UriKind.Absolute, out publicUri) ||
            (publicUri.Scheme != Uri.UriSchemeHttps && !(publicUri.Scheme == Uri.UriSchemeHttp && publicUri.IsLoopback)) ||
            publicUri.AbsolutePath != "/" || publicUri.Query.Length > 0 || publicUri.Fragment.Length > 0)
            return "Stripe public base URL must be your website's HTTPS origin (Stripe__PublicBaseUrl).";
        return null;
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> CancelStripeCheckout(int invoiceId, [FromServices] IConfiguration configuration) =>
        CancelStripeAttemptAsync(invoiceId, isPos: false, configuration);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> CancelStripePosCheckout(int invoiceId, [FromServices] IConfiguration configuration) =>
        CancelStripeAttemptAsync(invoiceId, isPos: true, configuration);

    private async Task<IActionResult> CancelStripeAttemptAsync(int invoiceId, bool isPos, IConfiguration configuration)
    {
        IActionResult Return() => isPos
            ? RedirectToAction(nameof(PartsPos))
            : RedirectToAction(nameof(InvoiceDetails), new { id = invoiceId });

        var attempt = await _dbContext.StripeCheckoutAttempts.AsNoTracking()
            .FirstOrDefaultAsync(x => x.InvoiceId == invoiceId && x.IsPos == isPos && x.Status == "Pending");
        if (attempt is null)
        {
            TempData["OwnerMessage"] = "Stripe checkout has already been resolved. Refresh the payment status.";
            return Return();
        }
        if (string.IsNullOrWhiteSpace(attempt.SessionId) || string.IsNullOrWhiteSpace(configuration["Stripe:SecretKey"]))
        {
            TempData["OwnerMessage"] = "Stripe checkout could not be verified. Payment options remain locked; contact support.";
            TempData["OwnerMessageTone"] = "error";
            return Return();
        }

        try
        {
            var service = new SessionService(new StripeClient(configuration["Stripe:SecretKey"]));
            var session = await service.GetAsync(attempt.SessionId);
            if (session.Status == "open" && session.PaymentStatus == "unpaid")
            {
                try
                {
                    session = await service.ExpireAsync(attempt.SessionId, new SessionExpireOptions(),
                        new RequestOptions { IdempotencyKey = $"cancel-checkout-{attempt.StripeCheckoutAttemptId}" });
                }
                catch (StripeException)
                {
                    // The customer may have completed Checkout while expiration was requested.
                    session = await service.GetAsync(attempt.SessionId);
                }
            }

            await using var transaction = await _dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            await _dbContext.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r = sys.sp_getapplock @Resource=N'BackyardMech.RepairWorkflow', @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r < 0 THROW 51000, 'Workflow busy. Please retry.', 1;");
            var current = await _dbContext.StripeCheckoutAttempts.SingleAsync(x => x.StripeCheckoutAttemptId == attempt.StripeCheckoutAttemptId);
            await StripeCheckoutSettlement.ApplyAsync(_dbContext, current, session);
            await _dbContext.SaveChangesAsync();
            await transaction.CommitAsync();

            TempData["OwnerMessage"] = current.Status switch
            {
                "Expired" => "Unpaid Stripe checkout canceled. Payment options are available again.",
                "Paid" => "Stripe already confirmed this payment; it has been recorded once.",
                _ => "Stripe is still processing this checkout. Payment options remain locked."
            };
        }
        catch (Exception error)
        {
            HttpContext.RequestServices.GetRequiredService<ILogger<OwnerController>>()
                .LogError(error, "Could not reconcile Stripe checkout {AttemptId}", attempt.StripeCheckoutAttemptId);
            TempData["OwnerMessage"] = "Stripe checkout could not be safely canceled or verified. Payment options remain locked; retry or contact support.";
            TempData["OwnerMessageTone"] = "error";
        }
        return Return();
    }

    [HttpGet]
    public IActionResult StripeCheckoutReturn(int id)
    {
        TempData["OwnerMessage"] = "Checkout finished. Your payment will appear once Stripe confirms it.";
        return RedirectToAction(nameof(InvoiceDetails), new { id });
    }
}
