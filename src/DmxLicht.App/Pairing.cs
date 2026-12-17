using System.Security.Cryptography;
using System.Text;
using DmxLicht.Core.Engine;
using DmxLicht.Core.Storage;

namespace DmxLicht.App;

/// <summary>
/// Pairing phones and tablets: a 6-digit code (also inside the QR code) turns into a long secret in a cookie on
/// that device. Without it, devices on the network get only the pairing screen. This PC itself, trigger links
/// with the key, and Companion (key) are always allowed. The code is fixed (saved in the settings): it stays the
/// same after pairing and after a restart, until "New code". Guessing is rate-limited.
/// </summary>
static class Pairing
{
    public const string Cookie = "dmxdev";
    static string code = NewCodeValue();
    static LightEngine owner;
    static readonly GuessLimiter attempts = new(8, TimeSpan.FromMinutes(1));

    public static string Code => code;
    /// <summary>Raised with the new code (the Linux build shows it in the journal and in koppelcode.txt).</summary>
    public static event Action<string> CodeChanged;

    /// <summary>At start: the saved code, or a new one that is saved. Before, every start and every pairing made a new code.</summary>
    public static void Init(LightEngine engine)
    {
        owner = engine;
        string saved = engine.Read(s => s.Settings.PairCode);
        if (IsValid(saved)) code = saved;
        else Save(code);
    }

    static bool IsValid(string c) => c is { Length: 6 } && c.All(char.IsAsciiDigit);
    static void Save(string c) => owner?.Change(s => s.Settings.PairCode = c, undoable: false);

    /// <summary>A new code ("New code"): devices paired before stay paired, the old code stops working.</summary>
    public static string NewCode()
    {
        code = NewCodeValue();
        Save(code);
        CodeChanged?.Invoke(code);
        return code;
    }
    static string NewCodeValue() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Is this request from a paired device (by its cookie)? Updates "last seen" at most every 10 minutes.</summary>
    public static bool IsPaired(LightEngine engine, string token)
    {
        if (string.IsNullOrEmpty(token)) return false;
        string h = Hash(token);
        PairedDevice d = engine.Read(s => s.Settings.Devices?.FirstOrDefault(x => x.TokenHash == h));
        if (d == null) return false;
        if (DateTime.Now - d.LastSeen > TimeSpan.FromMinutes(10))
            engine.Change(s => { var x = s.Settings.Devices.FirstOrDefault(y => y.Id == d.Id); if (x != null) x.LastSeen = DateTime.Now; }, undoable: false);
        return true;
    }

    /// <summary>Checks the code; on success stores a new device and returns its secret (for the cookie), else null.</summary>
    public static (string Token, string Error) TryPair(LightEngine engine, string given, string name, System.Net.IPAddress address)
    {
        var now = DateTime.UtcNow;
        string ip = address?.ToString();
        string who = RequestGuard.GuessKey(address);
        if (attempts.Blocked(who, now)) return (null, "too many attempts, wait a minute");
        if (string.IsNullOrWhiteSpace(given) || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given.Trim()), Encoding.UTF8.GetBytes(code)))
        {
            attempts.Failed(who, now);
            return (null, "wrong code");
        }
        string token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var dev = new PairedDevice { Name = string.IsNullOrWhiteSpace(name) ? "Telefoon" : name.Trim()[..Math.Min(60, name.Trim().Length)], TokenHash = Hash(token) };
        engine.Change(s => { s.Settings.Devices ??= new(); s.Settings.Devices.Add(dev); }, undoable: false);
        attempts.Succeeded(who);
        DmxLicht.Core.Log.Write("Apparaat gekoppeld: " + dev.Name + " (" + ip + ")");
        return (token, null);
    }
}
