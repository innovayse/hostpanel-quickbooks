# QuickBooks Online plugin for Hostpanel

An `App` plugin built on the public `Hostpanel.Sdk` (3.19.0) that syncs the panel to QuickBooks Online, one way
(innovayse/hostpanel#1131). It ships as its own signed package and is not part of the host.

- Operator setup (Intuit app, OAuth, account mapping): [docs/operator-guide.md](docs/operator-guide.md)
- Layout: `src/` the plugin, `tests/` xUnit tests against a loopback `StubHttpServer`, `views/` the admin page and the
  client panel slot, `plugin.json` the manifest (version 2).

## How it works

| Area | Files |
|---|---|
| Settings | `Settings/` validated settings; client id, secret and verifier token are `secret` settings and print as `***` |
| OAuth | `Connection/` authorization code flow with a single-use, 10 minute `state`; `QuickBooksSession` refreshes 5 minutes before expiry and once on a 401, and saves the rotated refresh token before the new access token is used |
| Token storage | `Security/TokenProtector` AES-256-GCM, key from HKDF-SHA256 over the client secret; an unreadable value reads as "not connected" |
| Vendor | `Vendor/` token endpoint and accounting API v3 over the host `IPanelTransport` with `PluginHttp` deadlines, final-host check and bounded reads; errors keep only the numeric Intuit code, never the free text |
| Events | `QuickBooksOnlinePlugin` implements `IAccountingSyncPlugin` (capability `accountingSync`): the host's outbox delivers every invoice change, at least once and in order per invoice. Every event carries the whole invoice, so all kinds take the same path; a credit note is not booked. A wait for QuickBooks (not reachable, not connected) throws `SyncDeferredException` and the host delivers the event again; a refusal or a missing mapping is recorded on the invoice and the event is done |
| Sync | `Sync/` customer from the billing party, invoice with one QuickBooks line per panel line and its tax code, one payment per panel payment, one refund receipt per refund (own amount and date), void; each write has a deterministic `requestid` (installation id + panel id), and each QuickBooks id is saved before the next step. A document whose `Version` is lower than one already taken in is skipped |
| Backfill | `Sync/Backfill` pages through `IPluginHostBillingDocumentsApi` (admin calls only) with a persisted cursor and a `changedSince` checkpoint: a request reads about 2000 invoices and the next one resumes; a complete run moves the checkpoint forward, unless an invoice needs the operator |
| Records | `Sync/SyncRecordStore` sync state in the plugin-wide store, packed 50 ids to a key because the host allows 1000 keys in it; the records hold ids, amounts and the invoice number, never a name, e-mail or address |
| Webhooks | `Webhooks/` `intuit-signature` = base64 HMAC-SHA256 of the raw body with the verifier token, constant-time compare, de-duplicated by body hash |

Fail safe: a write whose outcome is unknown (timeout, 5xx, 429, unreadable answer, not connected) leaves the invoice
`pending` and is repeated with the same `requestid`; a refusal is `failed` with `vendor_rejected:<code>`. Nothing is
marked synced before QuickBooks returned the document id. A lost answer after the request id window is caught by
looking the invoice up by `DocNumber` and customer before creating it.

## Limits

Resolved by SDK 3.19.0 (`accountingSync`): the 50-invoice window, the one-line-per-invoice booking, the one tax code per
currency, the partial refund that could not be booked, and the refund date that was the sync time. What is left:

- **Host release.** `minHostVersion` in `plugin.json` is `0.12.0` (SDK 3.19.0 / host 0.12.0); an older host cannot load the plugin,
  because the plugin implements `IAccountingSyncPlugin` and declares `accountingSync`.
- **Store quota.** The plugin-wide store holds at most 1000 keys. Records are packed 50 ids to a key (invoices and
  clients each), so the quota is reached at about 45,000 invoices; a write past it throws `PluginStoreQuotaException`. A
  larger installation needs a larger quota or a host-side record of the sync state. The value size the host allows per
  key is not documented in the SDK; 50 invoice records are about 12 KB. Two host processes writing one key at the same
  moment can lose an update; the next sync of that invoice repairs it (documents are found again by number and request id).
- **Per-client reads scan.** The billing documents API has no client filter. **Sync this client** and **Retry** read
  invoices in id order and keep the client's; **Retry** stops at the invoice, **Sync this client** reads them all (at most
  1000 pages, then `scan_limit_reached`). The client's table lists the sync records of the client's invoices the plugin has seen.
- **Credit notes are not booked.** A refund that comes with a credit note is booked once, as the refund receipt; booking
  the credit note as well would reverse the revenue twice. A credit note that is not a refund (it only reduces what the
  invoice asks for) has to be booked in QuickBooks by hand.
- **Refunds carry no tax split.** A refund receipt is one line for the refund amount, with the currency's untaxed tax code
  when one is set; the panel gives no tax breakdown of a refund, so the tax correction is made in QuickBooks.
- **Reversed payments** (a chargeback or a correction) are not booked: the invoice shows `needsReview` with
  `payment_reversal_not_booked`. Gateway fees on a payment are not booked either.
- **One income item per currency.** The line's `ItemType` and product are not mapped to separate QuickBooks items; every
  line books to the currency's income item. The deposit account is per currency too, and a payment made with account
  credit is deposited like any other.
- **Changes after payment.** An invoice whose lines change after a payment is booked, or that is cancelled after one, is
  `failed` (`total_changed_after_payment`, `cancelled_after_payment`) for the operator to correct in QuickBooks.
- **Customer currency.** QuickBooks fixes a customer's currency when it is created, so a client that is invoiced in two
  currencies needs the second customer made by hand. The client's tax id is not sent (QuickBooks keeps tax identifiers
  for US customers only).
- **Delivery waits.** While QuickBooks is not connected or not reachable the plugin throws for each event, so the host
  keeps them in its outbox and retries with back-off; events of one invoice wait behind each other.

## Vendor facts and what is not verified

Verified against Intuit sources:

- OAuth endpoints (authorize, token, revoke) and `client_secret_basic`: Intuit's OpenID discovery document
  `https://developer.api.intuit.com/.well-known/openid_configuration`.
- Webhook signature (HMAC-SHA256 of the raw body, verifier token as key, base64, header `intuit-signature`): Intuit
  webhook docs, as also stated in the issue.
- `requestid` as a query parameter, unique per company, at most 50 characters outside batch: Intuit developer blog on
  request ids.

**Not verified** (the `developer.intuit.com` reference pages are rendered by script and could not be fetched; taken from
the published API shapes and must be checked against the API explorer before release):

- The exact replay behaviour of `requestid` (assumed: a repeat returns the first result) and how long Intuit keeps it.
- `minorversion=75` as the lowest accepted minor version (`IntuitEndpoints.MinorVersion`).
- Body members of Customer (including `BillAddr` and `CompanyName`), Invoice, Payment, RefundReceipt and the
  `operation=void` call; `GlobalTaxCalculation = TaxInclusive` for a tax-inclusive panel invoice (the line `Amount` is
  then the panel's net amount, which the SDK says is the gross amount of such a document); `CurrencyRef` on a company
  without multicurrency.
- Per-line `DiscountRate` together with `Qty`, `UnitPrice` and a line `Amount` that is already after the discount; one
  `TaxCodeRef` per line and a composite tax code for a line with several taxes.
- That `DocNumber` is queryable (`select * from Invoice where DocNumber = 'HP-1'`).
- Token answer members `expires_in` and `x_refresh_token_expires_in`, and a spent refresh token answered with 400
  `invalid_grant` (RFC 6749 5.2).
- The webhook payload shape (`eventNotifications[].dataChangeEvent.entities[]`); it is only counted, never trusted.
- The test reply bodies in `tests/.../Support/VendorReplies.cs` follow the documented shapes but were not copied from a
  live response.

Host side, not verified: the public address of a plugin callback route, which the operator enters as the redirect URI;
the value size the host allows per store key (see Limits); and that the host fills `BillingDocument.Version` so that a
later change always has a higher number, which the stale-version check relies on.

## Brand assets

The plugin icon, the cover and the screenshots show the official QuickBooks Online logo, unaltered: the QuickBooks signature logo (SVG) that Intuit publishes on its press room logos page (`https://www.intuit.com/company/press-room/logos`), file `https://digitalasset.intuit.com/render/content/dam/intuit/ic/en_us/logos/quickbooks-signature-light-tally-logo-icom.svg`. The icon is that file with only `role="img"` and a `<title>` added to the root. The design sources in `design/` use its shapes character for character inside a group (`id="logo"`) whose `transform` only sets position and size, and the cover and the screenshots are rendered from them at 1600 by 1000 (the screenshots are mockups of this plugin's own screens). `BrandAssetsTests` pins the logo. The QuickBooks and Intuit names and logos belong to their owners and are used here only to identify the service this plugin connects to; they are not licensed under this repository's license.

## Build, test, package

Not run in this change. The usual commands are `dotnet test tests/Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests`
and, for a release, publishing `src/` and signing the folder with `Hostpanel.Sdk.Packaging` (`PluginSigner.Sign`).
