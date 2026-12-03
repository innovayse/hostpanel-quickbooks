namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Settings;

/// <summary>The Intuit environment the plugin talks to. Values start at 1; 0 is not an environment.</summary>
public enum QuickBooksEnvironment
{
    /// <summary>The sandbox company of the developer account.</summary>
    Sandbox = 1,

    /// <summary>A real QuickBooks Online company.</summary>
    Production = 2,
}
