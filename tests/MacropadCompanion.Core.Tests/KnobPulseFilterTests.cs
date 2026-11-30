using MacropadCompanion.Core.Config;
using MacropadCompanion.Core.Input;

namespace MacropadCompanion.Core.Tests;

/// <summary>One click of knob C sends its key twice on the DOIO KB16-01; it must count as one step (#69).</summary>
[TestClass]
public sealed class KnobPulseFilterTests
{
    static int Count(KnobPulseFilter f, params (string Input, long Ms)[] keys) => keys.Count(k => f.Pass(k.Input, k.Ms));

    [TestMethod]
    public void OneClickOfTwoKeysIsOneStep()
    {
        // Times from the owner's log of 2026-11-30: two keys 65 to 125 ms apart for each click.
        var f = new KnobPulseFilter(2);
        Assert.IsTrue(f.Pass("knobC.right", 1000));
        Assert.IsFalse(f.Pass("knobC.right", 1079));
        Assert.IsTrue(f.Pass("knobC.left", 5000));
        Assert.IsFalse(f.Pass("knobC.left", 5065));
    }

    [TestMethod]
    public void AFastTurnOfFourClicksIsFourSteps()
    {
        // The owner turned four clicks fast: eight keys, 50 to 290 ms apart.
        var f = new KnobPulseFilter(2);
        Assert.AreEqual(4, Count(f, ("r", 554), ("r", 605), ("r", 758), ("r", 845), ("r", 1132), ("r", 1209), ("r", 1491), ("r", 1683)));
    }

    [TestMethod]
    public void TurningBackStartsANewClick()
    {
        var f = new KnobPulseFilter(2);
        // A key was lost: one right key, then the knob turns left at once.
        Assert.AreEqual(2, Count(f, ("r", 0), ("l", 100), ("l", 170)));
    }

    [TestMethod]
    public void APauseStartsANewClick()
    {
        var f = new KnobPulseFilter(2);
        // A single key, then after a pause the next click.
        Assert.AreEqual(2, Count(f, ("r", 0), ("r", 0 + KnobPulseFilter.ResetMs + 1), ("r", KnobPulseFilter.ResetMs + 70)));
    }

    [TestMethod]
    public void OneKeyPerClickPassesEverything()
    {
        var f = new KnobPulseFilter(1);
        Assert.AreEqual(3, Count(f, ("r", 0), ("r", 10), ("r", 20)));
    }

    [TestMethod]
    public void ClassMatchesAWordOfTheClass()
    {
        // Claude Desktop's input box has the class "tiptap ProseMirror"; v0.8.1 looked for "ProseMirror" only.
        var q = new UiaQuery("Edit", "ProseMirror", [], [], []);
        Assert.IsTrue(q.ClassMatches("tiptap ProseMirror"));
        Assert.IsTrue(q.ClassMatches("tiptap ProseMirror ProseMirror-focused"));
        Assert.IsTrue(q.ClassMatches("ProseMirror"));
        Assert.IsFalse(q.ClassMatches("ProseMirror-focused"));
        Assert.IsFalse(q.ClassMatches(""));
        Assert.IsTrue(new UiaQuery("Edit", null, [], [], []).ClassMatches(null));
    }
}
