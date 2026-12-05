using System.Text.Json;
using DmxLicht.Core;
using DmxLicht.Core.Control;
using DmxLicht.Core.Effects;
using DmxLicht.Core.Engine;
using DmxLicht.Core.Fixtures;
using DmxLicht.Core.Output;
using DmxLicht.Core.Show;
using DmxLicht.Core.Storage;

namespace DmxLicht.Tests;

/// <summary>The bugs found in the December 2026 review, each pinned down.</summary>
public class ReviewFixTests
{
    static (LightEngine engine, CaptureOutput output) Engine()
    {
        var show = new ShowFile
        {
            Patch =
            {
                new PatchedFixture { Id = "a", Name = "Links", TypeId = "generic-rgb", Mode = "3ch", Address = 1 },
                new PatchedFixture { Id = "b", Name = "Rechts", TypeId = "generic-rgb", Mode = "3ch", Address = 4 },
            },
            Groups = { new FixtureGroup { Id = "g", Name = "Voor", FixtureIds = { "b" } } },
        };
        var output = new CaptureOutput();
        return (new LightEngine(show, output, null), output);
    }

    static void WaitFor(Func<bool> cond, string what, int ms = 3000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond())
        {
            if (sw.ElapsedMilliseconds > ms) Assert.Fail("timed out waiting for: " + what);
            Thread.Sleep(5);
        }
    }

    [Fact]
    public void BlackoutActsAtOnceDuringALongFade()
    {
        var (e, o) = Engine();
        using (e)
        {
            e.Start();
            e.Change(s => { s.State.Look("a").On = true; s.State.Look("a").Color = ColorRef.Palette("red"); }, cut: true);
            WaitFor(() => o.Last[1] > 200, "red");
            // a long fade to blue (a wake-up), then the top bar's Blackout
            e.Change(s => s.State.Look("a").Color = ColorRef.Palette("blue"), fade: 60_000);
            e.ChangeMaster(st => st.Blackout = true);
            WaitFor(() => o.Last[1] == 0 && o.Last[2] == 0 && o.Last[3] == 0, "black at once");
            // blackout off: the fade carries on (still mostly red after a moment, not jumped to blue)
            e.ChangeMaster(st => st.Blackout = false);
            WaitFor(() => o.Last[1] > 150, "the fade back");
            Assert.True(o.Last[3] < 100);
        }
    }

    [Fact]
    public void OffWithoutGroupAlsoEndsAnEffectOnChosenLamps()
    {
        var (e, _) = Engine();
        using (e)
        {
            e.Change(s => Selection.StartEffect(s.State, new[] { "a" }, new EffectSettings { EffectIndex = 3 }));
            Assert.Equal("ok", Commands.Run(e, "off"));
            Assert.DoesNotContain(e.Show.State.Layers, l => l.FixtureIds != null);
            Assert.False(e.Show.State.Looks["a"].On);
        }
    }

    [Fact]
    public void AMissingGroupIsAnErrorNotAllLamps()
    {
        var (e, _) = Engine();
        using (e)
        {
            Assert.StartsWith("group not found", Commands.Run(e, "effect 1 Podium"));
            Assert.Empty(e.Show.State.Layers);
            Assert.Equal(OutputMode.Static, e.Show.State.Mode);
            Assert.StartsWith("group not found", Commands.Run(e, "color red Podium"));
            Assert.StartsWith("group not found", Commands.Validate(e, "off Podium"));
            Assert.Null(Commands.Validate(e, "color red Voor"));
        }
    }

    [Fact]
    public void AColourForOneGroupLeavesTheEffectOnTheOthers()
    {
        var (e, _) = Engine();
        using (e)
        {
            Assert.Equal("ok", Commands.Run(e, "effect 1"));
            Assert.Equal(OutputMode.Effect, e.Show.State.Mode);
            Assert.Equal("ok", Commands.Run(e, "color blue Voor"));
            Assert.Equal(OutputMode.Effect, e.Show.State.Mode);   // the effect runs on
            Assert.Contains("b", e.Show.State.Held);               // Voor shows its colour
        }
    }

    [Fact]
    public void APresetForSomeLampsKeepsItsOwnEffect()
    {
        // saved while "effect 7" ran on lamp a only (a selection effect), the rest static
        var st = new ShowState();
        st.Looks["a"] = new FixtureLook { On = true, Color = ColorRef.Palette("red") };
        Selection.StartEffect(st, new[] { "a" }, new EffectSettings { EffectIndex = 7 });
        var scene = new Scene { Id = "p", State = SceneOps.Capture(st), Lamps = new() { "a" } };

        // now a different effect runs everywhere; the preset comes back on lamp a
        var now = new ShowState { Mode = OutputMode.Effect, Effect = new EffectSettings { EffectIndex = 2 } };
        Selection.ApplyScene(scene, now, new[] { "a" });
        EffectLayer mine = Assert.Single(now.Layers, l => l.FixtureIds?.Contains("a") == true);
        Assert.Equal(7, mine.Effect.EffectIndex);
        Assert.StartsWith(Selection.ScenePrefix + "p", mine.GroupId);
    }

    [Fact]
    public void TimelineEditsAreAStepOfTheirOwnForUndo()
    {
        var (e, _) = Engine();
        using (e)
        {
            e.Change(s => s.State.Look("a").Color = ColorRef.Palette("red"));
            Thread.Sleep(900);   // not coalesced with the next step
            e.WithTimeline((_, s) => s.Timelines.Add(new Timeline { Id = "t1" }), undoable: true);
            Assert.True(e.Undo());
            Assert.Empty(e.Show.Timelines);                                  // the timeline step goes first
            Assert.Equal("red", e.Show.State.Looks["a"].Color.Key);          // the colour is still there
        }
    }

    [Fact]
    public void BadNumbersAreRefusedAndNeverBreakSaving()
    {
        Assert.ThrowsAny<JsonException>(() => JsonSerializer.Deserialize<PatchedFixture>("{\"x\":1e400}", Json.Compact));
        Assert.ThrowsAny<JsonException>(() => JsonSerializer.Deserialize<PatchedFixture>("{\"x\":\"NaN\"}", Json.Compact));
        Assert.Equal(0.25, JsonSerializer.Deserialize<PatchedFixture>("{\"x\":\"0.25\"}", Json.Compact)!.X);
        // one that got in anyway is written as 0 instead of throwing
        string json = JsonSerializer.Serialize(new PatchedFixture { X = double.NaN }, Json.Compact);
        Assert.Contains("\"x\":0", json);
    }

    [Fact]
    public void DoubleLampIdsGetNewOnesAndTheRigStillBuilds()
    {
        var patch = new List<PatchedFixture>
        {
            new() { Id = "a", TypeId = "generic-rgb", Mode = "3ch", Address = 1 },
            new() { Id = "a", TypeId = "generic-rgb", Mode = "3ch", Address = 4 },
        };
        Assert.True(PatchedFixture.MakeIdsUnique(patch));
        Assert.NotEqual(patch[0].Id, patch[1].Id);
        Assert.Equal("a", patch[0].Id);
        // a rig from doubles (an old show file) builds anyway
        var dup = new List<PatchedFixture> { new() { Id = "x", TypeId = "generic-rgb", Mode = "3ch" }, new() { Id = "x", TypeId = "generic-rgb", Mode = "3ch", Address = 4 } };
        var groups = new List<FixtureGroup> { new() { Id = "g", FixtureIds = { "x" } }, new() { Id = "g", FixtureIds = { "x" } } };
        Rig rig = Rig.Build(dup, new FixtureLibrary(FixtureLibrary.BuiltIn()), groups);
        Assert.Single(rig.Groups);
    }

    [Fact]
    public void LampsAddedInOneGoFollowEachOtherFromTheAddress()
    {
        var used = new List<(int, int, int)>();
        var (u, a) = Rig.NextFreeFrom(used, 3, 1, 10);
        Assert.Equal((1, 10), (u, a));
        used.Add((1, 10, 3));
        Assert.Equal((1, 13), Rig.NextFreeFrom(used, 3, 1, 13));
        // something in the way: the first free spot after it
        used.Add((1, 16, 5));
        Assert.Equal((1, 21), Rig.NextFreeFrom(used, 3, 1, 16));
        // no room left in universe 1 from 511 on: the next universe
        Assert.Equal((2, 1), Rig.NextFreeFrom(used, 3, 1, 511));
    }

    [Fact]
    public void ALampPastChannel512DoesNotSpillIntoTheNextUniverse()
    {
        var patch = new List<PatchedFixture>
        {
            new() { Id = "late", TypeId = "generic-rgb", Mode = "3ch", Address = 511, Universe = 1 },
            new() { Id = "u2", TypeId = "generic-rgb", Mode = "3ch", Address = 1, Universe = 2 },
        };
        Rig rig = Rig.Build(patch, new FixtureLibrary(FixtureLibrary.BuiltIn()), null);
        var st = new ShowState();
        st.Looks["late"] = new FixtureLook { On = true, Color = ColorRef.Palette("white") };
        st.Looks["u2"] = new FixtureLook { On = false };
        byte[] f = FrameBuilder.Build(rig, st, 0);
        Assert.True(f[511] > 0 && f[512] > 0);   // its own channels
        Assert.Equal(0, f[513]);                  // universe 2, channel 1: not touched
    }

    [Fact]
    public void TheDongleClearsChannelsThatAreNoLongerUsed()
    {
        var d = new FakeDongle();
        var o = new UdmxOutput(d.Connect, new UdmxOptions { TickMs = 1, KeepAliveMs = 40, RetryDelayMs = 1, ReconnectMinMs = 5, ReconnectMaxMs = 20, NotFoundPollMs = 5, ProbeAfterFrames = 100000 }) { MinIntervalMs = 0 };
        o.Start();
        try
        {
            var f = new byte[513];
            f[100] = 255;
            o.SetFrame(f, 100);
            WaitFor(() => d.Buffer[99] == 255, "channel 100 on");
            // the lamp at 100 is gone: only 24 channels are in use now
            o.SetFrame(new byte[513], 24);
            WaitFor(() => d.Buffer[99] == 0, "channel 100 off again");
        }
        finally { o.Stop(); }
    }
}
