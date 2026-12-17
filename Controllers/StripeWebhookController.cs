using Backyard_Mech.Data;
using Backyard_Mech.Models;
using Backyard_Mech.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Stripe;
using Stripe.Checkout;

namespace Backyard_Mech.Controllers;

[ApiController]
[Route("stripe/webhook")]
public sealed class StripeWebhookController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly IConfiguration _configuration;
    private readonly ILogger<StripeWebhookController> _logger;

    public StripeWebhookController(ApplicationDbContext db, IConfiguration configuration, ILogger<StripeWebhookController> logger)
    {
        _db = db;
        _configuration = configuration;
        _logger = logger;
    }

    [HttpPost]
    public async Task<IActionResult> Post()
    {
        var webhookSecret = _configuration["Stripe:WebhookSecret"];
        if (string.IsNullOrWhiteSpace(webhookSecret)) return StatusCode(503);
        using var reader = new StreamReader(Request.Body);
        var json = await reader.ReadToEndAsync();
        Event stripeEvent;
        try
        {
            stripeEvent = EventUtility.ConstructEvent(json, Request.Headers["Stripe-Signature"], webhookSecret);
        }
        catch (Exception ex) when (ex is StripeException or ArgumentException)
        {
            _logger.LogWarning("Rejected Stripe webhook with invalid signature or payload.");
            return BadRequest();
        }

        if (stripeEvent.Data.Object is not Session session) return Ok();
        if (stripeEvent.Type is not ("checkout.session.completed" or "checkout.session.expired")) return Ok();

        await using var transaction = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        await _db.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r = sys.sp_getapplock @Resource=N'BackyardMech.RepairWorkflow', @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r < 0 THROW 51000, 'Workflow busy. Please retry.', 1;");
        var attempt = await _db.StripeCheckoutAttempts.SingleOrDefaultAsync(x => x.SessionId == session.Id);
        if (attempt is null)
        {
            _logger.LogWarning("Ignoring Stripe session {SessionId} without a local checkout attempt.", session.Id);
            return Ok();
        }
        if (attempt.Status != "Pending") return Ok();
        try { await StripeCheckoutSettlement.ApplyAsync(_db, attempt, session); }
        catch (InvalidOperationException error)
        {
            _logger.LogError(error, "Stripe session {SessionId} needs reconciliation.", session.Id);
            return StatusCode(500);
        }
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return Ok();
    }
}
