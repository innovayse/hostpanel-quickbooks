using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Hostpanel.Sdk.Plugins.Accounting;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Mapping;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>
/// Builds the QuickBooks Online JSON bodies from panel billing documents. Every panel line becomes one QuickBooks item line
/// with its own quantity, unit price, discount and tax code; a payment and a refund are booked with their own amount and date.
/// A customer carries only what an invoice needs: the name, the company, the billing e-mail and the billing address.
/// </summary>
public static class QboDocuments
{
    /// <summary>The prefix of the document number of a panel invoice in QuickBooks.</summary>
    public const string InvoiceNumberPrefix = "HP-";

    /// <summary>The prefix of the document number of a panel refund in QuickBooks.</summary>
    public const string RefundNumberPrefix = "HPR-";

    /// <summary>The longest customer display name QuickBooks accepts.</summary>
    private const int MaxDisplayNameLength = 100;

    /// <summary>The longest company name QuickBooks accepts.</summary>
    private const int MaxCompanyNameLength = 50;

    /// <summary>The longest e-mail address QuickBooks accepts.</summary>
    private const int MaxEmailLength = 100;

    /// <summary>The longest free text of an address part QuickBooks accepts.</summary>
    private const int MaxAddressLength = 255;

    /// <summary>The longest postal code QuickBooks accepts.</summary>
    private const int MaxPostalCodeLength = 31;

    /// <summary>The longest line description QuickBooks accepts.</summary>
    private const int MaxDescriptionLength = 4000;

    /// <summary>The date format QuickBooks uses for a transaction date.</summary>
    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>The line detail type of an item line.</summary>
    private const string SalesItemLine = "SalesItemLineDetail";

    /// <summary>Builds the customer display name: the client's name and its panel id, which keeps it unique in QuickBooks.</summary>
    /// <param name="client">The billing party.</param>
    /// <returns>The display name, at most 100 characters.</returns>
    public static string DisplayName(BillingParty client)
    {
        ArgumentNullException.ThrowIfNull(client);

        var suffix = string.Create(CultureInfo.InvariantCulture, $" (HP-{client.ClientId})");
        var name = new string(client.DisplayName.Where(character => !char.IsControl(character)).ToArray()).Trim();
        if (name.Length + suffix.Length > MaxDisplayNameLength)
        {
            name = name[..(MaxDisplayNameLength - suffix.Length)].TrimEnd();
        }

        return name + suffix;
    }

    /// <summary>Builds the fingerprint of what a customer is written with.</summary>
    /// <param name="displayName">The display name.</param>
    /// <param name="client">The billing party.</param>
    /// <returns>The fingerprint.</returns>
    public static string CustomerFingerprint(string displayName, BillingParty client)
    {
        ArgumentNullException.ThrowIfNull(client);

        var address = client.Address;
        return RequestIds.Hash(string.Join(
            "\n",
            displayName,
            client.CompanyName,
            client.Email,
            address?.Line1,
            address?.Line2,
            address?.City,
            address?.Region,
            address?.PostalCode,
            address?.CountryCode));
    }

    /// <summary>Builds a new customer.</summary>
    /// <param name="displayName">The display name.</param>
    /// <param name="client">The billing party.</param>
    /// <param name="currency">The currency of the first document; QuickBooks fixes a customer's currency when it is created.</param>
    /// <returns>The body.</returns>
    public static JsonObject NewCustomer(string displayName, BillingParty client, string currency)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrEmpty(currency);

        var body = new JsonObject { ["DisplayName"] = displayName };
        AddContact(body, client, forUpdate: false);
        body["CurrencyRef"] = Ref(currency.ToUpperInvariant());
        return body;
    }

    /// <summary>Builds a sparse update of a customer's name, company, e-mail and billing address.</summary>
    /// <param name="id">The QuickBooks customer id.</param>
    /// <param name="syncToken">The current sync token.</param>
    /// <param name="displayName">The display name.</param>
    /// <param name="client">The billing party.</param>
    /// <returns>The body.</returns>
    public static JsonObject CustomerUpdate(string id, string syncToken, string displayName, BillingParty client)
    {
        ArgumentNullException.ThrowIfNull(client);

        var body = new JsonObject
        {
            ["Id"] = id,
            ["SyncToken"] = syncToken,
            ["sparse"] = true,
            ["DisplayName"] = displayName,
        };
        AddContact(body, client, forUpdate: true);
        return body;
    }

    /// <summary>Builds a new invoice with one line per panel line.</summary>
    /// <param name="customerId">The QuickBooks customer id.</param>
    /// <param name="document">The panel invoice.</param>
    /// <param name="mapping">The mapping of its currency.</param>
    /// <param name="taxCodes">The resolved tax code of every line.</param>
    /// <returns>The body.</returns>
    public static JsonObject NewInvoice(
        string customerId, BillingDocument document, CurrencyMapping mapping, IReadOnlyList<string?> taxCodes)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(taxCodes);

        var body = new JsonObject
        {
            ["CustomerRef"] = Ref(customerId),
            ["DocNumber"] = InvoiceNumber(document.DocumentId),
            ["TxnDate"] = Date(document.IssuedAt),
            ["CurrencyRef"] = Ref(mapping.Currency),
            ["Line"] = Lines(document, mapping, taxCodes),
        };
        AddDueDate(body, document);
        AddTaxMode(body, document);
        return body;
    }

    /// <summary>Builds a sparse update that replaces the lines and dates of an invoice.</summary>
    /// <param name="id">The QuickBooks invoice id.</param>
    /// <param name="syncToken">The current sync token.</param>
    /// <param name="document">The panel invoice.</param>
    /// <param name="mapping">The mapping of its currency.</param>
    /// <param name="taxCodes">The resolved tax code of every line.</param>
    /// <returns>The body.</returns>
    public static JsonObject InvoiceUpdate(
        string id, string syncToken, BillingDocument document, CurrencyMapping mapping, IReadOnlyList<string?> taxCodes)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(taxCodes);

        var body = new JsonObject
        {
            ["Id"] = id,
            ["SyncToken"] = syncToken,
            ["sparse"] = true,
            ["TxnDate"] = Date(document.IssuedAt),
            ["Line"] = Lines(document, mapping, taxCodes),
        };
        AddDueDate(body, document);
        AddTaxMode(body, document);
        return body;
    }

    /// <summary>Builds the fingerprint of what an invoice is written with, to tell whether the panel changed it.</summary>
    /// <param name="document">The panel invoice.</param>
    /// <param name="taxCodes">The resolved tax code of every line.</param>
    /// <returns>The fingerprint.</returns>
    public static string InvoiceFingerprint(BillingDocument document, IReadOnlyList<string?> taxCodes)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(taxCodes);

        var text = new StringBuilder();
        text.Append(Date(document.IssuedAt)).Append('|')
            .Append(document.DueAt is { } due ? Date(due) : string.Empty).Append('|')
            .Append(document.Currency).Append('|')
            .Append(document.TaxInclusive ? 'i' : 'x');
        for (var index = 0; index < document.Lines.Count; index++)
        {
            var line = document.Lines[index];
            text.Append('\n')
                .Append(line.Description).Append('|')
                .Append(line.Quantity.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(line.UnitPrice.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(line.DiscountPercent.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(line.NetAmount.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(taxCodes[index]);
        }

        return RequestIds.Hash(text.ToString());
    }

    /// <summary>Builds the body of a void operation.</summary>
    /// <param name="id">The QuickBooks invoice id.</param>
    /// <param name="syncToken">The current sync token.</param>
    /// <returns>The body.</returns>
    public static JsonObject Void(string id, string syncToken)
    {
        return new JsonObject { ["Id"] = id, ["SyncToken"] = syncToken };
    }

    /// <summary>Builds one payment of an invoice, linked to it, with the payment's own amount and date.</summary>
    /// <param name="customerId">The QuickBooks customer id.</param>
    /// <param name="qboInvoiceId">The QuickBooks invoice id.</param>
    /// <param name="document">The panel invoice.</param>
    /// <param name="payment">The panel payment.</param>
    /// <param name="mapping">The mapping of the invoice currency.</param>
    /// <returns>The body.</returns>
    public static JsonObject Payment(
        string customerId, string qboInvoiceId, BillingDocument document, BillingPayment payment, CurrencyMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(mapping);

        return new JsonObject
        {
            ["CustomerRef"] = Ref(customerId),
            ["TotalAmt"] = payment.Amount,
            ["TxnDate"] = Date(payment.ReceivedAt),
            ["CurrencyRef"] = Ref(mapping.Currency),
            ["DepositToAccountRef"] = Ref(mapping.DepositAccountId),
            ["PaymentRefNum"] = InvoiceNumber(document.DocumentId),
            ["Line"] = new JsonArray(new JsonObject
            {
                ["Amount"] = payment.Amount,
                ["LinkedTxn"] = new JsonArray(new JsonObject { ["TxnId"] = qboInvoiceId, ["TxnType"] = "Invoice" }),
            }),
        };
    }

    /// <summary>Builds the refund receipt of one refund: the money paid back from the deposit account, on the refund's own date.</summary>
    /// <param name="customerId">The QuickBooks customer id.</param>
    /// <param name="document">The panel invoice.</param>
    /// <param name="refund">The panel refund.</param>
    /// <param name="mapping">The mapping of the invoice currency.</param>
    /// <returns>The body.</returns>
    public static JsonObject Refund(string customerId, BillingDocument document, BillingRefund refund, CurrencyMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(refund);
        ArgumentNullException.ThrowIfNull(mapping);

        return new JsonObject
        {
            ["CustomerRef"] = Ref(customerId),
            ["DocNumber"] = RefundNumberPrefix + refund.RefundId.ToString(CultureInfo.InvariantCulture),
            ["TxnDate"] = Date(refund.RefundedAt),
            ["CurrencyRef"] = Ref(mapping.Currency),
            ["DepositToAccountRef"] = Ref(mapping.DepositAccountId),
            ["Line"] = new JsonArray(
                ItemLine(
                    refund.Amount,
                    $"Refund of panel invoice {InvoiceNumber(document.DocumentId)}",
                    quantity: 1m,
                    unitPrice: refund.Amount,
                    discountPercent: 0m,
                    mapping,
                    mapping.UntaxedTaxCodeId)),
        };
    }

    /// <summary>Builds the QuickBooks document number of a panel invoice.</summary>
    /// <param name="invoiceId">The panel invoice id.</param>
    /// <returns>The document number, for example <c>HP-1042</c>.</returns>
    public static string InvoiceNumber(int invoiceId)
    {
        return InvoiceNumberPrefix + invoiceId.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Builds the item lines of an invoice, one per panel line.</summary>
    /// <param name="document">The panel invoice.</param>
    /// <param name="mapping">The currency mapping.</param>
    /// <param name="taxCodes">The resolved tax code of every line.</param>
    /// <returns>The lines.</returns>
    private static JsonArray Lines(BillingDocument document, CurrencyMapping mapping, IReadOnlyList<string?> taxCodes)
    {
        var lines = new JsonArray();
        for (var index = 0; index < document.Lines.Count; index++)
        {
            var line = document.Lines[index];
            lines.Add(ItemLine(line.NetAmount, line.Description, line.Quantity, line.UnitPrice, line.DiscountPercent, mapping, taxCodes[index]));
        }

        return lines;
    }

    /// <summary>Builds one item line.</summary>
    /// <param name="amount">The line amount after discount.</param>
    /// <param name="description">The line description.</param>
    /// <param name="quantity">The quantity.</param>
    /// <param name="unitPrice">The price of one unit before discount.</param>
    /// <param name="discountPercent">The discount in percent, <c>0</c> for none.</param>
    /// <param name="mapping">The mapping.</param>
    /// <param name="taxCodeId">The tax code of the line, or <see langword="null"/> to send none.</param>
    /// <returns>The line.</returns>
    private static JsonObject ItemLine(
        decimal amount,
        string description,
        decimal quantity,
        decimal unitPrice,
        decimal discountPercent,
        CurrencyMapping mapping,
        string? taxCodeId)
    {
        var detail = new JsonObject
        {
            ["ItemRef"] = Ref(mapping.IncomeItemId),
            ["Qty"] = quantity,
            ["UnitPrice"] = unitPrice,
        };
        if (discountPercent > 0m)
        {
            detail["DiscountRate"] = discountPercent;
        }

        if (taxCodeId is not null)
        {
            detail["TaxCodeRef"] = Ref(taxCodeId);
        }

        return new JsonObject
        {
            ["Amount"] = amount,
            ["Description"] = Cap(description, MaxDescriptionLength),
            ["DetailType"] = SalesItemLine,
            [SalesItemLine] = detail,
        };
    }

    /// <summary>Sets the due date when the document has one.</summary>
    /// <param name="body">The invoice body.</param>
    /// <param name="document">The panel invoice.</param>
    private static void AddDueDate(JsonObject body, BillingDocument document)
    {
        if (document.DueAt is { } due)
        {
            body["DueDate"] = Date(due);
        }
    }

    /// <summary>Marks an invoice tax inclusive when the panel prices include tax.</summary>
    /// <param name="body">The invoice body.</param>
    /// <param name="document">The panel invoice.</param>
    private static void AddTaxMode(JsonObject body, BillingDocument document)
    {
        if (document.TaxInclusive)
        {
            body["GlobalTaxCalculation"] = "TaxInclusive";
        }
    }

    /// <summary>Adds the contact data of a client to a customer body.</summary>
    /// <param name="body">The customer body.</param>
    /// <param name="client">The billing party.</param>
    /// <param name="forUpdate">Whether the body is a sparse update, which clears a removed company name or e-mail address.</param>
    private static void AddContact(JsonObject body, BillingParty client, bool forUpdate)
    {
        var company = Cap(client.CompanyName, MaxCompanyNameLength);
        if (company.Length > 0 || forUpdate)
        {
            body["CompanyName"] = company;
        }

        var email = Cap(client.Email, MaxEmailLength);
        if (email.Length > 0 || forUpdate)
        {
            body["PrimaryEmailAddr"] = new JsonObject { ["Address"] = email };
        }

        if (client.Address is { } address)
        {
            var billAddr = new JsonObject();
            Set(billAddr, "Line1", Cap(address.Line1, MaxAddressLength));
            Set(billAddr, "Line2", Cap(address.Line2, MaxAddressLength));
            Set(billAddr, "City", Cap(address.City, MaxAddressLength));
            Set(billAddr, "CountrySubDivisionCode", Cap(address.Region, MaxAddressLength));
            Set(billAddr, "PostalCode", Cap(address.PostalCode, MaxPostalCodeLength));
            Set(billAddr, "Country", Cap(address.CountryCode, MaxAddressLength));
            if (billAddr.Count > 0)
            {
                body["BillAddr"] = billAddr;
            }
        }
    }

    /// <summary>Sets a text member unless it is empty.</summary>
    /// <param name="target">The object.</param>
    /// <param name="name">The member.</param>
    /// <param name="value">The text.</param>
    private static void Set(JsonObject target, string name, string value)
    {
        if (value.Length > 0)
        {
            target[name] = value;
        }
    }

    /// <summary>Trims a text and cuts it to a length; control characters are dropped.</summary>
    /// <param name="text">The text, or <see langword="null"/>.</param>
    /// <param name="maxLength">The longest result.</param>
    /// <returns>The text, empty when there is none.</returns>
    private static string Cap(string? text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var clean = new string(text.Where(character => !char.IsControl(character) || character == '\n').ToArray()).Trim();
        return clean.Length > maxLength ? clean[..maxLength].TrimEnd() : clean;
    }

    /// <summary>Builds a reference object.</summary>
    /// <param name="value">The referenced id or code.</param>
    /// <returns>The reference.</returns>
    private static JsonObject Ref(string value)
    {
        return new JsonObject { ["value"] = value };
    }

    /// <summary>Writes a date as QuickBooks expects it.</summary>
    /// <param name="value">The moment.</param>
    /// <returns>The UTC date, <c>yyyy-MM-dd</c>.</returns>
    private static string Date(DateTimeOffset value)
    {
        return value.UtcDateTime.ToString(DateFormat, CultureInfo.InvariantCulture);
    }
}
