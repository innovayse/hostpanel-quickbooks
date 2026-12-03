namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Mapping;

/// <summary>
/// Thrown when a document cannot be written because the operator has not mapped something it needs (a currency or a
/// tax). The document is not sent and is shown as needing a mapping; the plugin never guesses a code.
/// </summary>
public sealed class MappingMissingException : Exception
{
    /// <summary>Initializes the exception.</summary>
    /// <param name="code">The stable error code shown to the operator; it carries no client data.</param>
    public MappingMissingException(string code)
        : base("A mapping the document needs is missing.")
    {
        ArgumentException.ThrowIfNullOrEmpty(code);
        Code = code;
    }

    /// <summary>Gets the stable error code.</summary>
    public string Code { get; }
}
