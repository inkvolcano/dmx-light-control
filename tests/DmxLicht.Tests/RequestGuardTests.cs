using System.Net;
using DmxLicht.App;

namespace DmxLicht.Tests;

/// <summary>The web server's front door: cross-site requests, DNS rebinding, guessing limits, safe fixture file names.</summary>
public class RequestGuardTests
{
    [Fact]
    public void Same_origin_and_programs_are_not_cross_site()
    {
        // the app's own page (window, phone) and programs without browser headers (Companion, curl, Home Assistant)
        Assert.False(RequestGuard.CrossSite("http://127.0.0.1:5150", "same-origin", "127.0.0.1:5150"));
        Assert.False(RequestGuard.CrossSite("http://192.168.1.20:5150", null, "192.168.1.20:5150"));
        Assert.False(RequestGuard.CrossSite("http://DMXLICHT.local:5150", null, "dmxlicht.local:5150"));
        Assert.False(RequestGuard.CrossSite("http://pi.lan", null, "pi.lan"));            // port 80 is left out of both
        Assert.False(RequestGuard.CrossSite(null, null, "127.0.0.1:5150"));
        Assert.False(RequestGuard.CrossSite("", "none", "127.0.0.1:5150"));                 // typed in or a bookmark
    }

    [Fact]
    public void Another_site_is_cross_site()
    {
        Assert.True(RequestGuard.CrossSite("https://evil.example", null, "127.0.0.1:5150"));
        Assert.True(RequestGuard.CrossSite("http://127.0.0.1:8080", null, "127.0.0.1:5150"));   // another local port
        Assert.True(RequestGuard.CrossSite("http://localhost:5150", null, "127.0.0.1:5150"));
        Assert.True(RequestGuard.CrossSite("null", null, "127.0.0.1:5150"));                    // sandboxed frame
        Assert.True(RequestGuard.CrossSite("file://", null, "127.0.0.1:5150"));
        Assert.True(RequestGuard.CrossSite(null, "cross-site", "127.0.0.1:5150"));             // a link or <img> elsewhere
    }

    [Fact]
    public void A_browser_on_this_pc_uses_an_address_localhost_or_its_own_name()
    {
        string[] own = { "STUDIO-PC", "STUDIO-PC.local", "dmxlicht.local" };
        Assert.True(RequestGuard.TrustedLocalHost("127.0.0.1", own));
        Assert.True(RequestGuard.TrustedLocalHost("[::1]", own));
        Assert.True(RequestGuard.TrustedLocalHost("localhost", own));
        Assert.True(RequestGuard.TrustedLocalHost("app.localhost", own));
        Assert.True(RequestGuard.TrustedLocalHost("studio-pc", own));
        Assert.True(RequestGuard.TrustedLocalHost("dmxlicht.local.", own));
        Assert.True(RequestGuard.TrustedLocalHost("", own));
    }

    [Fact]
    public void Another_name_pointed_at_this_pc_is_not_trusted()
    {
        // DNS rebinding: the attacker's own name resolves to 127.0.0.1
        string[] own = { "STUDIO-PC", "STUDIO-PC.local" };
        Assert.False(RequestGuard.TrustedLocalHost("evil.example", own));
        Assert.False(RequestGuard.TrustedLocalHost("studio-pc.evil.example", own));
        Assert.False(RequestGuard.TrustedLocalHost("localhost.evil.example", own));
        Assert.False(RequestGuard.TrustedLocalHost("evil.example", null));
    }

    [Fact]
    public void Guesses_are_counted_per_ipv4_address_and_per_ipv6_network()
    {
        Assert.Equal("192.168.1.5", RequestGuard.GuessKey(IPAddress.Parse("192.168.1.5")));
        Assert.Equal("192.168.1.5", RequestGuard.GuessKey(IPAddress.Parse("::ffff:192.168.1.5")));
        // one phone can use any address in its /64: they all count as one guesser
        Assert.Equal(RequestGuard.GuessKey(IPAddress.Parse("2001:db8:1:2:aaaa::1")), RequestGuard.GuessKey(IPAddress.Parse("2001:db8:1:2:ffff:1:2:3")));
        Assert.NotEqual(RequestGuard.GuessKey(IPAddress.Parse("2001:db8:1:2::1")), RequestGuard.GuessKey(IPAddress.Parse("2001:db8:1:3::1")));
        Assert.Equal("?", RequestGuard.GuessKey(null));
    }

    [Fact]
    public void Limiter_blocks_after_too_many_wrong_guesses_until_the_window_passes()
    {
        var limit = new GuessLimiter(3, TimeSpan.FromMinutes(1));
        var t = new DateTime(2026, 1, 1, 20, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 3; i++) { Assert.False(limit.Blocked("a", t)); limit.Failed("a", t); }
        Assert.True(limit.Blocked("a", t.AddSeconds(30)));
        Assert.False(limit.Blocked("b", t.AddSeconds(30)));           // someone else guesses on
        Assert.False(limit.Blocked("a", t.AddMinutes(2)));            // after the window: a fresh start
        limit.Failed("a", t.AddMinutes(2));
        Assert.False(limit.Blocked("a", t.AddMinutes(2)));
        limit.Succeeded("a");
        Assert.False(limit.Blocked("a", t.AddMinutes(2)));
    }

    [Fact]
    public void Limiter_stays_bounded_under_a_flood_of_addresses()
    {
        var limit = new GuessLimiter(3, TimeSpan.FromMinutes(1));
        var t = new DateTime(2026, 1, 1, 20, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 5000; i++) limit.Failed("old" + i, t);
        for (int i = 0; i < 5000; i++) limit.Failed("new" + i, t.AddMinutes(5));
        // the guessers from long ago were dropped on the way
        Assert.Equal(5000, limit.Count);
        Assert.False(limit.Blocked("new1", t.AddMinutes(5)));            // one wrong guess is not a block
    }

    [Theory]
    [InlineData("custom-acme-par-64")]
    [InlineData("ofl-cameo-flat-pro-18")]
    [InlineData("ledpar-18x7-rgbwauv")]
    [InlineData("My_Type.v2")]
    public void Normal_fixture_ids_are_safe_file_names(string id) => Assert.True(RequestGuard.SafeFileId(id));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("../../evil")]
    [InlineData("..\\..\\evil")]
    [InlineData("a/b")]
    [InlineData("C:\\Windows\\x")]
    [InlineData("/etc/x")]
    [InlineData("..")]
    [InlineData(".hidden")]
    [InlineData("a b")]
    public void Ids_that_could_leave_the_fixtures_folder_are_not(string id) => Assert.False(RequestGuard.SafeFileId(id));

    [Fact]
    public void Very_long_ids_are_not_safe() => Assert.False(RequestGuard.SafeFileId(new string('a', 81)));
}
