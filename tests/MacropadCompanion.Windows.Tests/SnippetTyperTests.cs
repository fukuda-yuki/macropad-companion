using System.Diagnostics;
using MacropadCompanion.Apps;
using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Windows.Tests;

/// <summary>
/// Puts snippets into a test window that acts like Claude and Copilot (U12; design 01, chapter 8):
/// an input box, and a send button that can be pressed only when the box has text. Enter sends,
/// and Shift+Enter makes a new line.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SnippetTyperTests
{
    sealed class Target : IDisposable
    {
        readonly Thread thread;
        readonly ManualResetEventSlim ready = new();
        readonly List<string> sent = [];
        Form? form;
        TextBox? box;

        /// <param name="takesEnter">False for an app that does not send on Enter, to check that the app says so.</param>
        /// <param name="sendOnlyWithText">True for a view that shows the send button only while the box has text, as some views of Claude do.</param>
        public Target(string startText, bool takesEnter = true, bool sendOnlyWithText = false)
        {
            thread = new Thread(() =>
            {
                form = new Form { Text = "snippet-test", Width = 600, Height = 200, StartPosition = FormStartPosition.CenterScreen, KeyPreview = true };
                box = new TextBox { Left = 10, Top = 10, Width = 400, Height = 40, Multiline = true, AcceptsReturn = false, AccessibleName = "Message", Text = startText };
                var send = new Button { Left = 420, Top = 10, Text = "Send", AccessibleName = "Send message", Enabled = startText.Length > 0 };
                box.TextChanged += (_, _) =>
                {
                    send.Enabled = box.TextLength > 0;
                    if (!sendOnlyWithText) return;
                    if (box.TextLength > 0 && !form.Controls.Contains(send)) form.Controls.Add(send);
                    if (box.TextLength == 0 && form.Controls.Contains(send)) form.Controls.Remove(send);
                };
                form.KeyDown += (_, e) =>
                {
                    if (e.KeyCode != Keys.Enter) return;
                    e.SuppressKeyPress = true;
                    if (e.Shift) { box.SelectedText = "\r\n"; return; }
                    if (box.TextLength == 0 || !takesEnter) return;
                    sent.Add(box.Text);
                    box.Clear();
                };
                var other = new Button { Left = 10, Top = 60, Text = "Other", AccessibleName = "Other" };
                form.Controls.AddRange([box, send, other]);
                if (sendOnlyWithText && startText.Length == 0) form.Controls.Remove(send);
                // Put the caret at the end, as in Claude. (A WinForms box selects all on its first focus otherwise.)
                form.Shown += (_, _) => { box.Select(box.TextLength, 0); other.Focus(); ready.Set(); };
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
        public string[] Sent => (string[])form!.Invoke(() => sent.ToArray());

        public void Dispose()
        {
            form!.Invoke(form.Close);
            thread.Join(5000);
        }
    }

    static Profile Profile(bool withSendButton = true) =>
        new("test", "テスト", [Process.GetCurrentProcess().ProcessName], [], new Dictionary<string, JNode>(), 1)
        {
            FocusInput = new FocusInputSpec(new UiaQuery("Edit", null, ["Message"], [], []), FocusFallback.None),
            SendButton = withSendButton ? new UiaQuery("Button", null, ["Send message"], [], []) : null,
        };

    /// <summary>Wait for the app to take the typed characters.</summary>
    static void Until(Func<bool> done)
    {
        var sw = Stopwatch.StartNew();
        while (!done() && sw.ElapsedMilliseconds < 2000) Thread.Sleep(20);
    }

    [TestMethod]
    public void TypesJapaneseAndSendsWhenTheBoxWasEmpty()
    {
        using var target = new Target("");
        ActionOutcome o = SnippetTyper.Type(target.Handle, Profile(), new Snippet("続けて", "続けてください。カタカナとABC", true));
        Assert.IsTrue(o.Ok, o.Message);
        Until(() => target.Sent.Length > 0);
        CollectionAssert.AreEqual(new[] { "続けてください。カタカナとABC" }, target.Sent, o.Message);
        StringAssert.Contains(o.Message, "送信しました");
        Assert.AreEqual("sent", o.Code);
    }

    [TestMethod]
    public void SendsWhenTheSendButtonShowsOnlyWithText()
    {
        // Some views of Claude have no send button while the box is empty (owner's PC, 2026-11-30).
        using var target = new Target("", sendOnlyWithText: true);
        ActionOutcome o = SnippetTyper.Type(target.Handle, Profile(), new Snippet("続けて", "続けて", true));
        Assert.IsTrue(o.Ok, o.Message);
        Assert.AreEqual("sent", o.Code);
        CollectionAssert.AreEqual(new[] { "続けて" }, target.Sent);
    }

    [TestMethod]
    public void DoesNotSendADraftWhenTheSendButtonShowsOnlyWithText()
    {
        using var target = new Target("書きかけ", sendOnlyWithText: true);
        ActionOutcome o = SnippetTyper.Type(target.Handle, Profile(), new Snippet("続けて", "続けて", true));
        Assert.AreEqual("draft", o.Code, o.Message);
        Assert.IsEmpty(target.Sent);
    }

    [TestMethod]
    public void SaysSoWhenEnterDidNotSend()
    {
        using var target = new Target("", takesEnter: false);
        ActionOutcome o = SnippetTyper.Type(target.Handle, Profile(), new Snippet("続けて", "続けて", true));
        Assert.IsFalse(o.Ok, o.Message);
        Assert.AreEqual("send-unconfirmed", o.Code);
        Assert.AreEqual("続けて", target.Text);
        Assert.IsEmpty(target.Sent);
    }

    [TestMethod]
    public void DoesNotSendWhenTheBoxHadText()
    {
        using var target = new Target("書きかけ");
        ActionOutcome o = SnippetTyper.Type(target.Handle, Profile(), new Snippet("続けて", "続けて", true));
        Assert.IsTrue(o.Ok, o.Message);
        Until(() => target.Text.EndsWith("続けて"));
        Assert.AreEqual("書きかけ続けて", target.Text);
        Assert.IsEmpty(target.Sent);
        StringAssert.Contains(o.Message, "書きかけ");
        Assert.AreEqual("draft", o.Code);
    }

    [TestMethod]
    public void DoesNotSendWithoutASendButtonToLookAt()
    {
        using var target = new Target("");
        ActionOutcome o = SnippetTyper.Type(target.Handle, Profile(withSendButton: false), new Snippet("続けて", "続けて", true));
        Assert.IsFalse(o.Ok, o.Message);
        Assert.AreEqual("box-unknown", o.Code);
        Until(() => target.Text == "続けて");
        Assert.AreEqual("続けて", target.Text);
        Assert.IsEmpty(target.Sent);
    }

    [TestMethod]
    public void ALineBreakIsShiftEnterAndDoesNotSend()
    {
        using var target = new Target("");
        ActionOutcome o = SnippetTyper.Type(target.Handle, Profile(), new Snippet("2 行", "1 行目\n2 行目", false));
        Assert.IsTrue(o.Ok, o.Message);
        Until(() => target.Text.EndsWith("2 行目"));
        Assert.AreEqual("1 行目\n2 行目", target.Text.ReplaceLineEndings("\n"));
        Assert.IsEmpty(target.Sent);
    }

    [TestMethod]
    public void StopsWhenAnotherWindowIsInFront()
    {
        using var target = new Target("");
        ActionOutcome o = SnippetTyper.Type(IntPtr.Zero + 1, Profile(), new Snippet("続けて", "続けて", true));
        Assert.IsFalse(o.Ok);
        Assert.AreEqual("", target.Text);
    }
}
