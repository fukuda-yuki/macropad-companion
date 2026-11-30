using System.Runtime.InteropServices;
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

    // Only for the test: hold a key down without letting it go. The app itself never sends a key without its release.
    [DllImport("user32.dll")]
    static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    const uint KEYEVENTF_KEYUP = 0x2;

    /// <summary>
    /// D-043: Windows tells the app that a pad key went down (WM_HOTKEY), and the app then asks whether that key is
    /// still down, to see the moment it goes up. This checks that a key taken by RegisterHotKey can still be read.
    /// </summary>
    [TestMethod]
    public void AHeldPadKeyReadsDownUntilItGoesUp() => Sta.Run(() =>
    {
        const byte F21 = 0x7C + 8;
        using var listener = new HotkeyListener();
        Assert.IsEmpty(listener.Register(new Dictionary<string, KeyChord> { ["stop"] = KeyChord.TryParse("F21", out _)! }));
        int arrived = 0;
        listener.KeyDown += (_, _, _) => arrived++;
        Assert.IsFalse(InputSender.IsKeyDown(F21), "F21 reads down before the test");
        try
        {
            keybd_event(F21, 0, 0, UIntPtr.Zero);
            Assert.IsTrue(Sta.PumpUntil(() => arrived > 0, 3000), "WM_HOTKEY did not arrive in 3 s");
            Assert.IsTrue(InputSender.IsKeyDown(F21), "the key is down, but reads up");
        }
        finally
        {
            keybd_event(F21, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }
        Assert.IsTrue(Sta.PumpUntil(() => !InputSender.IsKeyDown(F21), 1000), "the key went up, but still reads down");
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
