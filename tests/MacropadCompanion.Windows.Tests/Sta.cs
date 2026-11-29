using System.Diagnostics;

namespace MacropadCompanion.Windows.Tests;

/// <summary>Runs test code on a thread with a Windows message loop, as the app's UI thread.</summary>
internal static class Sta
{
    public static void Run(Action body)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception e) { error = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(60))) throw new TimeoutException("The test thread did not end in 60 s.");
        if (error is not null) throw new AssertFailedException($"{error.GetType().Name}: {error.Message}", error);
    }

    /// <summary>Process window messages until the condition is true or the time is up.</summary>
    public static bool PumpUntil(Func<bool> condition, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs) return false;
            Application.DoEvents();
            Thread.Sleep(10);
        }
        return true;
    }
}
