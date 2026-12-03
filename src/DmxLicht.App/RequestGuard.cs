using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace DmxLicht.App;

/// <summary>
/// The pure checks behind the web server's front door (who counts as "this PC", cross-site requests, guessing limits,
/// safe file names). No ASP.NET types, so the tests can use this file directly.
/// </summary>
static class RequestGuard
{
    /// <summary>
    /// A request a browser made for a page from another site: its Origin is not this server, or the browser itself says
    /// "cross-site". This PC is trusted without pairing, so without this check any web page open in a browser on the PC
    /// could post to the API or read the live socket through it. Programs (Companion, Home Assistant, curl) send
    /// neither header and are not affected.
    /// </summary>
    public static bool CrossSite(string origin, string secFetchSite, string host)
    {
        if (string.Equals(secFetchSite, "cross-site", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.IsNullOrEmpty(origin)) return false;
        // "null": a sandboxed frame or a data: page, which is exactly how a page hides where it comes from
        if (!Uri.TryCreate(origin, UriKind.Absolute, out Uri o) || (o.Scheme != Uri.UriSchemeHttp && o.Scheme != Uri.UriSchemeHttps)) return true;
        return !string.Equals(o.Authority, host ?? "", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// May a request that arrives over loopback with this Host name count as this PC? A browser on the PC uses an IP
    /// address, localhost or the computer's own name. Any other name points at 127.0.0.1 from outside (DNS rebinding):
    /// a web page on such a name is "same-origin" with us, so only its name gives it away.
    /// </summary>
    public static bool TrustedLocalHost(string host, IEnumerable<string> ownNames)
    {
        if (string.IsNullOrWhiteSpace(host)) return true;                  // no Host header: not a browser
        string h = host.Trim().TrimEnd('.');
        if (h.StartsWith('[') || IPAddress.TryParse(h, out _)) return true;  // an address cannot be rebound
        if (h.Equals("localhost", StringComparison.OrdinalIgnoreCase) || h.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)) return true;
        foreach (string n in ownNames ?? Enumerable.Empty<string>())
            if (!string.IsNullOrWhiteSpace(n) && h.Equals(n.Trim().TrimEnd('.'), StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>
    /// Who is guessing (pairing codes, PINs): an IPv4 address, or the /64 network of an IPv6 address, because one IPv6
    /// device can pick any address in its /64 and would otherwise get a fresh set of guesses with every one.
    /// </summary>
    public static string GuessKey(IPAddress ip)
    {
        if (ip == null) return "?";
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily != AddressFamily.InterNetworkV6) return ip.ToString();
        byte[] b = ip.GetAddressBytes();
        Array.Clear(b, 8, 8);
        return new IPAddress(b) + "/64";
    }

    /// <summary>
    /// A fixture type id that is safe as a file name in the Fixtures folder: letters, digits, '-', '_' and '.', no "..",
    /// at most 80 characters. Ids come from the UI and from imported files; anything else could point outside the folder.
    /// </summary>
    public static bool SafeFileId(string id) =>
        id != null && id.Length <= 80 && !id.Contains("..") && Regex.IsMatch(id, @"^[A-Za-z0-9][A-Za-z0-9._-]*$");
}

/// <summary>
/// Counts wrong guesses per guesser (see <see cref="RequestGuard.GuessKey"/>): after <c>max</c> wrong ones within
/// <c>window</c> that guesser is refused until the window has passed. Keeps a bounded number of entries.
/// </summary>
sealed class GuessLimiter(int max, TimeSpan window)
{
    readonly ConcurrentDictionary<string, (int Count, DateTime Since)> wrong = new();

    /// <summary>Too many wrong guesses lately? Checked before looking at the guess itself.</summary>
    public bool Blocked(string key, DateTime now) =>
        wrong.TryGetValue(key, out var w) && now - w.Since <= window && w.Count >= max;

    public void Failed(string key, DateTime now)
    {
        // a flood of different addresses must not grow this without end
        if (wrong.Count > 4096)
            foreach (var kv in wrong)
                if (now - kv.Value.Since > window) wrong.TryRemove(kv.Key, out _);
        wrong.AddOrUpdate(key, _ => (1, now), (_, o) => now - o.Since > window ? (1, now) : (o.Count + 1, o.Since));
    }

    public void Succeeded(string key) => wrong.TryRemove(key, out _);

    /// <summary>How many guessers are remembered (for the tests).</summary>
    public int Count => wrong.Count;
}
