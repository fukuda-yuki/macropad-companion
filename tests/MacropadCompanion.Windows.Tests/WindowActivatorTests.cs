using System.Diagnostics;
using MacropadCompanion.Apps;
using MacropadCompanion.Core.Config;
using MacropadCompanion.Native;

namespace MacropadCompanion.Windows.Tests;

/// <summary>Brings a test window to the front, as bringToFront does with Claude or Copilot (U1).</summary>
[TestClass]
[DoNotParallelize]
public sealed class WindowActivatorTests
{
    /// <summary>A window of this test process, on its own UI thread, as another app's window would be.</summary>
    sealed class TargetWindow : IDisposable
    {
        readonly Thread thread;
        readonly ManualResetEventSlim ready = new();
        Form? form;

        public TargetWindow(string title)
        {
            thread = new Thread(() =>
            {
                form = new Form { Text = title, Width = 300, Height = 200, StartPosition = FormStartPosition.CenterScreen };
                form.Shown += (_, _) => ready.Set();
                Application.Run(form);
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.IsTrue(ready.Wait(5000), "the test window did not open");
            Handle = (IntPtr)form!.Invoke(() => form.Handle);
        }

        public IntPtr Handle { get; }

        public void Minimize() => form!.Invoke(() => form.WindowState = FormWindowState.Minimized);

        public void Dispose()
        {
            form!.Invoke(form.Close);
            thread.Join(5000);
        }
    }

    static Profile ThisProcess() =>
        new("test", "テスト", [Process.GetCurrentProcess().ProcessName], [], new Dictionary<string, JNode>(), 1);

    [TestMethod]
    public void BringsAMinimizedWindowBack()
    {
        using var target = new TargetWindow("activator-test-1");
        target.Minimize();
        Thread.Sleep(300);
        Assert.IsTrue(NativeMethods.IsIconic(target.Handle));

        ActionOutcome outcome = WindowActivator.Activate(target.Handle, "テスト");
        Assert.IsTrue(outcome.Ok, outcome.Message);
        Assert.IsFalse(NativeMethods.IsIconic(target.Handle));
        Assert.AreEqual(target.Handle, WindowFinder.ForegroundRoot());
    }

    [TestMethod]
    public void FindsTheWindowsOfAProfile()
    {
        using var target = new TargetWindow("activator-test-2");
        HashSet<uint> pids = WindowFinder.ProcessIds(ThisProcess());
        Assert.Contains((uint)Environment.ProcessId, pids);
        List<AppWindow> windows = WindowFinder.Windows(pids);
        Assert.IsTrue(windows.Any(w => w.Handle == target.Handle && w.Visible), $"{windows.Count} windows");
    }

    [TestMethod]
    public void DoesNothingWhenTheAppIsAlreadyInFront()
    {
        using var target = new TargetWindow("activator-test-3");
        Assert.IsTrue(WindowActivator.Activate(target.Handle, "テスト").Ok);
        ActionOutcome outcome = WindowActivator.BringToFront(ThisProcess(), new BringToFrontAction("test", false, WhenFront.Nothing), _ => { });
        Assert.IsTrue(outcome.Ok, outcome.Message);
        StringAssert.Contains(outcome.Message, "もう前にあります");
        Assert.IsFalse(NativeMethods.IsIconic(target.Handle));
    }

    [TestMethod]
    public void NotRunningWithoutLaunchIsReported()
    {
        var none = new Profile("none", "ない", ["no-such-app-macropad.exe"], [], new Dictionary<string, JNode>(), 1);
        ActionOutcome outcome = WindowActivator.BringToFront(none, new BringToFrontAction("none", false, WhenFront.Nothing), _ => { });
        Assert.IsFalse(outcome.Ok);
        StringAssert.Contains(outcome.Message, "起動していません");
    }

    [TestMethod]
    public void LaunchesByPathAndBringsTheWindowToTheFront()
    {
        // Notepad is on every Windows; it is closed at the end.
        var notepad = new Profile("np", "メモ帳", ["notepad.exe"], [], new Dictionary<string, JNode>(), 1)
        {
            Launch = new LaunchSpec(@"%WINDIR%\System32\notepad.exe", null, null),
        };
        HashSet<uint> before = WindowFinder.ProcessIds(notepad);
        if (before.Count > 0) Assert.Inconclusive("Notepad is already running.");
        string? started = null;
        try
        {
            ActionOutcome outcome = WindowActivator.BringToFront(notepad, new BringToFrontAction("np", true, WhenFront.Nothing), s => started = s);
            Assert.IsNotNull(started);
            Assert.IsTrue(outcome.Ok, outcome.Message);
        }
        finally
        {
            foreach (uint pid in WindowFinder.ProcessIds(notepad))
            {
                try { using Process p = Process.GetProcessById((int)pid); p.Kill(); } catch (ArgumentException) { }
            }
        }
    }
}
