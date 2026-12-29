using Microsoft.Extensions.Logging;
using BoffToolkit.Scheduling.Internal.Contexts;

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
    /// Executes the scheduling task asynchronously, until <paramref name="token"/> is canceled or the end time is reached.
    /// </summary>
    /// <remarks>
    /// The first run comes at the start time, or at once when the start time has passed (BRS-BTK-POST-2); each next run at
    /// the period rule's next occurrence after the run before. No run comes after the end time: there the task ends by
    /// itself (BRS-BTK-POST-3). A cancellation ends the task without an exception.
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
            var now = DateTime.Now;
            var nextExecution = context.StartTime > now ? context.StartTime : now;

            while (true) {
                if (context.EndTime is { } endTime && nextExecution > endTime) {
                    logger.LogInformation("The scheduler reached its end time.");
                    return;
                }

                // Attende fino alla prossima esecuzione pianificata
                await WaitUntilAsync(nextExecution, token).ConfigureAwait(false);

                // A wait longer than expected (a machine asleep) may wake after the end time: no run there.
                if (context.EndTime is { } end && DateTime.Now > end) {
                    logger.LogInformation("The scheduler reached its end time.");
                    return;
                }

                // Se lo scheduler è in pausa, salta l'esecuzione
                if (!isPaused()) {
                    // Avvia il callback in modalità asincrona, senza attenderlo
                    _ = Task.Run(() => PerformScheduledTaskAsync(context, logger));
                }

                now = DateTime.Now;
                nextExecution = CalculateNextExecutionTime(context, nextExecution > now ? nextExecution : now, logger);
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
    /// Waits until <paramref name="moment"/> by the clock, never less, in waits of at most <see cref="LongestWait"/>.
    /// </summary>
    /// <param name="moment">The moment to wait for.</param>
    /// <param name="token">The cancellation token; a cancellation ends the wait with an <see cref="OperationCanceledException"/>.</param>
    private static async Task WaitUntilAsync(DateTime moment, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        TimeSpan delay;
        while ((delay = moment - DateTime.Now) > TimeSpan.Zero) {
            // At least a millisecond: a shorter delay would be zero, and the loop would spin until the moment.
            var wait = delay > LongestWait ? LongestWait : delay < TimeSpan.FromMilliseconds(1) ? TimeSpan.FromMilliseconds(1) : delay;
            await Task.Delay(wait, token).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Esegue il callback pianificato in modo asincrono.
    /// </summary>
    /// <param name="context">Il contesto del job scheduler contenente il callback da eseguire.</param>
    /// <param name="logger">Il logger dello scheduler.</param>
    private static async Task PerformScheduledTaskAsync(JobSchedulerContext context, ILogger logger) {
        try {
            await context.CallbackAdapter.ExecuteAsync();
            logger.LogDebug("Callback executed successfully.");
        }
        catch (Exception ex) {
            logger.LogError(ex, "Error executing callback.");
        }
    }

    /// <summary>
    /// Calcola il prossimo orario di esecuzione in base alle regole di schedulazione.
    /// </summary>
    /// <param name="context">Il contesto contenente le regole di schedulazione.</param>
    /// <param name="fromTime">L'orario da cui calcolare la prossima esecuzione.</param>
    /// <param name="logger">Il logger dello scheduler.</param>
    /// <returns>Il prossimo orario di esecuzione calcolato.</returns>
    private static DateTime CalculateNextExecutionTime(JobSchedulerContext context, DateTime fromTime, ILogger logger) {
        try {
            return context.PeriodRule.GetNextOccurrence(fromTime);
        }
        catch (Exception ex) {
            logger.LogError(ex, "Error calculating next occurrence.");
            throw;
        }
    }
}
