using System.Diagnostics;
using MacropadCompanion.Apps;
using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Windows.Tests;

/// <summary>
/// Presses a record button in a test window, as the dictation key does (U6).
/// The first window is like Claude: its button toggles and its name changes while it records.
/// The second is like Copilot: other buttons take the place of the record button while it records (D-047).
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

    static Profile Profile(DictationSpec? dictation, FocusInputSpec? focusInput = null) =>
        new("test", "テスト", [Process.GetCurrentProcess().ProcessName], [], new Dictionary<string, JNode>(), 1) { Dictation = dictation, FocusInput = focusInput };

    static readonly DictationSpec Record = new(new UiaQuery("CheckBox", null, ["長押しして録音", "音声入力を停止"], [], []), null, false);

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
        ActionOutcome o = DictationDriver.Toggle(target.Handle, Profile(new DictationSpec(new UiaQuery("CheckBox", null, ["ない名前"], [], []), null, false)));
        Assert.IsFalse(o.Ok);
        StringAssert.Contains(o.Message, "見つかりませんでした");
        Assert.IsFalse(target.Recording);
    }

    /// <summary>
    /// A window that acts like the Copilot app (D-047): the record button gives way to "Cancel recording" and
    /// "Use transcript" while it records, and the focus starts in another editor, not in the input box.
    /// </summary>
    sealed class CopilotTarget : IDisposable
    {
        readonly Thread thread;
        readonly ManualResetEventSlim ready = new();
        Form? form;
        Button? start, cancel, use;
        TextBox? message;
        bool recording, focusInBoxAtStart, used, cancelled;
        // Which text box had the focus last. Pressing a WinForms button from outside can move the focus to the
        // button itself, so "the box has the focus now" is not what the click handler can ask.
        TextBox? lastBox;

        public CopilotTarget()
        {
            thread = new Thread(() =>
            {
                form = new Form { Text = "copilot-dictation-test", Width = 500, Height = 220, StartPosition = FormStartPosition.CenterScreen };
                start = new Button { Left = 10, Top = 10, Width = 300, Text = "mic", AccessibleName = "Start voice recording, Control + Space" };
                cancel = new Button { Left = 10, Top = 10, Width = 140, Text = "x", AccessibleName = "Cancel recording", Visible = false };
                use = new Button { Left = 160, Top = 10, Width = 140, Text = "ok", AccessibleName = "Use transcript", Visible = false };
                message = new TextBox { Left = 10, Top = 60, Width = 300, AccessibleName = "Message" };
                var canvas = new TextBox { Left = 10, Top = 100, Width = 300, AccessibleName = "Canvas Markdown editor" };
                void Show(bool rec)
                {
                    recording = rec;
                    start.Visible = !rec;
                    cancel.Visible = use.Visible = rec;
                }
                message.Enter += (_, _) => lastBox = message;
                canvas.Enter += (_, _) => lastBox = canvas;
                start.Click += (_, _) => { focusInBoxAtStart = lastBox == message; Show(true); };
                cancel.Click += (_, _) => { cancelled = true; Show(false); };
                use.Click += (_, _) => { used = true; Show(false); };
                form.Controls.AddRange([start, cancel, use, message, canvas]);
                form.Shown += (_, _) => { canvas.Focus(); ready.Set(); };
                Application.Run(form);
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.IsTrue(ready.Wait(5000));
            Handle = (IntPtr)form!.Invoke(() => form.Handle);
            Assert.IsTrue(WindowActivator.Activate(Handle, "テスト").Ok);
        }

        public IntPtr Handle { get; }
        public bool Recording => (bool)form!.Invoke(() => recording);
        public bool FocusWasInTheBoxAtStart => (bool)form!.Invoke(() => focusInBoxAtStart);
        public bool UsedTranscript => (bool)form!.Invoke(() => used);
        public bool Cancelled => (bool)form!.Invoke(() => cancelled);
        public bool FocusIsInTheBox => (bool)form!.Invoke(() => lastBox == message);

        public void Dispose()
        {
            form!.Invoke(form.Close);
            thread.Join(5000);
        }
    }

    static readonly DictationSpec Copilot = new(
        new UiaQuery("Button", null, [], ["Start voice recording"], []),
        new UiaQuery("Button", null, ["Use transcript"], [], []),
        FocusFirst: true);

    static readonly FocusInputSpec MessageBox = new(new UiaQuery("Edit", null, ["Message"], [], []), FocusFallback.None);

    [TestMethod]
    public void GoesToTheInputBoxBeforeItStartsAndStopsWithTheOtherButton()
    {
        using var target = new CopilotTarget();
        Assert.IsFalse(target.FocusIsInTheBox);

        ActionOutcome start = DictationDriver.Toggle(target.Handle, Profile(Copilot, MessageBox));
        Assert.IsTrue(start.Ok, start.Message);
        Assert.IsTrue(target.Recording);
        Assert.IsTrue(target.FocusWasInTheBoxAtStart, "the focus must go to the input box before the recording starts");
        StringAssert.Contains(start.Message, "始めました");

        // The record button is gone now. The second press finds "Use transcript", which keeps what was said.
        ActionOutcome stop = DictationDriver.Toggle(target.Handle, Profile(Copilot, MessageBox));
        Assert.IsTrue(stop.Ok, stop.Message);
        Assert.IsFalse(target.Recording);
        Assert.IsTrue(target.UsedTranscript);
        Assert.IsFalse(target.Cancelled);
        StringAssert.Contains(stop.Message, "止めました");
    }

    [TestMethod]
    public void AHeldKeyThatGoesUpPressesTheStopButtonOnlyWhileItRecords()
    {
        using var target = new CopilotTarget();
        Assert.IsTrue(DictationDriver.Toggle(target.Handle, Profile(Copilot, MessageBox)).Ok);
        Assert.IsTrue(target.Recording);

        ActionOutcome stop = DictationDriver.StopIfRecording(target.Handle, Profile(Copilot, MessageBox));
        Assert.IsTrue(stop.Ok, stop.Message);
        Assert.AreEqual("stopped", stop.Code);
        Assert.IsFalse(target.Recording);
        Assert.IsTrue(target.UsedTranscript);

        // Not recording: there is no stop button, and the release must not start a recording.
        ActionOutcome nothing = DictationDriver.StopIfRecording(target.Handle, Profile(Copilot, MessageBox));
        Assert.IsTrue(nothing.Ok, nothing.Message);
        Assert.AreEqual("off", nothing.Code);
        Assert.IsFalse(target.Recording);
    }

    [TestMethod]
    public void DoesNotStartWhenItCannotGoToTheInputBox()
    {
        using var target = new CopilotTarget();
        var noBox = new FocusInputSpec(new UiaQuery("Edit", null, ["ない入力欄"], [], []), FocusFallback.None);
        ActionOutcome o = DictationDriver.Toggle(target.Handle, Profile(Copilot, noBox));
        Assert.IsFalse(o.Ok);
        StringAssert.Contains(o.Message, "録音は始めませんでした");
        Assert.IsFalse(target.Recording);
    }
}
