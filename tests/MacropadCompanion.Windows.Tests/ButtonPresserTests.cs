using MacropadCompanion.Apps;
using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Windows.Tests;

/// <summary>
/// Presses a button of a test window, as the pressButton action does (D-046). The window has the three kinds of
/// button that Claude Desktop shows: one that is pressed, one that is on or off (the session rail), and one that
/// is open or closed (the side panel of a project).
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ButtonPresserTests
{
    sealed class Target : IDisposable
    {
        readonly Thread thread;
        readonly ManualResetEventSlim ready = new();
        Form? form;
        CheckBox? rail;
        ComboBox? panel;
        int clicks;

        public Target()
        {
            thread = new Thread(() =>
            {
                form = new Form { Text = "press-button-test", Width = 500, Height = 220, StartPosition = FormStartPosition.CenterScreen };
                var plain = new Button { Left = 10, Top = 10, Width = 200, Text = "b", AccessibleName = "押すだけ" };
                plain.Click += (_, _) => clicks++;
                var off = new Button { Left = 220, Top = 10, Width = 200, Text = "d", AccessibleName = "押せない", Enabled = false };
                rail = new CheckBox { Left = 10, Top = 50, Width = 200, Appearance = Appearance.Button, Text = "r", AccessibleName = "セッションレール", Checked = true };
                panel = new ComboBox { Left = 10, Top = 90, Width = 200, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "サイドパネルの表示を切り替え" };
                panel.Items.AddRange(["a", "b"]);
                form.Controls.AddRange([plain, off, rail, panel]);
                form.Shown += (_, _) => { plain.Focus(); ready.Set(); };
                Application.Run(form);
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.IsTrue(ready.Wait(5000));
            Handle = (IntPtr)form!.Invoke(() => form.Handle);
            Assert.IsTrue(WindowActivator.Activate(Handle, "テスト").Ok);
        }

        public IntPtr Handle { get; }
        public int Clicks => (int)form!.Invoke(() => clicks);
        public bool RailOn => (bool)form!.Invoke(() => rail!.Checked);
        public bool PanelOpen => (bool)form!.Invoke(() => panel!.DroppedDown);

        public void Dispose()
        {
            form!.Invoke(form.Close);
            thread.Join(5000);
        }
    }

    static UiaQuery Named(string type, params string[] names) => new(type, null, names, [], []);

    [TestMethod]
    public void PressesAPlainButton()
    {
        using var target = new Target();
        ActionOutcome o = ButtonPresser.Press(target.Handle, Named("Button", "押すだけ"));
        Assert.IsTrue(o.Ok, o.Message);
        Assert.IsTrue(SpinWait.SpinUntil(() => target.Clicks == 1, 2000), "the button was not pressed");
    }

    [TestMethod]
    public void SwitchesAnOnOffButtonEachTime()
    {
        using var target = new Target();
        // The settings name the buttons of both views; this window has only the session rail as a CheckBox.
        UiaQuery either = Named("CheckBox", "セッションレール", "サイドパネルの表示を切り替え");
        Assert.IsTrue(ButtonPresser.Press(target.Handle, either).Ok);
        Assert.IsTrue(SpinWait.SpinUntil(() => !target.RailOn, 2000), "the rail did not go off");
        Assert.IsTrue(ButtonPresser.Press(target.Handle, either).Ok);
        Assert.IsTrue(SpinWait.SpinUntil(() => target.RailOn, 2000), "the rail did not come back");
    }

    [TestMethod]
    public void OpensAndClosesAnOpenOrClosedButton()
    {
        using var target = new Target();
        UiaQuery panel = Named("ComboBox", "サイドパネルの表示を切り替え");
        ActionOutcome open = ButtonPresser.Press(target.Handle, panel);
        Assert.IsTrue(open.Ok, open.Message);
        Assert.IsTrue(SpinWait.SpinUntil(() => target.PanelOpen, 2000), "it did not open");
        ActionOutcome close = ButtonPresser.Press(target.Handle, panel);
        Assert.IsTrue(close.Ok, close.Message);
        Assert.IsTrue(SpinWait.SpinUntil(() => !target.PanelOpen, 2000), "it did not close");
    }

    [TestMethod]
    public void SaysWhenTheButtonIsNotOnTheScreenOrCannotBePressed()
    {
        using var target = new Target();
        ActionOutcome missing = ButtonPresser.Press(target.Handle, Named("Button", "ないボタン"));
        Assert.IsFalse(missing.Ok);
        StringAssert.Contains(missing.Message, "見つかりませんでした");

        ActionOutcome disabled = ButtonPresser.Press(target.Handle, Named("Button", "押せない"));
        Assert.IsFalse(disabled.Ok);
        StringAssert.Contains(disabled.Message, "押せない状態");
        Assert.AreEqual(0, target.Clicks);
    }

    [TestMethod]
    public void PressesNothingWhenAnotherWindowIsInFront()
    {
        using var target = new Target();
        ActionOutcome o = ButtonPresser.Press(IntPtr.Zero, Named("Button", "押すだけ"));
        Assert.IsFalse(o.Ok);
        Assert.AreEqual(0, target.Clicks);
    }
}
