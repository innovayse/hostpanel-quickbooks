namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Endpoints;

/// <summary>The route templates of <c>plugin.json</c>, exactly as declared.</summary>
public static class PluginRoutes
{
    /// <summary>Admin, GET: the connection state.</summary>
    public const string Connection = "/connection";

    /// <summary>Admin, POST: starts a connection and answers the Intuit address to open.</summary>
    public const string ConnectionStart = "/connection/start";

    /// <summary>Admin, POST: disconnects.</summary>
    public const string ConnectionDisconnect = "/connection/disconnect";

    /// <summary>Admin, GET lists and POST sets the currency mappings.</summary>
    public const string Mappings = "/mappings";

    /// <summary>Admin, POST: removes the mapping of a currency.</summary>
    public const string MappingsRemove = "/mappings/remove";

    /// <summary>Admin, GET lists and POST sets the tax mappings.</summary>
    public const string TaxMappings = "/tax-mappings";

    /// <summary>Admin, POST: removes the mapping of a tax.</summary>
    public const string TaxMappingsRemove = "/tax-mappings/remove";

    /// <summary>Admin, GET: where the backfill stands; POST: runs (or resumes) it.</summary>
    public const string Backfill = "/backfill";

    /// <summary>Admin, POST: forgets the backfill checkpoint and reads every invoice again.</summary>
    public const string BackfillFull = "/backfill/full";

    /// <summary>Admin, GET: the client's invoices with their sync state.</summary>
    public const string ClientInvoices = "/clients/{clientId}/invoices";

    /// <summary>Admin, POST: reads the client's invoices from the panel and syncs them.</summary>
    public const string ClientSync = "/clients/{clientId}/sync";

    /// <summary>Admin, POST: retries one invoice of the client.</summary>
    public const string ClientRetry = "/clients/{clientId}/retry";

    /// <summary>Callback, GET: the OAuth redirect.</summary>
    public const string OAuthCallback = "/oauth/callback";

    /// <summary>Callback, POST: Intuit webhooks.</summary>
    public const string Webhooks = "/webhooks";

    /// <summary>The route value and slot context key of the client id.</summary>
    public const string ClientIdKey = "clientId";
}
