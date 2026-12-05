using System.Drawing;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DmxLicht.Core.Effects;

/// <summary>Which settings an effect actually uses (the UI only enables those).</summary>
[Flags]
public enum EffectParams
{
    None = 0,
    ColorA = 1,
    ColorB = 2,
    Step = 4,
    OnOff = 8,
    Delay = 16,
    /// <summary>Reacts to the sound itself: needs "Listen" on the music page.</summary>
    Audio = 32,
    /// <summary>Follows the beat: works with tap tempo or listening.</summary>
    Beat = 64,
}

/// <summary>The chosen effect and its settings.</summary>
public sealed class EffectSettings
{
    public int EffectIndex { get; set; } = 8;
    /// <summary>When set, the user's own chase with this id runs instead of a library effect.</summary>
    public string ChaseId { get; set; }
    /// <summary>Follow the PC screen's colours (ambilight) instead of a library effect.</summary>
    public bool ScreenSync { get; set; }
    public int StepMs { get; set; } = 400;
    public int OnMs { get; set; } = 300;
    public int OffMs { get; set; } = 300;
    public int DelayMs { get; set; } = 150;
    public Color ColorA { get; set; } = Color.FromArgb(0, 255, 0);
    public Color ColorB { get; set; } = Color.FromArgb(255, 0, 0);

    /// <summary>Use <see cref="LampColors"/> instead of colour A (only for effects that use colour A).</summary>
    public bool ColorPerLamp { get; set; }
    /// <summary>
    /// Colour per head; heads beyond the list cycle through the default colours. Saved and sent without the default
    /// colours at the end (usually all 64 of them): every effect in a clip, preset or layer carried ~650 bytes of
    /// defaults, which made show.json and every screen update many times bigger than needed.
    /// </summary>
    [JsonConverter(typeof(LampColorsConverter))]
    public Color[] LampColors { get; set; } = DefaultLampColors();

    static readonly string[] DefHex = { "#00FF00", "#FF0000", "#0000FF", "#FFFF00", "#FF00FF", "#00FFFF" };
    static readonly Color[] Defaults = MakeDefaults();

    static Color[] MakeDefaults()
    {
        var c = new Color[64];
        for (int i = 0; i < c.Length; i++) c[i] = ColorUtil.ParseHex(DefHex[i % 6], Color.White);
        return c;
    }

    /// <summary>The default colour of head <paramref name="head"/> (the six colours, round and round).</summary>
    public static Color DefaultLampColor(int head) => Defaults[head % 6];

    public Color LampColor(int head) =>
        LampColors != null && head < LampColors.Length ? LampColors[head] : DefaultLampColor(head);

    /// <summary>A copy of the 64 default colours (parsed once: every new effect used to parse 64 hex strings).</summary>
    public static Color[] DefaultLampColors() => (Color[])Defaults.Clone();

    /// <summary>Writes the colours up to the last one that differs from the default; reading fills in nothing more.</summary>
    sealed class LampColorsConverter : JsonConverter<Color[]>
    {
        public override Color[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null) return null;
            if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("Expected array");
            var list = new List<Color>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                list.Add(reader.TokenType == JsonTokenType.String ? ColorUtil.ParseHex(reader.GetString() ?? "", DefaultLampColor(list.Count)) : DefaultLampColor(list.Count));
            return list.ToArray();
        }

        public override void Write(Utf8JsonWriter writer, Color[] value, JsonSerializerOptions options)
        {
            int n = value.Length;
            while (n > 0 && value[n - 1].ToArgb() == DefaultLampColor(n - 1).ToArgb()) n--;
            writer.WriteStartArray();
            for (int i = 0; i < n; i++) writer.WriteStringValue(ColorUtil.Hex(value[i]));
            writer.WriteEndArray();
        }
    }
}
