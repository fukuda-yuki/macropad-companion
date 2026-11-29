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
    public void SuggestsTheClosestName(string typed, string expected) =>
        Assert.AreEqual(expected, NameSuggester.Suggest(typed, Known));

    [TestMethod]
    [DataRow("launchApp")]
    [DataRow("x")]
    public void SuggestsNothingWhenNothingIsClose(string typed) =>
        Assert.IsNull(NameSuggester.Suggest(typed, Known));

    [TestMethod]
    public void Distance() => Assert.AreEqual(3, NameSuggester.Distance("kitten", "sitting"));
}
