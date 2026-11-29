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
}
