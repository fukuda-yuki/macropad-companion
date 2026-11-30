using System.Diagnostics;
using MacropadCompanion.Apps;
using MacropadCompanion.Core.Config;
using MacropadCompanion.Core.Effort;
using MacropadCompanion.Core.Input;

namespace MacropadCompanion.Windows.Tests;

/// <summary>
/// Changes the reasoning level in test windows that look like the apps to UI Automation (U3):
/// a drop-down list for the menu of Claude, and step keys with a shown level for Copilot.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class EffortDriverTests
{
    static readonly string[] Levels = ["low", "medium", "high", "xhigh", "max"];
    static readonly Dictionary<string, string> Names = new() { ["low"] = "低", ["medium"] = "中", ["high"] = "高", ["xhigh"] = "超高", ["max"] = "最大" };

    sealed class Target : IDisposable
    {
        readonly Thread thread;
        readonly ManualResetEventSlim ready = new();
        Form? form;

        public Target(Action<Form> build)
        {
            thread = new Thread(() =>
            {
                form = new Form { Text = "effort-test", Width = 500, Height = 220, StartPosition = FormStartPosition.CenterScreen, KeyPreview = true };
                build(form);
                form.Shown += (_, _) => ready.Set();
                Application.Run(form);
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.IsTrue(ready.Wait(5000));
            Handle = (IntPtr)form!.Invoke(() => form.Handle);
            Assert.IsTrue(WindowActivator.Activate(Handle, "テスト").Ok);
        }

        public IntPtr Handle { get; }
        public T Get<T>(Func<Form, T> read) => (T)form!.Invoke(() => read(form))!;

        public void Dispose()
        {
            form!.Invoke(form.Close);
            thread.Join(5000);
        }
    }

    static Profile Profile(EffortConfig effort, FocusInputSpec? focus = null) =>
        new("test", "テスト", [Process.GetCurrentProcess().ProcessName], [], new Dictionary<string, JNode>(), 1) { Effort = effort, FocusInput = focus };

    [TestMethod]
    public void PicksTheLevelInTheMenuAndReadsItBack()
    {
        // Like Claude: a model button whose name ends with the level; it opens a list of radio buttons in the window.
        // (A ComboBox does not work as a fake: a choice made while its list is open is undone when the list closes.)
        string[] labels = ["低", "中 おすすめ", "高", "超高", "最大 3.5×以上の使用量"];
        using var target = new Target(form =>
        {
            var button = new Button { Left = 10, Top = 10, Width = 200, Text = "model", AccessibleName = "モデル：Test 高" };
            var panel = new Panel { Left = 10, Top = 40, Width = 460, Height = 120, Visible = false };
            for (int i = 0; i < labels.Length; i++)
            {
                var radio = new RadioButton { Left = 0, Top = i * 22, Width = 300, Text = labels[i], AccessibleName = labels[i], Checked = i == 2 };
                radio.CheckedChanged += (_, _) => { if (radio.Checked) button.AccessibleName = "モデル：Test " + radio.Text.Split(' ')[0]; };
                panel.Controls.Add(radio);
            }
            button.Click += (_, _) => panel.Visible = true;
            form.Controls.Add(button);
            form.Controls.Add(panel);
        });
        var model = new UiaQuery("Button", null, [], ["モデル："], []);
        var config = new EffortConfig(Levels, Names, EffortEnds.Stop, 300, new EffortMenuApply(model, null, "RadioButton"), model);

        Assert.AreEqual("high", EffortDriver.Read(target.Handle, config));
        // The stepper believed "medium"; the menu shows "high", so +1 goes to xhigh.
        EffortOutcome o = EffortDriver.Apply(target.Handle, Profile(config), config, new EffortRequest("test", "medium", 1, null));
        Assert.IsNull(o.Problem, o.Problem);
        Assert.AreEqual("xhigh", o.Level);
        Assert.AreEqual("モデル：Test 超高", target.Get(f => f.Controls[0].AccessibleName));
        Assert.IsTrue(o.Confirmed);
    }

    [TestMethod]
    public void DoesNotOpenTheMenuWhenTheButtonShowsTheTargetLevel()
    {
        // At max, a turn to the right changes nothing: the menu must not open (#69).
        using var target = new Target(form =>
        {
            var button = new Button { Left = 10, Top = 10, Width = 200, Text = "model", AccessibleName = "モデル：Test 最大" };
            var panel = new Panel { Left = 10, Top = 40, Width = 460, Height = 120, Visible = false };
            panel.Controls.Add(new RadioButton { Text = "最大", AccessibleName = "最大", Checked = true });
            button.Click += (_, _) => panel.Visible = true;
            form.Controls.Add(button);
            form.Controls.Add(panel);
        });
        var model = new UiaQuery("Button", null, [], ["モデル："], []);
        var config = new EffortConfig(Levels, Names, EffortEnds.Stop, 300, new EffortMenuApply(model, null, "RadioButton"), model);

        EffortOutcome o = EffortDriver.Apply(target.Handle, Profile(config), config, new EffortRequest("test", "high", 1, null));
        Assert.AreEqual("max", o.Level, o.Problem);
        Assert.IsTrue(o.Confirmed);
        Assert.IsFalse(target.Get(f => f.Controls[1].Visible));
        StringAssert.Contains(o.Steps, "same");
    }

    [TestMethod]
    public void SendsStepKeysAndWaitsForTheShownLevel()
    {
        string[] copilotLevels = ["high", "xhigh", "max"];
        var names = new Dictionary<string, string> { ["high"] = "High", ["xhigh"] = "Extra High", ["max"] = "Max" };
        using var target = new Target(form =>
        {
            var box = new TextBox { Left = 10, Top = 60, Width = 300, AccessibleName = "Message" };
            var shown = new Button { Left = 10, Top = 10, Width = 300, AccessibleName = "Model High, model and reasoning, Ctrl + Shift + E", Text = "model" };
            int index = 0;
            form.KeyDown += (_, e) =>
            {
                if (!e.Control || !e.Shift) return;
                if (e.KeyCode == Keys.D9) index = Math.Min(index + 1, 2);
                else if (e.KeyCode == Keys.D8) index = Math.Max(index - 1, 0);
                else return;
                e.SuppressKeyPress = true;
                shown.AccessibleName = $"Model {names[copilotLevels[index]]}, model and reasoning, Ctrl + Shift + E";
            };
            form.Controls.AddRange([shown, box]);
        });
        var config = new EffortConfig(copilotLevels, names, EffortEnds.Stop, 300,
            new EffortStepKeysApply(KeyChord.TryParse("Ctrl+Shift+8", out _)!, KeyChord.TryParse("Ctrl+Shift+9", out _)!, 2000),
            new UiaQuery("Button", null, [], [], ["model and reasoning"]));
        var focus = new FocusInputSpec(new UiaQuery("Edit", null, ["Message"], [], []), FocusFallback.None);

        EffortOutcome o = EffortDriver.Apply(target.Handle, Profile(config, focus), config, new EffortRequest("test", "high", 2, null));
        Assert.IsNull(o.Problem, o.Problem);
        Assert.AreEqual("max", o.Level);
        Assert.IsTrue(o.Confirmed);

        EffortOutcome down = EffortDriver.Apply(target.Handle, Profile(config, focus), config, new EffortRequest("test", "max", 0, "high"));
        Assert.AreEqual("high", down.Level, down.Problem);
    }

    [TestMethod]
    public void StopsWhenTheMenuButtonIsMissing()
    {
        using var target = new Target(form => form.Controls.Add(new Button { Text = "other" }));
        var config = new EffortConfig(Levels, Names, EffortEnds.Stop, 300,
            new EffortMenuApply(new UiaQuery("Button", null, [], ["モデル："], []), null, "RadioButton"), null);
        EffortOutcome o = EffortDriver.Apply(target.Handle, Profile(config), config, new EffortRequest("test", "high", 1, null));
        Assert.IsNull(o.Level);
        StringAssert.Contains(o.Problem, "見つかりませんでした");
    }
}
