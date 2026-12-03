# QuickBooks Online: operator guide

The plugin sends the panel's customers, invoices (with their lines and taxes), payments and refunds to one QuickBooks Online company. The sync is
one way: QuickBooks never changes panel data.

## 1. Create the Intuit app

1. Sign in at <https://developer.intuit.com>, open **My Apps** and create an app for **QuickBooks Online and
   Payments** with the scope `com.intuit.quickbooks.accounting`.
2. Under **Keys & credentials** copy the **Client ID** and **Client secret** (development keys for a sandbox company,
   production keys for a real one).
3. Add a **Redirect URI**: the public address of the plugin's callback route `/oauth/callback`, as your panel serves
   plugin callbacks (for example `https://panel.example.com/<plugin callback base>/quickbooks-online/oauth/callback`).
   It must be `https`, and the same address goes into the plugin's **Redirect URI** setting, character for character.
4. Optional, webhooks: under **Webhooks** set the endpoint to the plugin's `/webhooks` callback route and copy the
   **Verifier token**. Leave the setting empty to keep webhooks off.

## 2. Configure the plugin

In the admin panel, open the plugin settings and fill in Client ID, Client secret, Redirect URI, Environment
(`sandbox` or `production`) and, optionally, the webhook verifier token. The client id, secret and verifier are kept as
secret settings and are never shown again or written to a log.

## 3. Connect the company

Open **QuickBooks Online** in the admin menu and click **Connect to QuickBooks**. Intuit's page opens in a new tab;
choose the company and allow access. The tab then says the company is connected and the admin page shows its company
id and the date by which you must connect again (the refresh token lifetime Intuit reports, about 100 days). The plugin
refreshes the access token on its own and stores the new refresh token after every refresh, encrypted. If Intuit
refuses the refresh token, the plugin drops the connection and stops sending until you connect again; nothing is lost,
the invoices stay pending.

**Disconnect** revokes the token at Intuit and forgets it in the panel.

## 4. Map the accounts and taxes

Every panel invoice line becomes one QuickBooks line with its quantity, unit price, discount and tax code. Two kinds of
mapping tell the plugin where to book.

**Account mapping per currency**

| Field | What to enter | Where to find it in QuickBooks |
|---|---|---|
| Currency | The panel currency, for example `USD` | |
| Income item ID | A service or non-inventory item; its income account receives the sales of every line | Sales > Products and services; the id is in the item's address (`...item?id=1`) |
| Deposit account ID | The bank or *Undeposited funds* account that receives payments and pays refunds | Chart of accounts, **View register**; the id is in the address |
| Tax code ID for untaxed lines | Optional. The tax code of a line that carries no tax, and of a refund line. US companies with automated sales tax use `NON`. | Taxes > Sales tax settings |

An invoice in a currency without a mapping is not sent and shows `needsMapping` with `currency_not_mapped`. For a currency
other than the company's home currency, turn on **Multicurrency** in QuickBooks first; a customer's currency is fixed when it
is created.

**Tax mapping**

Each tax the panel charges is identified by its name, its rate in percent and where it is due. Map each one to a QuickBooks
tax code:

| Field | What to enter |
|---|---|
| Tax name | As the panel writes it on the invoice, for example `VAT` (case does not matter) |
| Rate (%) | For example `20`; a reverse-charged line carries the tax with rate `0` and needs its own mapping |
| Jurisdiction | The country (`DE`) or country and region (`US-CA`) the panel records; leave empty when the panel records none |
| Tax code ID | The QuickBooks tax code (Taxes > Sales tax settings) |

The plugin never guesses a tax code. An invoice that carries a tax without a mapping is not sent; it shows `needsMapping`
with `tax_not_mapped:<name>:<rate>:<jurisdiction>` (for example `tax_not_mapped:VAT:20:DE`). Add that mapping and retry the
invoice (or wait for its next change). If one line carries several taxes (a state and a city tax), map them all to the same
QuickBooks tax code (a composite one); different codes on one line show `tax_codes_differ`.

Set the mappings **before** the first backfill, or the invoices wait as `needsMapping`.

## 5. Backfill

New invoices and every later change reach QuickBooks on their own: the panel hands each change to the plugin and the plugin
repeats it until QuickBooks has it. Invoices that existed before you enabled the plugin, or changed while it was off, are
loaded with **Backfill** on the QuickBooks Online admin page.

- **Run backfill** reads the panel's invoices page by page. One request reads about 2000 invoices; while the page says
  **In progress**, run it again and it resumes where it stopped. When a run is complete, **Complete up to** moves forward and
  the next run reads only what changed since.
- If QuickBooks cannot be reached, the run stops and says why; run it again later.
- If an invoice needs you (a missing mapping, a refusal), the run still completes but **Complete up to** stays where it was,
  so the next run reads those invoices again once you have fixed them.
- **Read everything again** forgets the checkpoint and reads every invoice from the start. Documents already in QuickBooks
  are not written twice.

Backfill needs the plugin to be enabled and the host to allow it to read billing documents (the `accountingSync`
capability). A host that does not shows an error on the button.

## 6. Sync and retry

Open a client in the admin panel. The **QuickBooks Online sync** panel lists the client's invoices with their sync state,
QuickBooks id and last error.

- **Sync this client** reads the client's invoices from the panel and brings each into QuickBooks. It scans the panel's
  invoices in id order, so on a large panel it takes a moment.
- **Retry** with an invoice id syncs that one invoice again from the panel's current state.

| State | Meaning |
|---|---|
| `synced` | The invoice and, as they happened, its payments, refunds or void are in QuickBooks. |
| `pending` | QuickBooks could not be reached or is not connected. The panel repeats the delivery, and a retry repeats the same write with the same `requestid`, so it never creates a second document. |
| `failed` | QuickBooks refused a document (`vendor_rejected:<code>`, see Intuit's error code list) or the panel changed an invoice after its payment was booked. Fix the cause, then retry. |
| `needsMapping` | A currency or a tax has no mapping (`currency_not_mapped`, `tax_not_mapped:...`, `tax_codes_differ`). Set it, then retry. |
| `skipped` | An invoice cancelled before it was sent. |
| `needsReview` | The panel reversed a payment (`payment_reversal_not_booked`): book it in QuickBooks by hand. |

What each panel change writes:

| Panel | QuickBooks |
|---|---|
| Client | Customer `<name> (HP-<client id>)` with the company, the billing e-mail and the billing address; updated when the client changes |
| Invoice issued | Invoice `HP-<invoice id>` with one line per panel line, its tax code, dates and tax-inclusive flag |
| Invoice changed before payment | The invoice lines are replaced |
| Payment received | Payment linked to the invoice, with the payment's own amount and date, reference `HP-<invoice id>` |
| Refund, in full or in part | Refund receipt `HPR-<refund id>` from the deposit account, with the refund's own amount and date |
| Invoice cancelled | The invoice is voided (if it was sent and not paid) |
| Credit note | Not booked (see the README, Limits) |
