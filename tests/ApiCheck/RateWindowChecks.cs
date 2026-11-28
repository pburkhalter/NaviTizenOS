using Navi.Core.Api;
using static Check;

/// <summary>Android's RateWindowTest: the sliding window behind the pairing limit (six requests per ten minutes).</summary>
static class RateWindowChecks
{
    static void Run()
    {
        SlidingWindow();
        PerAddress();
    }

    /// <summary>Per address (Android's AddressLimits): a burst over a window's end is still limited (the fixed windows were not).</summary>
    static void PerAddress()
    {
        var l = new AddressLimits(3, 1000);
        True(l.Take("a", 900) && l.Take("a", 950) && l.Take("a", 990), "address: three in the window");
        True(!l.Take("a", 1010), "address: the 4th refused across the old fixed window's end");
        True(l.Take("b", 1010), "address: another address has its own window");
        True(l.Full("a", 1500) && !l.Full("b", 1500), "address: full asks without counting");
        True(l.Take("a", 1900), "address: the first left at 1900");
        True(!l.Full("c", 0), "address: an unknown address is not full");
    }

    /// <summary>At most [max] events in a sliding window; a refused one does not count.</summary>
    static void SlidingWindow()
    {
        var w = new RateWindow(3, 1000);
        True(w.Take(0), "window: 1st");
        True(w.Take(100), "window: 2nd");
        True(w.Take(200), "window: 3rd");
        True(!w.Take(300), "window: 4th refused");
        // A refused event does not count: the first one leaves the window at 1000.
        True(!w.Take(999), "window: still full at 999");
        True(w.Take(1000), "window: the first left at 1000");
        True(!w.Take(1050), "window: full again");
        True(w.Take(1100), "window: the second left at 1100");
    }
}
