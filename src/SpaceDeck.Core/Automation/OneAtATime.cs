namespace SpaceDeck.Core.Automation;

/// <summary>
/// Runs slow work in the background, one piece at a time and in the order it was asked for. Whoever asks gets an answer
/// within the timeout even when the work hangs (Windows can wait for an administrator's yes for minutes).
/// </summary>
/// <param name="timeout">Longest wait for the turn, and again for the work itself.</param>
public sealed class OneAtATime(TimeSpan timeout)
{
    private readonly Lock _gate = new();
    private Task _last = Task.CompletedTask;

    /// <summary>
    /// The work's result; or <paramref name="noAnswer"/> when it took too long, or when the work before it still hangs (then
    /// this one is never started). Continues where it was called from, so results arrive in order there.
    /// </summary>
    /// <param name="late">Gets the result of work that finished after all, once "no answer" was already given.</param>
    public async Task<T> RunAsync<T>(Func<T> work, T noAnswer, Action<T> late)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(late);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task previous;
        lock (_gate)
        {
            previous = _last;
            _last = done.Task;
        }

        if (!await FinishesInTimeAsync(previous).ConfigureAwait(true))
        {
            _ = PassOnAsync(previous, done);
            return noAnswer;
        }

        var running = Task.Run(work);
        if (await FinishesInTimeAsync(running).ConfigureAwait(true))
        {
            done.SetResult();
            return await running.ConfigureAwait(true);
        }

        _ = FinishLateAsync(running, done, late);
        return noAnswer;
    }

    private async Task<bool> FinishesInTimeAsync(Task task)
    {
        if (task.IsCompleted)
        {
            return true;
        }

        using var cancel = new CancellationTokenSource();
        var isFinished = await Task.WhenAny(task, Task.Delay(timeout, cancel.Token)).ConfigureAwait(true) == task;
        await cancel.CancelAsync().ConfigureAwait(true);
        return isFinished;
    }

    /// <summary>Later work still waits for what hangs.</summary>
    private static async Task PassOnAsync(Task previous, TaskCompletionSource done)
    {
        await previous.ConfigureAwait(false);
        done.SetResult();
    }

    private static async Task FinishLateAsync<T>(Task<T> running, TaskCompletionSource done, Action<T> late)
    {
        try
        {
            late(await running.ConfigureAwait(true));
        }
        finally
        {
            done.SetResult();
        }
    }
}
