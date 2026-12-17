# Stripe Checkout for invoice payments

The invoice details page offers **Pay with Stripe** for unpaid CAD balances of at least CA$0.50. The app creates a hosted, card-only Stripe Checkout session for the current balance. A signed webhook records the payment and marks the invoice paid. The browser return does not record a payment.

Parts POS also has a **Stripe** payment method. Selecting it and completing the sale opens hosted Checkout. POS stock is held while that Checkout session is open (about 35 minutes). The sale and receipt become paid only after the signed completion webhook arrives. If Checkout expires, the hold is released and its unpaid POS invoice is voided. If the cashier leaves Checkout, they can select **Cancel unpaid checkout** in POS to ask Stripe to expire the session and release the stock sooner.

On an invoice, **Cancel pending Stripe checkout** restores payment actions after Stripe confirms the session is unpaid and expired. If the session completed, the app records the payment instead. The cancel action is authenticated, permission checked, protected by an anti forgery token, and reconciled under the same database lock as invoice payments. Stripe API failures leave the invoice locked for a safe retry.

## Configure

Set these as environment variables or .NET user secrets. Keep live and test credentials separate.

| Setting | Environment variable | Value |
| --- | --- | --- |
| `Stripe:SecretKey` | `Stripe__SecretKey` | Stripe secret API key (`sk_test_...` while testing) |
| `Stripe:WebhookSecret` | `Stripe__WebhookSecret` | Signing secret (`whsec_...`) for this endpoint |
| `Stripe:PublicBaseUrl` | `Stripe__PublicBaseUrl` | Public HTTPS origin of this app, such as `https://garage.example.com`; `http://localhost:5000` is accepted for local development |

Register a Stripe webhook endpoint at `https://your-domain/stripe/webhook` for `checkout.session.completed` and `checkout.session.expired`. Use the signing secret from that endpoint. For local testing, forward those events with the Stripe CLI and use the CLI's webhook signing secret. Stripe keys are never sent to the browser.

The application creates `StripeCheckoutAttempt` on startup. Ensure its database account can create that table and its indexes. A pending checkout holds the invoice against manual payment, adjustment, or void operations until a successful payment or expiration webhook arrives. If webhook delivery fails, restore it and resend the event from Stripe. Check the Stripe Dashboard against the invoice before making any manual correction. Stripe refunds must be made in Stripe; this app does not yet sync refunds or disputes.

## Test

1. Configure Stripe test credentials, a public base URL, and webhook forwarding.
2. Open an issued invoice with a balance of at least CA$0.50, then select **Pay with Stripe**.
3. Complete Checkout with a [Stripe test card](https://docs.stripe.com/testing#cards).
4. Confirm the webhook returns HTTP 200 and the invoice shows one Stripe payment and a receipt. Resend the same webhook and confirm it does not add a second payment.
5. Start another checkout and cancel or let it expire. After Stripe delivers `checkout.session.expired`, the invoice can be paid again.
