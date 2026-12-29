using Microsoft.Extensions.Logging;
using BoffToolkit.Scheduling.Internal.Contexts;
using BoffToolkit.Scheduling.Internal.PeriodRules;
using BoffToolkit.Scheduling.PeriodRules;

namespace BoffToolkit.Scheduling.Internal.TaskManagers;

/// <summary>
/// Manages the execution of scheduled tasks, handling timing and callback execution.
/// </summary>
internal static class JobSchedulingTaskRunner {
    /// <summary>
    /// The longest single wait: a longer one is made of several, so that a wait of months (an annual rule) is possible, and
    /// a change of the clock is noticed within this time.
    /// </summary>
    private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

    /// <summary>
    /// The line written, at Debug, for a run skipped because the callback of the run before still runs (BRS-BTK-POST-8).
    /// </summary>
    internal const string SkippedLine = "A run was skipped: the callback of the run before is still running.";

    /// <summary>
    /// Executes the scheduling task asynchronously, until <paramref name="token"/> is canceled or the end time is reached.
    /// </summary>
    /// <remarks>
    /// The first run comes at <see cref="FirstRun"/> (BRS-BTK-POST-2); each next run at <see cref="NextRun"/>, counted from
    /// the scheduled moment of the run before. A run whose scheduled moment is after the end time never comes: there the
    /// task ends by itself, and a run due at the end time still comes (BRS-BTK-POST-3). A wait that ends after a stop was
    /// asked starts no callback (BRS-BTK-POST-7), and a run does not start while the callback of the run before still runs:
    /// it is skipped (BRS-BTK-POST-8). The loop never waits for a callback, so a stop or a dispose, also from a callback,
    /// ends it at once; a callback runs on the thread pool, and the HTTP call of a run is awaited there through its
    /// asynchronous path, never blocked on (BRS-BTK-POST-11). A cancellation ends the task without an exception.
    /// </remarks>
    /// <param name="context">The scheduler context containing scheduling details.</param>
    /// <param name="token">The cancellation token to monitor for cancellation requests.</param>
    /// <param name="isPaused">A delegate to check if the scheduler is paused.</param>
    /// <param name="logger">The logger of the scheduler, which receives the runner's lines.</param>
    public static async Task RunAsync(
        JobSchedulerContext context,
        CancellationToken token,
        Func<bool> isPaused,
        ILogger logger) {

        // One loop per scheduler: the gate is the scheduler's own, so the schedulers of a process run side by side. A loop
        // started right after a stop waits here for the loop being stopped to let go.
        try {
            await context.RunnerGate.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) {
            logger.LogInformation("Scheduling task was canceled.");
            return;
        }

        try {
            var nextExecution = FirstRun(context.PeriodRule, context.StartTime, DateTime.Now);

            while (true) {
                // The scheduled moment, not the clock, against the end time: a run due at the end time still comes.
                if (context.EndTime is { } endTime && nextExecution > endTime) {
                    logger.LogInformation("The scheduler reached its end time.");
                    return;
                }

                await WaitUntilAsync(nextExecution, context.Delay, token).ConfigureAwait(false);

                // A stop asked while the wait was ending: no callback (BRS-BTK-POST-7).
                token.ThrowIfCancellationRequested();

                if (isPaused()) {
                    // Paused: the run is skipped, the times are kept.
                }
                else if (context.LastRun is { IsCompleted: false }) {
                    logger.LogDebug(SkippedLine);
                }
                else {
                    // On the thread pool: the loop goes on to the next run, and a synchronous callback holds no thread of it.
                    context.LastRun = Task.Run(() => PerformScheduledTaskAsync(context, logger));
                }

                nextExecution = NextRun(context.PeriodRule, nextExecution, DateTime.Now, context.EndTime);
            }
        }
        catch (OperationCanceledException) {
            logger.LogInformation("Scheduling task was canceled.");
        }
        catch (Exception ex) {
            logger.LogError(ex, "Unexpected error.");
        }
        finally {
            context.RunnerGate.Release();
        }
    }

    /// <summary>
    /// The first run of a scheduler started at <paramref name="now"/> (BRS-BTK-POST-2): for a period rule (a
    /// <see cref="ITimeSpanPeriodRule"/>) the start time, or <paramref name="now"/> when the start time has passed; for a
    /// calendar rule (daily, weekly, monthly, annual) its first occurrence at or after the later of the two.
    /// </summary>
    /// <param name="rule">The period rule of the scheduler.</param>
    /// <param name="startTime">The start time of the scheduler.</param>
    /// <param name="now">The moment of the start.</param>
    /// <returns>The scheduled moment of the first run.</returns>
    internal static DateTime FirstRun(IPeriodRule rule, DateTime startTime, DateTime now) {
        var from = startTime > now ? startTime : now;
        return rule switch {
            ITimeSpanPeriodRule => from,
            IFirstOccurrence calendar => calendar.GetFirstOccurrence(from),
            // A rule made outside the package: its next occurrence after the tick before, which includes the moment itself.
            _ => Advance(rule, from.AddTicks(-1)),
        };
    }

    /// <summary>
    /// The run after the one scheduled at <paramref name="scheduled"/>: the rule's next occurrence after that scheduled
    /// moment, not after the clock, so that the runs keep to the rule and a run due at the end time is one
    /// (BRS-BTK-POST-3). When the loop woke late (a machine asleep or busy) and several occurrences have come, they make one
    /// run, the latest of them, never one past <paramref name="endTime"/>.
    /// </summary>
    /// <param name="rule">The period rule of the scheduler.</param>
    /// <param name="scheduled">The scheduled moment of the run before.</param>
    /// <param name="now">The clock now.</param>
    /// <param name="endTime">The end time of the scheduler, or <c>null</c>.</param>
    /// <returns>The scheduled moment of the next run.</returns>
    internal static DateTime NextRun(IPeriodRule rule, DateTime scheduled, DateTime now, DateTime? endTime) {
        var limit = endTime is { } end && end < now ? end : now;
        var next = Advance(rule, scheduled);
        while (next <= limit) {
            var after = Advance(rule, next);
            if (after > limit) {
                break;
            }
            next = after;
        }

        return next;
    }

    /// <summary>
    /// The rule's next occurrence after <paramref name="from"/>; a rule that does not move forward is an error, so that the
    /// loop never spins on it.
    /// </summary>
    private static DateTime Advance(IPeriodRule rule, DateTime from) {
        var next = rule.GetNextOccurrence(from);
        if (next <= from) {
            throw new InvalidOperationException($"The period rule gave {next:O} as the next occurrence after {from:O}.");
        }

        return next;
    }

    /// <summary>
    /// Waits until <paramref name="moment"/> by the clock, never less, in waits of at most <see cref="LongestWait"/>.
    /// </summary>
    /// <param name="moment">The moment to wait for.</param>
    /// <param name="delay">The wait of one part: <see cref="JobSchedulerContext.Delay"/>.</param>
    /// <param name="token">The cancellation token; a cancellation ends the wait with an <see cref="OperationCanceledException"/>.</param>
    private static async Task WaitUntilAsync(DateTime moment, Func<TimeSpan, CancellationToken, Task> delay, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        TimeSpan left;
        while ((left = moment - DateTime.Now) > TimeSpan.Zero) {
            // At least a millisecond: a shorter delay would be zero, and the loop would spin until the moment.
            var wait = left > LongestWait ? LongestWait : left < TimeSpan.FromMilliseconds(1) ? TimeSpan.FromMilliseconds(1) : left;
            await delay(wait, token).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Runs the callback and awaits it, its HTTP call included (BRS-BTK-POST-11); its failure is logged, never thrown.
    /// </summary>
    /// <param name="context">The scheduler context that holds the callback.</param>
    /// <param name="logger">The logger of the scheduler.</param>
    private static async Task PerformScheduledTaskAsync(JobSchedulerContext context, ILogger logger) {
        try {
            await context.CallbackAdapter.ExecuteAsync().ConfigureAwait(false);
            logger.LogDebug("Callback executed successfully.");
        }
        catch (Exception ex) {
            logger.LogError(ex, "Error executing callback.");
        }
    }
}
