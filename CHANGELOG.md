# Changelog

## [1.0.1] - 2026-12-04

- `plugin.json` names `documentationUrl` (the README) and `supportUrl` (the issue tracker) of the public repository,
  so the marketplace page links to the documentation and to support.

## [1.0.0]

- Rate limits: a 429 from QuickBooks stops further calls for the `Retry-After` time (one minute when absent, at most five), so
  a backfill or a burst of events no longer keeps hitting the limit; the invoice stays pending and is retried with the same
  request id. A 400 of the token endpoint other than `invalid_grant` no longer disconnects the company.

- Built on SDK 3.19.0: the plugin implements `IAccountingSyncPlugin` and declares `accountingSync` (and `endpoints`). The host
  delivers every invoice change; the plugin no longer syncs only from the client's admin panel. `minHostVersion` is 0.12.0, the first host
  release that ships SDK 3.19.0 (see the README).
- Invoices are booked with one QuickBooks line per panel line (quantity, unit price, discount, net amount) and a tax code per
  line, taken from the new **Tax mapping** (tax name, rate and jurisdiction to a QuickBooks tax code). An invoice with a tax that
  has no mapping is not sent and shows `needsMapping` with `tax_not_mapped:<name>:<rate>:<jurisdiction>`. The currency
  mapping's tax code is now only the code of lines that carry no tax (`untaxedTaxCodeId`, was `taxCodeId`).
- Every panel payment is booked with its own amount and date. Every refund, partial ones included, is booked as a refund
  receipt with its own amount and its own date; a partial refund is no longer `needsReview`. A reversed payment is
  `needsReview` (`payment_reversal_not_booked`).
- New **Backfill** (admin page): reads the invoices through the host's billing documents API with a persisted cursor and a
  `changedSince` checkpoint, resumes after an outage, and offers a full re-read. **Sync this client** and **Retry** read through
  the same API, so the 50-invoice window is gone.
- The customer is made from the billing party (name, company, billing e-mail, billing address) and updated when they change.
- A document whose `Version` is lower than one already taken in is skipped, so a late event or a backfill page never overwrites
  a newer state.
- Sync records moved from the client-scoped store to the plugin-wide store (packed 50 ids to a key) because an event has no
  call and so no client-scoped store; they hold no name, e-mail or address. New state `needsMapping` for a missing currency or
  tax mapping (a missing currency mapping was `failed`).
- Removed: the `IPluginHostApi.ListInvoicesAsync` / `GetProfileAsync` reads, the single-line booking, the partial-refund
  `needsReview`, the sync-time refund date and the `partial_refund_amount_unknown` code.

- First version: OAuth 2.0 connection with refresh token rotation, one-way sync of customers, invoices, payments,
  full refunds and voids to QuickBooks Online, per-currency account mapping, per-invoice sync state with manual retry
  on the client's admin panel, and verified webhooks.
