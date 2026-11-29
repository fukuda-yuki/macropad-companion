using System.Collections.Concurrent;
using System.Diagnostics;
using MacropadCompanion.Apps;
using MacropadCompanion.Logging;

namespace MacropadCompanion.Actions;

/// <summary>
/// The action thread (D-029): runs the actions on other apps one at a time, in order, on its own thread,
/// so that keys from two actions never mix and a slow app does not freeze the tray.
/// </summary>
internal sealed class ActionRunner : IDisposable
{
    readonly BlockingCollection<Job> queue = [];
    readonly Thread thread;
    readonly Action<Action> post;

    sealed record Job(string Name, Func<ActionOutcome> Run, Action<ActionOutcome, long> Done);

    /// <param name="post">Runs an action on the UI thread.</param>
    public ActionRunner(Action<Action> post)
    {
        this.post = post;
        thread = new Thread(Loop) { IsBackground = true, Name = "actions" };
        // UI Automation and the activation manager work best from a multithreaded apartment.
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    /// <summary>Queue an action. <paramref name="done"/> gets the outcome and the time it took, on the UI thread.</summary>
    public void Enqueue(string name, Func<ActionOutcome> run, Action<ActionOutcome, long> done) =>
        queue.Add(new Job(name, run, done));

    void Loop()
    {
        foreach (Job job in queue.GetConsumingEnumerable())
        {
            var sw = Stopwatch.StartNew();
            ActionOutcome outcome;
            try
            {
                outcome = job.Run();
            }
            catch (Exception e)
            {
                // The type only: the message could hold text from other apps (D-015).
                Log.Write("action-error", ("action", job.Name), ("type", e.GetType().FullName));
                outcome = ActionOutcome.Failed($"思わぬ誤りで止まりました（{e.GetType().Name}）");
            }
            long ms = sw.ElapsedMilliseconds;
            post(() => job.Done(outcome, ms));
        }
    }

    public void Dispose()
    {
        queue.CompleteAdding();
        thread.Join(TimeSpan.FromSeconds(2));
        queue.Dispose();
    }
}
