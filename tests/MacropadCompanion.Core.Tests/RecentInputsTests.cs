using MacropadCompanion.Core.Diagnostics;
using MacropadCompanion.Core.Input;

namespace MacropadCompanion.Core.Tests;

[TestClass]
public sealed class RecentInputsTests
{
    [TestMethod]
    public void KeepsTheLast20NewestFirst()
    {
        var list = new RecentInputs();
        int changed = 0;
        list.Changed += () => changed++;
        for (int i = 0; i < 25; i++)
            list.Add(new InputRecord(DateTimeOffset.UnixEpoch.AddSeconds(i), $"in{i}", "F13", PressKind.Press, null, null, null, "ok"));
        Assert.HasCount(20, list.Items);
        Assert.AreEqual("in24", list.Items[0].Input);
        Assert.AreEqual("in5", list.Items[^1].Input);
        Assert.AreEqual(25, changed);
    }
}
