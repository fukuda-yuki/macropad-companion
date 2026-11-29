using MacropadCompanion.Core.Input;

namespace MacropadCompanion.Core.Tests;

[TestClass]
public sealed class KeyChordTests
{
    [TestMethod]
    [DataRow("F13", 0x7C)]
    [DataRow("f24", 0x87)]
    [DataRow("F1", 0x70)]
    [DataRow("A", 'A')]
    [DataRow("7", '7')]
    [DataRow("Enter", 0x0D)]
    [DataRow("PageDown", 0x22)]
    public void ParsesKeyNames(string text, int vk)
    {
        KeyChord? k = KeyChord.TryParse(text, out string? error);
        Assert.IsNotNull(k, error);
        Assert.AreEqual(vk, k.VirtualKey);
        Assert.AreEqual(Modifiers.None, k.Modifiers);
    }

    [TestMethod]
    public void ParsesModifiers()
    {
        KeyChord? k = KeyChord.TryParse("Ctrl + Shift+8", out _);
        Assert.IsNotNull(k);
        Assert.AreEqual(Modifiers.Ctrl | Modifiers.Shift, k.Modifiers);
        Assert.AreEqual('8', k.VirtualKey);
        Assert.IsFalse(k.IsRecommendedPadKey);
    }

    [TestMethod]
    [DataRow("F25")]
    [DataRow("F0")]
    [DataRow("Hyper+F13")]
    [DataRow("")]
    [DataRow("@")]
    public void RejectsUnknownKeys(string text)
    {
        Assert.IsNull(KeyChord.TryParse(text, out string? error));
        Assert.IsFalse(string.IsNullOrEmpty(error));
    }

    [TestMethod]
    public void OnlyF13ToF24AreRecommended()
    {
        for (int f = 13; f <= 24; f++) Assert.IsTrue(KeyChord.TryParse($"F{f}", out _)!.IsRecommendedPadKey, $"F{f}");
        Assert.IsFalse(KeyChord.TryParse("F12", out _)!.IsRecommendedPadKey);
        Assert.IsFalse(KeyChord.TryParse("Shift+F13", out _)!.IsRecommendedPadKey);
    }
}
