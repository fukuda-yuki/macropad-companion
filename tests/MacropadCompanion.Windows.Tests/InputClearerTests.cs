using System.Diagnostics;
using MacropadCompanion.Apps;
using MacropadCompanion.Core.Config;
using MacropadCompanion.Core.Input;

namespace MacropadCompanion.Windows.Tests;

/// <summary>
/// Empties the input box of a test window that acts like Claude and Copilot (the clearInput and sendKeys actions; D-044):
/// an input box, and a send button that can be pressed only when the box has text.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class InputClearerTests
{
    sealed class Target : IDisposable
    {
        readonly Thread thread;
        readonly ManualResetEventSlim ready = new();
        Form? form;
        TextBox? box;
        TextBox? notes;

        public Target(string startText)
        {
            thread = new Thread(() =>
            {
                form = new Form { Text = "clear-test", Width = 600, Height = 200, StartPosition = FormStartPosition.CenterScreen };
                box = new TextBox { Left = 10, Top = 10, Width = 400, AccessibleName = "Message", Text = startText };
                var send = new Button { Left = 420, Top = 10, Text = "Send", AccessibleName = "Send message", Enabled = startText.Length > 0 };
                box.TextChanged += (_, _) => send.Enabled = box.TextLength > 0;
                // Another box with text, which has the focus at the start. It must never be emptied.
                notes = new TextBox { Left = 10, Top = 60, Width = 400, AccessibleName = "Notes", Text = "keep" };
                form.Controls.AddRange([box, send, notes]);
                form.Shown += (_, _) => { notes.Focus(); ready.Set(); };
                Application.Run(form);
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.IsTrue(ready.Wait(5000));
            Handle = (IntPtr)form!.Invoke(() => form.Handle);
            Assert.IsTrue(WindowActivator.Activate(Handle, "テスト").Ok);
        }

        public IntPtr Handle { get; }
        public string Text => (string)form!.Invoke(() => box!.Text);
        public string Notes => (string)form!.Invoke(() => notes!.Text);

        public void Dispose()
        {
            form!.Invoke(form.Close);
            thread.Join(5000);
        }
    }

    static Profile Profile(bool withSendButton = true, string boxName = "Message") =>
        new("test", "テスト", [Process.GetCurrentProcess().ProcessName], [], new Dictionary<string, JNode>(), 1)
        {
            FocusInput = new FocusInputSpec(new UiaQuery("Edit", null, [boxName], [], []), FocusFallback.TypeToFocus),
            SendButton = withSendButton ? new UiaQuery("Button", null, ["Send message"], [], []) : null,
        };

    [TestMethod]
    public void ADraftIsEmptiedAndNothingElse()
    {
        using var target = new Target("聞き間違えた文");
        ActionOutcome o = InputClearer.Clear(target.Handle, Profile());
        Assert.IsTrue(o.Ok, o.Message);
        Assert.AreEqual("cleared", o.Code);
        Assert.AreEqual("", target.Text);
        Assert.AreEqual("keep", target.Notes);
    }

    [TestMethod]
    public void AnEmptyBoxGetsNoKeys()
    {
        using var target = new Target("");
        ActionOutcome o = InputClearer.Clear(target.Handle, Profile());
        Assert.IsTrue(o.Ok, o.Message);
        Assert.AreEqual("empty", o.Code);
        Assert.AreEqual("keep", target.Notes);
    }

    [TestMethod]
    public void WithoutAWayToSeeTheBoxNoKeyIsSent()
    {
        using var target = new Target("draft");
        // No send button in the settings: the app cannot tell whether the box has text.
        ActionOutcome noButton = InputClearer.Clear(target.Handle, Profile(withSendButton: false));
        Assert.IsFalse(noButton.Ok);
        // The input box is not found: "type to focus" is not enough for keys that delete.
        ActionOutcome noBox = InputClearer.Clear(target.Handle, Profile(boxName: "ない名前"));
        Assert.IsFalse(noBox.Ok);
        StringAssert.Contains(noBox.Message, "見つからない");
        Assert.AreEqual("draft", target.Text);
        Assert.AreEqual("keep", target.Notes);
    }

    [TestMethod]
    public void SendKeysGoesToTheAppInFrontAndNowhereElse()
    {
        using var target = new Target("draft");
        IReadOnlyList<KeyChord> keys = [KeyChord.TryParse("Ctrl+A", out _)!, KeyChord.TryParse("Backspace", out _)!];
        // The focus is in the notes box at the start: the keys go there.
        ActionOutcome o = KeySender.Send(target.Handle, keys);
        Assert.IsTrue(o.Ok, o.Message);
        var sw = Stopwatch.StartNew();
        while (target.Notes.Length > 0 && sw.ElapsedMilliseconds < 2000) Thread.Sleep(20);
        Assert.AreEqual("", target.Notes);
        Assert.AreEqual("draft", target.Text);

        // Another window than the one in front: nothing is sent.
        ActionOutcome other = KeySender.Send(IntPtr.Zero, keys);
        Assert.IsFalse(other.Ok);
        StringAssert.Contains(other.Message, "送りませんでした");
    }
}
