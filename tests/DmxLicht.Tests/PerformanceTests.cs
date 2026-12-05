using System.Drawing;
using System.Text.Json;
using DmxLicht.Core.Effects;
using DmxLicht.Core.Show;
using DmxLicht.Core.Storage;

namespace DmxLicht.Tests;

/// <summary>The December 2026 performance pass (Raspberry Pi): faster, smaller, and the light looks exactly the same.</summary>
public class PerformanceTests
{
    [Fact]
    public void SeededRandomGivesTheSameNumbersAsRandom()
    {
        // twice through the same seeds: the second round comes from the cache
        for (int round = 0; round < 2; round++)
            for (int seed = -3000; seed < 60000; seed += 13)
            {
                var a = new Random(seed);
                var b = new SeededRandom(seed);
                for (int k = 0; k < 6; k++)
                {
                    Assert.Equal(a.Next(360), b.Next(360));
                    Assert.Equal(a.Next(0, 45), b.Next(0, 45));
                    Assert.Equal(a.NextDouble(), b.NextDouble());
                }
            }
        foreach (int seed in new[] { int.MinValue, int.MaxValue, 0, -1, 1 })
            Assert.Equal(new Random(seed).Next(1000), new SeededRandom(seed).Next(1000));
    }

    [Fact]
    public void DefaultLampColoursAreNotSavedButStillThere()
    {
        var e = new EffectSettings();
        string json = JsonSerializer.Serialize(e, Json.Compact);
        Assert.Contains("\"lampColors\":[]", json);
        EffectSettings back = JsonSerializer.Deserialize<EffectSettings>(json, Json.Compact)!;
        for (int i = 0; i < 70; i++) Assert.Equal(e.LampColor(i).ToArgb(), back.LampColor(i).ToArgb());
    }

    [Fact]
    public void ChangedLampColoursAreKept()
    {
        var e = new EffectSettings { ColorPerLamp = true };
        e.LampColors[2] = Color.FromArgb(0x12, 0x34, 0x56);
        string json = JsonSerializer.Serialize(e, Json.Compact);
        Assert.Contains("\"lampColors\":[\"#00FF00\",\"#FF0000\",\"#123456\"]", json);
        EffectSettings back = JsonSerializer.Deserialize<EffectSettings>(json, Json.Compact)!;
        Assert.Equal(Color.FromArgb(0x12, 0x34, 0x56).ToArgb(), back.LampColor(2).ToArgb());
        Assert.Equal(e.LampColor(3).ToArgb(), back.LampColor(3).ToArgb());   // the defaults after it
        // an old show file with all 64 written out still reads the same
        string old = "{\"lampColors\":[" + string.Join(",", EffectSettings.DefaultLampColors().Select(c => "\"" + DmxLicht.Core.ColorUtil.Hex(c) + "\"")) + "]}";
        Assert.Equal(64, JsonSerializer.Deserialize<EffectSettings>(old, Json.Compact)!.LampColors.Length);
    }

    [Fact]
    public void ATimelineClipStaysSmall()
    {
        var clip = new TimelineClip { Kind = ClipKind.Effect, Effect = new EffectSettings { EffectIndex = 3 } };
        Assert.True(JsonSerializer.Serialize(clip, Json.Compact).Length < 400);   // was ~1 kB, mostly default colours
    }

    [Fact]
    public void ANewEffectDoesNotShareItsColoursWithOthers()
    {
        var a = new EffectSettings();
        var b = new EffectSettings();
        a.LampColors[0] = Color.Black;
        Assert.NotEqual(Color.Black.ToArgb(), b.LampColors[0].ToArgb());
        Assert.NotEqual(Color.Black.ToArgb(), EffectSettings.DefaultLampColor(0).ToArgb());
    }
}
