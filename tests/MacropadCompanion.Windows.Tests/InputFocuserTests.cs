using System.Diagnostics;
using MacropadCompanion.Apps;
using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Windows.Tests;

/// <summary>
/// Moves the focus into the input box of a test window, as focusInput does in Claude or Copilot (U4).
/// The test window has two input boxes, like Claude Desktop with two sessions, and a button.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class InputFocuserTests
{
    sealed class Target : IDisposable
    {
        readonly Thread thread;
        readonly ManualResetEventSlim ready = new();
        Form? form;
        TextBox? left, right;

        public Target()
        {
            thread = new Thread(() =>
            {
                form = new Form { Text = "focus-test", Width = 600, Height = 200, StartPosition = FormStartPosition.CenterScreen };
                left = new TextBox { Left = 10, Top = 40, Width = 200, AccessibleName = "Message" };
                right = new TextBox { Left = 350, Top = 40, Width = 200, AccessibleName = "Message" };
                var button = new Button { Left = 10, Top = 80, Text = "Other", AccessibleName = "Other" };
                form.Controls.AddRange([button, left, right]);
                form.Shown += (_, _) => { button.Focus(); ready.Set(); };
                Application.Run(form);
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.IsTrue(ready.Wait(5000));
            Handle = (IntPtr)form!.Invoke(() => form.Handle);
        }

        public IntPtr Handle { get; }
        public string Focused => (string)form!.Invoke(() => right!.Focused ? "right" : left!.Focused ? "left" : "other");
        public void FocusLeft() => form!.Invoke(() => left!.Focus());

        public void Dispose()
        {
            form!.Invoke(form.Close);
            thread.Join(5000);
        }
    }

    static Profile Profile(UiaQuery query, FocusFallback fallback = FocusFallback.None) =>
        new("test", "テスト", [Process.GetCurrentProcess().ProcessName], [], new Dictionary<string, JNode>(), 1)
        {
            FocusInput = new FocusInputSpec(query, fallback),
        };

    static readonly UiaQuery Message = new("Edit", null, ["Message"], [], []);

    [TestMethod]
    public void MovesToTheRightBoxWhenNoBoxHasTheFocus()
    {
        using var target = new Target();
        Assert.IsTrue(WindowActivator.Activate(target.Handle, "テスト").Ok);
        ActionOutcome outcome = InputFocuser.Focus(target.Handle, Profile(Message));
        Assert.IsTrue(outcome.Ok, outcome.Message);
        Assert.AreEqual("right", target.Focused);
    }

    [TestMethod]
    public void KeepsTheBoxThatHasTheFocus()
    {
        using var target = new Target();
        Assert.IsTrue(WindowActivator.Activate(target.Handle, "テスト").Ok);
        target.FocusLeft();
        ActionOutcome outcome = InputFocuser.Focus(target.Handle, Profile(Message));
        Assert.IsTrue(outcome.Ok, outcome.Message);
        Assert.AreEqual("left", target.Focused);
    }

    [TestMethod]
    public void StopsWhenTheBoxIsNotFound()
    {
        using var target = new Target();
        Assert.IsTrue(WindowActivator.Activate(target.Handle, "テスト").Ok);
        var query = new UiaQuery("Edit", null, ["NoSuchBox"], [], []);
        ActionOutcome outcome = InputFocuser.Focus(target.Handle, Profile(query));
        Assert.IsFalse(outcome.Ok);
        StringAssert.Contains(outcome.Message, "見つかりませんでした");
        Assert.AreEqual("other", target.Focused);

        ActionOutcome soft = InputFocuser.Focus(target.Handle, Profile(query, FocusFallback.TypeToFocus));
        Assert.IsTrue(soft.Ok);
        StringAssert.Contains(soft.Message, "そのまま文字を打てば");
    }

    [TestMethod]
    public void StopsWhenAnotherWindowIsInFront()
    {
        using var target = new Target();
        using var other = new Target();
        Assert.IsTrue(WindowActivator.Activate(other.Handle, "テスト").Ok);
        ActionOutcome outcome = InputFocuser.Focus(target.Handle, Profile(Message));
        Assert.IsFalse(outcome.Ok);
        StringAssert.Contains(outcome.Message, "前面のアプリが途中で変わった");
    }
}
