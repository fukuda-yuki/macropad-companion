using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Core.Tests;

[TestClass]
public sealed class NameSuggesterTests
{
    static readonly string[] Known = ["focusInput", "bringToFront", "effort", "sendKeys"];

    [TestMethod]
    [DataRow("focusImput", "focusInput")]
    [DataRow("FocusInput", "focusInput")]
    [DataRow("bringtofrnt", "bringToFront")]
    [DataRow("efort", "effort")]
    [DataRow("sendKyes", "sendKeys")]
    public void SuggestsTheClosestName(string typed, string expected) =>
        Assert.AreEqual(expected, NameSuggester.Suggest(typed, Known));

    [TestMethod]
    [DataRow("launchApp")]
    [DataRow("x")]
    public void SuggestsNothingWhenNothingIsClose(string typed) =>
        Assert.IsNull(NameSuggester.Suggest(typed, Known));

    [TestMethod]
    public void Distance()
    {
        Assert.AreEqual(3, NameSuggester.Distance("kitten", "sitting"));
        Assert.AreEqual(1, NameSuggester.Distance("pda", "pad"));
    }

    [TestMethod]
    public void ASwapOfTwoLettersInAShortNameIsFound() =>
        Assert.AreEqual("pad", NameSuggester.Suggest("pda", ["$schema", "version", "pad", "global", "profiles"]));
}
