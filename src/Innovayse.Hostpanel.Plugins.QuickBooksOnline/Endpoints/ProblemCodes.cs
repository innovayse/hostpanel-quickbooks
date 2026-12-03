namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Endpoints;

/// <summary>The stable problem codes the plugin answers.</summary>
public static class ProblemCodes
{
    /// <summary>No such route in this area.</summary>
    public const string RouteNotFound = "route_not_found";

    /// <summary>The request body or a value is invalid.</summary>
    public const string InvalidRequest = "invalid_request";

    /// <summary>The call has no verified client, or the route names another client.</summary>
    public const string ClientMismatch = "client_mismatch";

    /// <summary>The invoice is not one of the client's invoices.</summary>
    public const string InvoiceNotFound = "invoice_not_found";

    /// <summary>The currency has no mapping.</summary>
    public const string MappingNotFound = "mapping_not_found";

    /// <summary>The tax has no mapping.</summary>
    public const string TaxMappingNotFound = "tax_mapping_not_found";

    /// <summary>The host does not offer the billing documents API to this call.</summary>
    public const string BillingDocumentsUnavailable = "billing_documents_unavailable";

    /// <summary>The host refused to let the plugin read billing documents.</summary>
    public const string BillingDocumentsNotAllowed = "billing_documents_not_allowed";

    /// <summary>The webhook signature is missing or does not match.</summary>
    public const string InvalidSignature = "invalid_signature";

    /// <summary>Webhooks are off: no verifier token is set.</summary>
    public const string WebhooksDisabled = "webhooks_disabled";
}
