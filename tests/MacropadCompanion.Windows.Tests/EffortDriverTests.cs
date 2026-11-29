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
        using var target = new Target(form =>
        {
            var combo = new ComboBox { Left = 10, Top = 10, Width = 200, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "モデル：Test 高" };
            combo.Items.AddRange(["低", "中 おすすめ", "高", "超高", "最大 3.5×以上の使用量"]);
            combo.SelectedIndex = 2;
            // Like Claude's model button, the name shows the level. UI Automation may select without a change event, so poll.
            var poll = new System.Windows.Forms.Timer { Interval = 50 };
            poll.Tick += (_, _) => combo.AccessibleName = "モデル：Test " + ((string)combo.Items[Math.Max(0, combo.SelectedIndex)]!).Split(' ')[0];
            poll.Start();
            form.Controls.Add(combo);
        });
        var config = new EffortConfig(Levels, Names, EffortEnds.Stop, 300,
            new EffortMenuApply(new UiaQuery("ComboBox", null, [], ["モデル："], []), null, "ListItem"),
            new UiaQuery("ComboBox", null, [], ["モデル："], []));

        Assert.AreEqual("high", EffortDriver.Read(target.Handle, config));
        // The stepper believed "medium"; the menu shows "high", so +1 goes to xhigh.
        EffortOutcome o = EffortDriver.Apply(target.Handle, Profile(config), config, new EffortRequest("test", "medium", 1, null));
        Assert.IsNull(o.Problem, o.Problem);
        Assert.AreEqual("xhigh", o.Level);
        string selected = target.Get(f => (string)((ComboBox)f.Controls[0]).SelectedItem!);
        string shown = target.Get(f => ((ComboBox)f.Controls[0]).AccessibleName!);
        Assert.AreEqual("超高", selected);
        Assert.IsTrue(o.Confirmed, $"shown by the form: {shown}; read by UI Automation: {EffortDriver.Read(target.Handle, config)}");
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
