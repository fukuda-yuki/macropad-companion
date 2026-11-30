using MacropadCompanion.Core.Config;
using MacropadCompanion.Core.Input;

namespace MacropadCompanion.Core.Tests;

[TestClass]
public sealed class PressDetectorTests
{
    // doublePressMs 350, holdMs 600; Windows repeats after 500 ms, then every 33 ms.
    static readonly ConfigOptions Options = new(350, 600, 47613);
    static readonly KeyRepeat Repeat = new(500, 33);

    static PressDetector Detector(params (string Input, PressKind On)[] bindings) =>
        new((input, on) => on == PressKind.Press || bindings.Contains((input, on)), Options, Repeat);

    /// <summary>Feed key events at the given times, call OnTick at every deadline, and return what was decided.</summary>
    static List<PressEvent> Run(PressDetector d, string input, params long[] times)
    {
        var events = new List<PressEvent>();
        foreach (long t in times)
        {
            Drain(d, events, t - 1);
            events.AddRange(d.OnKey(input, t));
        }
        Drain(d, events, long.MaxValue);
        return events;
    }

    static void Drain(PressDetector d, List<PressEvent> events, long until)
    {
        while (d.NextDeadlineMs is long next && next <= until) events.AddRange(d.OnTick(next));
    }

    /// <summary>Key events of a key held from start for the given time, with Windows repeats.</summary>
    static long[] Held(long start, long ms)
    {
        var list = new List<long> { start };
        for (long t = start + Repeat.DelayMs; t <= start + ms; t += Repeat.IntervalMs) list.Add(t);
        return [.. list];
    }

    static string Kinds(List<PressEvent> events) => string.Join(",", events.Select(e => e.Kind.ToConfig()));

    [TestMethod]
    public void WithoutDoubleOrHoldEveryEventIsAPressAtOnce()
    {
        PressDetector d = Detector();
        IReadOnlyList<PressEvent> e = d.OnKey("knobC.right", 1000);
        Assert.HasCount(1, e);
        Assert.AreEqual(PressKind.Press, e[0].Kind);
        Assert.AreEqual(1000, e[0].AtMs);
        Assert.IsNull(d.NextDeadlineMs);
        // A fast knob: every click counts.
        Assert.AreEqual("press,press,press,press", Kinds(Run(d, "knobC.right", 2000, 2030, 2060, 2090)));
    }

    [TestMethod]
    public void DoubleBindingWaitsForTheSecondPress()
    {
        PressDetector d = Detector(("approve", PressKind.Double));
        Assert.IsEmpty(d.OnKey("approve", 0));
        Assert.IsTrue(d.IsWaiting("approve"));
        Assert.AreEqual(350, d.NextDeadlineMs);
        IReadOnlyList<PressEvent> e = d.OnTick(350);
        Assert.AreEqual("press", Kinds([.. e]));
    }

    [TestMethod]
    public void TwoPressesInsideTheWindowAreADoublePress()
    {
        Assert.AreEqual("double", Kinds(Run(Detector(("approve", PressKind.Double)), "approve", 0, 200)));
        Assert.AreEqual("double", Kinds(Run(Detector(("approve", PressKind.Double)), "approve", 0, 350)));
    }

    [TestMethod]
    public void TwoPressesFarApartAreTwoPresses() =>
        Assert.AreEqual("press,press", Kinds(Run(Detector(("approve", PressKind.Double)), "approve", 0, 1500)));

    [TestMethod]
    public void ThreeFastPressesAreADoubleAndAPress() =>
        Assert.AreEqual("double,press", Kinds(Run(Detector(("approve", PressKind.Double)), "approve", 0, 150, 1000)));

    [TestMethod]
    public void HoldingAKeyWithAHoldBindingIsAHold()
    {
        List<PressEvent> e = Run(Detector(("focusKey", PressKind.Hold)), "focusKey", Held(0, 2000));
        Assert.AreEqual("hold", Kinds(e));
        Assert.IsTrue(e[0].AtMs is >= 600 and < 650, $"decided at {e[0].AtMs}");
    }

    [TestMethod]
    public void AShortPressOfAHoldKeyIsAPressAfterTheRepeatDelay()
    {
        List<PressEvent> e = Run(Detector(("focusKey", PressKind.Hold)), "focusKey", 0);
        Assert.AreEqual("press", Kinds(e));
        Assert.AreEqual(Repeat.DelayMs + PressDetector.LateRepeatSlackMs, e[0].AtMs);
    }

    [TestMethod]
    public void HeldShorterThanHoldMsIsAPress()
    {
        // Held for 550 ms: two repeats, then released before 600 ms.
        List<PressEvent> e = Run(Detector(("focusKey", PressKind.Hold)), "focusKey", Held(0, 540));
        Assert.AreEqual("press", Kinds(e));
    }

    [TestMethod]
    public void HoldingAKeyWithoutAHoldBindingIsOnePress() =>
        Assert.AreEqual("press", Kinds(Run(Detector(("approve", PressKind.Double)), "approve", Held(0, 3000))));

    [TestMethod]
    public void HoldThenPressAgain()
    {
        long[] times = [.. Held(0, 1000), 2000];
        Assert.AreEqual("hold,press", Kinds(Run(Detector(("focusKey", PressKind.Hold)), "focusKey", times)));
    }

    [TestMethod]
    public void DoubleAndHoldOnTheSameKey()
    {
        var both = new[] { ("k", PressKind.Double), ("k", PressKind.Hold) };
        Assert.AreEqual("double", Kinds(Run(Detector(both), "k", 0, 200)));
        Assert.AreEqual("hold", Kinds(Run(Detector(both), "k", Held(0, 1000))));
        Assert.AreEqual("press", Kinds(Run(Detector(both), "k", 0)));
    }

    [TestMethod]
    public void DoublePressWorksWhenTheRepeatDelayIsShort()
    {
        // Keyboard delay 0 (250 ms) is shorter than doublePressMs: a second press at 300 ms is still a double press.
        var d = new PressDetector((i, on) => on == PressKind.Double, Options, new KeyRepeat(250, 33));
        Assert.AreEqual("double", Kinds(Run(d, "approve", 0, 300)));
    }

    [TestMethod]
    public void InputsAreIndependent()
    {
        PressDetector d = Detector(("a", PressKind.Double));
        Assert.IsEmpty(d.OnKey("a", 0));
        Assert.AreEqual("press", Kinds([.. d.OnKey("b", 100)]));
        Assert.AreEqual("double", Kinds([.. d.OnKey("a", 200)]));
    }

    [TestMethod]
    [DataRow(0, 31, 250, 33)]
    [DataRow(1, 31, 500, 33)]
    [DataRow(3, 0, 1000, 400)]
    public void ReadsTheWindowsRepeatSettings(int delay, int speed, int delayMs, int intervalMs) =>
        Assert.AreEqual(new KeyRepeat(delayMs, intervalMs), KeyRepeat.FromWindows(delay, speed));

    // ---- with the release of the key (D-043)

    static PressDetector Seen(string[] wantsRelease, params (string Input, PressKind On)[] bindings) =>
        new((input, on) => on == PressKind.Press || bindings.Contains((input, on)), Options, Repeat,
            seesRelease: true, wantsRelease: wantsRelease.Contains);

    static PressDetector Seen(params (string Input, PressKind On)[] bindings) => Seen([], bindings);

    /// <summary>Feed "down" and "up" at the given times, call OnTick at every deadline, and return what was decided.</summary>
    static List<PressEvent> Play(PressDetector d, string input, params (long At, string What)[] steps)
    {
        var events = new List<PressEvent>();
        foreach ((long at, string what) in steps)
        {
            Drain(d, events, at - 1);
            events.AddRange(what == "up" ? d.OnRelease(input, at) : d.OnKey(input, at));
        }
        Drain(d, events, long.MaxValue);
        return events;
    }

    /// <summary>A key held from start for the given time: the first event, the Windows repeats, and the release.</summary>
    static (long, string)[] HeldThenUp(long start, long ms) =>
        [.. Held(start, ms - 1).Select(t => (t, "down")), (start + ms, "up")];

    static string Timed(List<PressEvent> events) => string.Join(",", events.Select(e => $"{e.Kind.ToConfig()}@{e.AtMs}"));

    [TestMethod]
    public void WithReleaseAShortPressOfAHoldKeyIsDecidedWhenTheKeyGoesUp() =>
        Assert.AreEqual("press@80", Timed(Play(Seen(("stop", PressKind.Hold)), "stop", (0, "down"), (80, "up"))));

    [TestMethod]
    public void WithReleaseAHoldIsDecidedAtHoldMsWhileTheKeyIsDown()
    {
        PressDetector d = Seen(("stop", PressKind.Hold));
        Assert.AreEqual("hold@600", Timed(Play(d, "stop", HeldThenUp(0, 1500))));
        Assert.IsNull(d.NextDeadlineMs);
        Assert.IsEmpty(d.DownInputs);
    }

    [TestMethod]
    public void WithReleaseAHoldDoesNotNeedTheRepeatsOfWindows() =>
        Assert.AreEqual("hold@600", Timed(Play(Seen(("stop", PressKind.Hold)), "stop", (0, "down"), (1500, "up"))));

    [TestMethod]
    public void WithReleaseAKeyLetGoJustBeforeHoldMsIsAPress() =>
        Assert.AreEqual("press@590", Timed(Play(Seen(("stop", PressKind.Hold)), "stop", HeldThenUp(0, 590))));

    [TestMethod]
    public void WithReleaseHoldThenPressAgain() =>
        Assert.AreEqual("hold@600,press@2050", Timed(Play(Seen(("stop", PressKind.Hold)), "stop",
            [.. HeldThenUp(0, 1000), (2000, "down"), (2050, "up")])));

    [TestMethod]
    public void WithReleaseADoubleBindingStillWaitsForTheSecondPress()
    {
        var d = ("approve", PressKind.Double);
        Assert.AreEqual("press@350", Timed(Play(Seen(d), "approve", (0, "down"), (50, "up"))));
        Assert.AreEqual("double@200", Timed(Play(Seen(d), "approve", (0, "down"), (50, "up"), (200, "down"), (250, "up"))));
        Assert.AreEqual("press@350,press@1850", Timed(Play(Seen(d), "approve", (0, "down"), (50, "up"), (1500, "down"), (1550, "up"))));
        // Held without a hold binding: one press when the double-press window ends, and nothing at the release.
        Assert.AreEqual("press@350", Timed(Play(Seen(d), "approve", HeldThenUp(0, 3000))));
    }

    [TestMethod]
    public void WithReleaseDoubleAndHoldOnTheSameKey()
    {
        var both = new[] { ("k", PressKind.Double), ("k", PressKind.Hold) };
        Assert.AreEqual("double@200", Timed(Play(Seen(both), "k", (0, "down"), (50, "up"), (200, "down"), (250, "up"))));
        Assert.AreEqual("hold@600", Timed(Play(Seen(both), "k", HeldThenUp(0, 1000))));
        Assert.AreEqual("press@350", Timed(Play(Seen(both), "k", (0, "down"), (50, "up"))));
        // Released after the double-press window, before holdMs: decided at the release.
        Assert.AreEqual("press@450", Timed(Play(Seen(both), "k", (0, "down"), (450, "up"))));
    }

    [TestMethod]
    public void WithReleaseAKnobKeyIsStillAPressOnEveryEvent()
    {
        PressDetector d = Seen();
        Assert.AreEqual("press@0,press@30,press@60", Timed(Play(d, "knobC.right", (0, "down"), (30, "down"), (60, "down"))));
        Assert.IsEmpty(d.DownInputs);
        Assert.IsEmpty(d.OnRelease("knobC.right", 70));
    }

    [TestMethod]
    public void AnInputThatWantsItsReleaseGetsThePressAtOnceAndTheReleaseWithTheTimeHeld()
    {
        PressDetector d = Seen(["dictation"]);
        Assert.AreEqual("press@0", Timed([.. d.OnKey("dictation", 0)]));
        CollectionAssert.AreEqual(new[] { "dictation" }, d.DownInputs.ToArray());
        // The repeats of Windows while the key is down are not new presses.
        Assert.IsEmpty(d.OnKey("dictation", 500));
        Assert.IsEmpty(d.OnKey("dictation", 533));
        IReadOnlyList<PressEvent> up = d.OnRelease("dictation", 900);
        Assert.AreEqual("release@900", Timed([.. up]));
        Assert.AreEqual(900, up[0].HeldMs);
        Assert.IsEmpty(d.DownInputs);
        // A short tap: press, then release.
        List<PressEvent> tap = Play(d, "dictation", (2000, "down"), (2060, "up"));
        Assert.AreEqual("press@2000,release@2060", Timed(tap));
        Assert.AreEqual(60, tap[1].HeldMs);
    }

    [TestMethod]
    public void AMissedReleaseDoesNotLeaveTheKeyStuck()
    {
        // The release at about 50 was never reported, so the key looks held: a hold at holdMs. The next key event
        // comes too late to be a repeat: the old press is closed, and the new one is decided as usual.
        PressDetector d = Seen(("stop", PressKind.Hold));
        Assert.AreEqual("hold@600,press@2050", Timed(Play(d, "stop", (0, "down"), (2000, "down"), (2050, "up"))));
        Assert.IsEmpty(d.DownInputs);
    }

    [TestMethod]
    public void WithoutSeesReleaseAReleaseIsIgnored()
    {
        PressDetector d = Detector(("focusKey", PressKind.Hold));
        Assert.IsEmpty(d.OnKey("focusKey", 0));
        Assert.IsEmpty(d.OnRelease("focusKey", 50));
        Assert.IsEmpty(d.DownInputs);
    }

    [TestMethod]
    public void OnlyInputsWithADoubleOrHoldBindingOrAWantedReleaseAreTracked()
    {
        var d = new PressDetector((input, kind) => input == "approve" && kind == PressKind.Hold, ConfigOptions.Default, KeyRepeat.Default,
            seesRelease: true, wantsRelease: input => input == "dictation");
        Assert.IsTrue(d.Tracks("approve"));
        Assert.IsTrue(d.Tracks("dictation"));
        Assert.IsFalse(d.Tracks("knob.left")); // a knob key is a press at once, however fast it comes
    }
}
