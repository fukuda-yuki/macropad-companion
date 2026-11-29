using MacropadCompanion.Apps;

namespace MacropadCompanion.Windows.Tests;

[TestClass]
public sealed class LaunchContextTests
{
    [TestMethod]
    public void ReadsThisProcessAndItsParent()
    {
        Dictionary<int, int> parents = LaunchContext.Parents();
        Assert.IsTrue(parents.ContainsKey(Environment.ProcessId));
        Assert.AreNotEqual(0, parents[Environment.ProcessId]);
        Assert.AreEqual(Environment.ProcessPath, LaunchContext.ImagePath(Environment.ProcessId), ignoreCase: true);
    }

    [TestMethod]
    public void GivesANameOrNothing()
    {
        // On GitHub Actions nothing above the test runs from WindowsApps. Started from Claude Desktop, it is "Claude".
        string? host = LaunchContext.PackagedHost();
        Assert.IsTrue(host is null || (host.Length > 0 && !host.Contains('\\')));
    }
}
