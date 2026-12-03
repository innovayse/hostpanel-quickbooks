namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Support;

/// <summary>A clock the test sets and moves.</summary>
internal sealed class ManualClock : TimeProvider
{
    /// <summary>The current time.</summary>
    private DateTimeOffset _now = new(2026, 3, 2, 10, 0, 0, TimeSpan.Zero);

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow()
    {
        return _now;
    }

    /// <summary>Moves the clock forward.</summary>
    /// <param name="elapsed">How far.</param>
    public void Advance(TimeSpan elapsed)
    {
        _now = _now.Add(elapsed);
    }
}
