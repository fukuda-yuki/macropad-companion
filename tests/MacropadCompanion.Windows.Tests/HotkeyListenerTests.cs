using MacropadCompanion.Core.Input;
using MacropadCompanion.Input;

namespace MacropadCompanion.Windows.Tests;

[TestClass]
[DoNotParallelize]
public sealed class HotkeyListenerTests
{
    static Dictionary<string, KeyChord> AllPadKeys() =>
        Enumerable.Range(13, 12).ToDictionary(f => $"key{f}", f => KeyChord.TryParse($"F{f}", out _)!);

    [TestMethod]
    public void RegistersF13ToF24() => Sta.Run(() =>
    {
        using var listener = new HotkeyListener();
        IReadOnlyList<HotkeyFailure> failures = listener.Register(AllPadKeys());
        Assert.IsEmpty(failures, string.Join("\n", failures.Select(f => f.Text)));
        Assert.HasCount(12, listener.Registered);
        Assert.IsTrue(listener.Has(AllPadKeys()));
    });

    [TestMethod]
    public void ASentKeyArrivesWithItsInputName() => Sta.Run(() =>
    {
        using var listener = new HotkeyListener();
        listener.Register(AllPadKeys());
        var got = new List<string>();
        listener.KeyDown += (input, key, _) => got.Add($"{input}:{key.Text}");

        Assert.IsTrue(InputSender.Tap(0x7C + 3), "SendInput was blocked"); // F16
        Assert.IsTrue(Sta.PumpUntil(() => got.Count > 0, 3000), "WM_HOTKEY did not arrive in 3 s");
        Assert.AreEqual("key16:F16", got[0]);
    });

    [TestMethod]
    public void TheSecondRegistrationOfAKeyFails() => Sta.Run(() =>
    {
        using var first = new HotkeyListener();
        using var second = new HotkeyListener();
        var one = new Dictionary<string, KeyChord> { ["x"] = KeyChord.TryParse("F20", out _)! };
        Assert.IsEmpty(first.Register(one));
        IReadOnlyList<HotkeyFailure> failures = second.Register(one);
        Assert.HasCount(1, failures);
        StringAssert.Contains(failures[0].Text, "ほかのアプリ");
    });

    [TestMethod]
    public void UnregisterFreesTheKeys() => Sta.Run(() =>
    {
        using (var first = new HotkeyListener()) first.Register(AllPadKeys());
        using var again = new HotkeyListener();
        Assert.IsEmpty(again.Register(AllPadKeys()));
    });
}
