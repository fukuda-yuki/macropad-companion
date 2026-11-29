using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Core.Tests;

[TestClass]
public sealed class JsonTreeTests
{
    [TestMethod]
    public void KeepsLineNumbers()
    {
        const string text = "{\n  // comment\n  \"a\": 1,\n  \"b\": [\n    \"x\",\n    { \"c\": true },\n  ],\n}\n";
        JNode root = JsonTree.Parse(text);
        Assert.AreEqual(1, root.Line);
        Assert.AreEqual(3, root.Properties[0].Line);
        Assert.AreEqual(4, root.Properties[1].Line);
        JNode b = root["b"]!;
        Assert.AreEqual(5, b.Items[0].Line);
        Assert.AreEqual(6, b.Items[1].Line);
        Assert.AreEqual(JKind.True, b.Items[1]["c"]!.Kind);
    }

    [TestMethod]
    public void CountsLinesInBytesWithJapaneseText()
    {
        const string text = "{\n  \"名前\": \"日本語の文字\",\n  \"next\": 2\n}";
        JNode root = JsonTree.Parse(text);
        Assert.AreEqual(3, root.Properties[1].Line);
        Assert.AreEqual("日本語の文字", root["名前"]!.Text);
    }

    [TestMethod]
    public void ReportsTheLineOfASyntaxError()
    {
        const string text = "{\n  \"a\": 1,\n  \"b\": 2\n  \"c\": 3\n}";
        var e = Assert.ThrowsExactly<JsonSyntaxError>(() => JsonTree.Parse(text));
        Assert.AreEqual(4, e.Line);
    }

    [TestMethod]
    public void RejectsDuplicateKeys()
    {
        var e = Assert.ThrowsExactly<JsonSyntaxError>(() => JsonTree.Parse("{\n \"a\": 1,\n \"a\": 2\n}"));
        Assert.AreEqual(3, e.Line);
        StringAssert.Contains(e.Message, "「a」");
    }

    [TestMethod]
    public void RejectsEmptyAndTrailingText()
    {
        Assert.ThrowsExactly<JsonSyntaxError>(() => JsonTree.Parse("   "));
        Assert.ThrowsExactly<JsonSyntaxError>(() => JsonTree.Parse("// only a comment"));
        var e = Assert.ThrowsExactly<JsonSyntaxError>(() => JsonTree.Parse("{}\n{}"));
        Assert.AreEqual(2, e.Line);
    }
}
