using System.Diagnostics;
using MacropadCompanion.Apps;
using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Windows.Tests;

/// <summary>
/// Presses a record button in a test window, as the dictation key does in Claude (U6).
/// Like Claude's button, it toggles and its name changes while it records.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class DictationDriverTests
{
    sealed class Target : IDisposable
    {
        readonly Thread thread;
        readonly ManualResetEventSlim ready = new();
        Form? form;
        CheckBox? record;

        public Target()
        {
            thread = new Thread(() =>
            {
                form = new Form { Text = "dictation-test", Width = 400, Height = 160, StartPosition = FormStartPosition.CenterScreen };
                record = new CheckBox { Left = 10, Top = 10, Width = 200, Appearance = Appearance.Button, Text = "rec", AccessibleName = "長押しして録音" };
                record.CheckedChanged += (_, _) => record.AccessibleName = record.Checked ? "音声入力を停止" : "長押しして録音";
                var box = new TextBox { Left = 10, Top = 50, Width = 300, AccessibleName = "Message" };
                form.Controls.AddRange([record, box]);
                form.Shown += (_, _) => { box.Focus(); ready.Set(); };
                Application.Run(form);
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.IsTrue(ready.Wait(5000));
            Handle = (IntPtr)form!.Invoke(() => form.Handle);
            Assert.IsTrue(WindowActivator.Activate(Handle, "テスト").Ok);
        }

        public IntPtr Handle { get; }
        public bool Recording => (bool)form!.Invoke(() => record!.Checked);

        public void Dispose()
        {
            form!.Invoke(form.Close);
            thread.Join(5000);
        }
    }

    static Profile Profile(UiaQuery? dictation) =>
        new("test", "テスト", [Process.GetCurrentProcess().ProcessName], [], new Dictionary<string, JNode>(), 1) { Dictation = dictation };

    static readonly UiaQuery Record = new("CheckBox", null, ["長押しして録音", "音声入力を停止"], [], []);

    [TestMethod]
    public void StartsAndThenStopsRecording()
    {
        using var target = new Target();
        ActionOutcome start = DictationDriver.Toggle(target.Handle, Profile(Record));
        Assert.IsTrue(start.Ok, start.Message);
        Assert.IsTrue(target.Recording);
        StringAssert.Contains(start.Message, "始めました");

        // The name is now "音声入力を停止"; the same query still finds the button.
        ActionOutcome stop = DictationDriver.Toggle(target.Handle, Profile(Record));
        Assert.IsTrue(stop.Ok, stop.Message);
        Assert.IsFalse(target.Recording);
        StringAssert.Contains(stop.Message, "止めました");
    }

    [TestMethod]
    public void AHeldKeyThatGoesUpStopsTheRecordingItsPressStarted()
    {
        using var target = new Target();
        Assert.IsTrue(DictationDriver.Toggle(target.Handle, Profile(Record)).Ok);
        Assert.IsTrue(target.Recording);

        ActionOutcome stop = DictationDriver.StopIfRecording(target.Handle, Profile(Record));
        Assert.IsTrue(stop.Ok, stop.Message);
        Assert.AreEqual("stopped", stop.Code);
        Assert.IsFalse(target.Recording);

        // Not recording: the release of a held key must not start a recording.
        ActionOutcome nothing = DictationDriver.StopIfRecording(target.Handle, Profile(Record));
        Assert.IsTrue(nothing.Ok, nothing.Message);
        Assert.AreEqual("off", nothing.Code);
        Assert.IsFalse(target.Recording);
    }

    [TestMethod]
    public void SaysWhenTheButtonIsMissing()
    {
        using var target = new Target();
        ActionOutcome o = DictationDriver.Toggle(target.Handle, Profile(new UiaQuery("CheckBox", null, ["ない名前"], [], [])));
        Assert.IsFalse(o.Ok);
        StringAssert.Contains(o.Message, "見つかりませんでした");
        Assert.IsFalse(target.Recording);
    }
}
