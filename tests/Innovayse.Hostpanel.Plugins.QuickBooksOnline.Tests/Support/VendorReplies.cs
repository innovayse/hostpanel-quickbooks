namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Support;

/// <summary>
/// Reply bodies shaped as the Intuit documentation shows them: the OAuth token answer of the token endpoint, the entity
/// wrapper of an accounting API create (<c>{"Invoice": {...}, "time": ...}</c>), an empty <c>QueryResponse</c>, and
/// the <c>Fault</c> document of a validation and an authentication error.
/// </summary>
internal static class VendorReplies
{
    /// <summary>The QuickBooks customer id the replies use.</summary>
    public const string CustomerId = "58";

    /// <summary>The QuickBooks invoice id the replies use.</summary>
    public const string InvoiceId = "130";

    /// <summary>The refresh token the token reply rotates to.</summary>
    public const string RotatedRefreshToken = "AB11570127472Rotated";

    /// <summary>The access token the token reply issues.</summary>
    public const string RefreshedAccessToken = "eyJlbmMiOiJBMTI4Q0JDLUhTMjU2IiwiYWxnIjoiZGlyIn0.refreshed";

    /// <summary>The answer of the token endpoint to a refresh.</summary>
    public static string Token =>
        $$$$"""
        {"token_type":"bearer","expires_in":3600,"refresh_token":"{{{{RotatedRefreshToken}}}}","x_refresh_token_expires_in":8726400,"access_token":"{{{{RefreshedAccessToken}}}}"}
        """;

    /// <summary>The answer of a customer create.</summary>
    public static string CustomerCreated =>
        $$$$"""
        {"Customer":{"Taxable":true,"Job":false,"BillWithParent":false,"Balance":0,"BalanceWithJobs":0,"CurrencyRef":{"value":"USD","name":"United States Dollar"},"PreferredDeliveryMethod":"Print","domain":"QBO","sparse":false,"Id":"{{{{CustomerId}}}}","SyncToken":"0","MetaData":{"CreateTime":"2015-07-24T10:33:39-07:00","LastUpdatedTime":"2015-07-24T10:33:39-07:00"},"FullyQualifiedName":"Acme Ltd (HP-7)","DisplayName":"Acme Ltd (HP-7)","PrintOnCheckName":"Acme Ltd","Active":true,"PrimaryEmailAddr":{"Address":"billing@acme.example"}},"time":"2015-07-24T10:33:39.11-07:00"}
        """;

    /// <summary>The answer of a query that matched nothing.</summary>
    public static string EmptyQuery => """{"QueryResponse":{},"time":"2015-07-24T10:33:40.11-07:00"}""";

    /// <summary>The answer of an invoice create.</summary>
    public static string InvoiceCreated =>
        $$$$"""
        {"Invoice":{"Deposit":0,"AllowIPNPayment":false,"AllowOnlinePayment":false,"domain":"QBO","sparse":false,"Id":"{{{{InvoiceId}}}}","SyncToken":"0","MetaData":{"CreateTime":"2015-07-24T10:35:08-07:00","LastUpdatedTime":"2015-07-24T10:35:08-07:00"},"DocNumber":"HP-1001","TxnDate":"2015-07-24","CurrencyRef":{"value":"USD","name":"United States Dollar"},"Line":[{"Id":"1","LineNum":1,"Amount":120.0,"DetailType":"SalesItemLineDetail","SalesItemLineDetail":{"ItemRef":{"value":"1","name":"Services"},"TaxCodeRef":{"value":"NON"}}},{"Amount":120.0,"DetailType":"SubTotalLineDetail","SubTotalLineDetail":{}}],"CustomerRef":{"value":"{{{{CustomerId}}}}","name":"Acme Ltd (HP-7)"},"DueDate":"2015-08-23","TotalAmt":120.0,"Balance":120.0},"time":"2015-07-24T10:35:08.53-07:00"}
        """;

    /// <summary>The answer of a payment create.</summary>
    public static string PaymentCreated =>
        $$$$"""
        {"Payment":{"CustomerRef":{"value":"{{{{CustomerId}}}}","name":"Acme Ltd (HP-7)"},"DepositToAccountRef":{"value":"4"},"TotalAmt":120.0,"UnappliedAmt":0,"ProcessPayment":false,"domain":"QBO","sparse":false,"Id":"163","SyncToken":"0","MetaData":{"CreateTime":"2015-07-24T10:40:31-07:00","LastUpdatedTime":"2015-07-24T10:40:31-07:00"},"TxnDate":"2015-07-24","CurrencyRef":{"value":"USD","name":"United States Dollar"},"Line":[{"Amount":120.0,"LinkedTxn":[{"TxnId":"{{{{InvoiceId}}}}","TxnType":"Invoice"}]}]},"time":"2015-07-24T10:40:31.52-07:00"}
        """;

    /// <summary>The answer of a refund receipt create.</summary>
    public static string RefundCreated =>
        $$$$"""
        {"RefundReceipt":{"domain":"QBO","sparse":false,"Id":"66","SyncToken":"0","MetaData":{"CreateTime":"2015-07-24T11:10:10-07:00","LastUpdatedTime":"2015-07-24T11:10:10-07:00"},"DocNumber":"HPR-1001","TxnDate":"2015-07-24","CurrencyRef":{"value":"USD","name":"United States Dollar"},"TotalAmt":120.0,"CustomerRef":{"value":"{{{{CustomerId}}}}"},"DepositToAccountRef":{"value":"4"}},"time":"2015-07-24T11:10:10.33-07:00"}
        """;

    /// <summary>The answer of a request QuickBooks refused on a business rule (status 400).</summary>
    public static string ValidationFault =>
        """
        {"Fault":{"Error":[{"Message":"A business validation error has occurred while processing your request","Detail":"Business Validation Error: You must select a product/service or an account for each split line with either an amount or a billable time charge.","code":"6000","element":""}],"type":"ValidationFault"},"time":"2015-07-24T10:36:10.123-07:00"}
        """;

    /// <summary>The answer to an expired or invalid access token (status 401).</summary>
    public static string AuthenticationFault =>
        """
        {"Fault":{"Error":[{"Message":"message=AuthenticationFailed; errorCode=003200; statusCode=401","code":"3200"}],"type":"AUTHENTICATION"},"time":"2015-07-24T10:36:10.123-07:00"}
        """;

    /// <summary>The answer of the token endpoint to a spent refresh token (status 400).</summary>
    public static string InvalidGrant => """{"error":"invalid_grant"}""";
}
