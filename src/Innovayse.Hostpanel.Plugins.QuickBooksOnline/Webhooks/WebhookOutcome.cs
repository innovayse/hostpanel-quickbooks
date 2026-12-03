namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Webhooks;

/// <summary>How a webhook delivery was handled. Values start at 1; 0 is not an outcome.</summary>
public enum WebhookOutcome
{
    /// <summary>The signature matched and the notification was taken.</summary>
    Accepted = 1,

    /// <summary>The signature matched, but the same body was already handled.</summary>
    Duplicate = 2,

    /// <summary>The signature is missing or does not match; nothing was read.</summary>
    InvalidSignature = 3,

    /// <summary>No verifier token is set, so webhooks are off.</summary>
    Disabled = 4,
}
