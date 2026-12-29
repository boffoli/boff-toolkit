using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BoffToolkit.Scheduling;
using BoffToolkit.Scheduling.Factories;
using BoffToolkit.Scheduling.PeriodRules;
using Microsoft.Extensions.Logging;

namespace BoffToolkit.Test {
    /// <summary>
    /// The life of a scheduler: its first run at the start time, or at a calendar rule's first occurrence (BRS-BTK-POST-2), no
    /// run after the end time, the run due at it still coming, and the stop by itself (BRS-BTK-POST-3), the stop and the
    /// dispose without an exception nobody observes and the start after a stop (BRS-BTK-POST-4), no run while the callback
    /// before still runs (BRS-BTK-POST-8), a dispose from two threads at once (BRS-BTK-POST-10). Every case waits for a
    /// signal (a callback, a line of the scheduler's logger, a state reached) with a generous timeout, never for a fixed
    /// time, and reaches no network (BRS-BTK-INV-1).
    /// </summary>
    public class JobSchedulerLifecycleTests {
        /// <summary>How long a case waits for a signal before it fails; it goes on as soon as the signal comes.</summary>
        private static readonly TimeSpan Generous = TimeSpan.FromSeconds(30);

        /// <summary>A period no case waits for: a run that comes within <see cref="Generous"/> did not wait for it.</summary>
        private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

        /// <summary>The short period of the cases that need several runs.</summary>
        private static readonly TimeSpan Period = TimeSpan.FromMilliseconds(100);

        /// <summary>
        /// BRS-BTK-POST-2: the first run comes at the start time, not one period after <see cref="IJobScheduler.Start"/>.
        /// </summary>
        [Fact]
        public async Task The_first_run_comes_at_the_start_time() {
            var startTime = DateTime.Now.AddMilliseconds(300);
            var ran = Signal<DateTime>();
            using var scheduler = Build(startTime, null, Hour, () => ran.TrySetResult(DateTime.Now));

            scheduler.Start();
            var at = await WaitForAsync(ran.Task, "the first run at the start time");

            Assert.True(at >= startTime, $"the first run came at {at:HH:mm:ss.fff}, before the start time {startTime:HH:mm:ss.fff}.");
        }

        /// <summary>
        /// BRS-BTK-POST-2: when the start time has passed, the first run comes at once.
        /// </summary>
        [Fact]
        public async Task The_first_run_comes_at_once_when_the_start_time_has_passed() {
            var ran = Signal<DateTime>();
            using var scheduler = Build(DateTime.Now - Hour, null, Hour, () => ran.TrySetResult(DateTime.Now));

            var started = DateTime.Now;
            scheduler.Start();
            var at = await WaitForAsync(ran.Task, "the first run of a scheduler whose start time has passed");

            Assert.True(at >= started);
        }

        /// <summary>
        /// BRS-BTK-POST-2: for a calendar rule the first run comes at the rule's first occurrence at or after the later of the
        /// start time and now, not at once. Here a daily rule at a time of day a moment from now, with a start time an hour
        /// ago: before the fix the run came at once, at the start of the scheduler.
        /// </summary>
        [Fact]
        public async Task The_first_run_of_a_daily_rule_comes_at_its_time_of_day_not_at_once() {
            var occurrence = DateTime.Now.AddMilliseconds(500);
            var ran = Signal<DateTime>();
            using var scheduler = JobSchedulerBuilderDaily
                .SetStartTime(DateTime.Now - Hour)
                .SetNoEnd()
                .SetPeriod(PeriodRuleFactory.CreateDailyPeriodRule(occurrence))
                .SetCallback(() => { ran.TrySetResult(DateTime.Now); })
                .SkipRegistry()
                .Build();

            scheduler.Start();
            var at = await WaitForAsync(ran.Task, "the first run of the daily rule");

            Assert.True(at >= occurrence, $"the first run came at {at:HH:mm:ss.fff}, before the rule's occurrence {occurrence:HH:mm:ss.fff}.");
        }

        /// <summary>
        /// BRS-BTK-POST-3: no run comes after the end time; the scheduler stops by itself, and then
        /// <see cref="IJobScheduler.IsRunning"/> says <c>false</c>. The first run comes at once, at or after the start time,
        /// and the occurrences up to the end time are at most four; a run due before the end time may run a little after it
        /// on a busy machine, so the case counts the runs instead of reading their clock.
        /// </summary>
        [Fact]
        public async Task No_run_comes_after_the_end_time_and_the_scheduler_stops_by_itself() {
            var startTime = DateTime.Now;
            var endTime = startTime.AddMilliseconds(350);
            var runs = new ConcurrentQueue<DateTime>();
            using var scheduler = Build(startTime, endTime, Period, () => runs.Enqueue(DateTime.Now));

            scheduler.Start();
            await WaitUntilAsync(() => !scheduler.IsRunning(), "the scheduler stopping by itself at its end time");

            Assert.True(scheduler.IsStopped());
            Assert.NotEmpty(runs);
            Assert.True(runs.Count <= 4, $"{runs.Count} runs, more than the four occurrences up to the end time.");
        }

        /// <summary>
        /// BRS-BTK-POST-3: the run due at the end time still comes: the end time is compared with the run's scheduled moment,
        /// not with the clock after the wait. Periods of 500 ms from a start time 100 ms ahead, and an end time two periods
        /// after the start: three runs, the last one due at the end time, and none after it. Before the fix the next run was
        /// counted from the clock after the run before, so it drifted past the end time, and a run that woke at the end time
        /// was dropped because the clock had passed it.
        /// </summary>
        [Fact]
        public async Task The_run_due_at_the_end_time_still_comes() {
            var period = TimeSpan.FromMilliseconds(500);
            var startTime = DateTime.Now.AddMilliseconds(100);
            var endTime = startTime + period + period;
            var runs = new ConcurrentQueue<DateTime>();
            using var scheduler = Build(startTime, endTime, period, () => runs.Enqueue(DateTime.Now));

            scheduler.Start();
            await WaitUntilAsync(() => !scheduler.IsRunning(), "the scheduler stopping by itself at its end time");

            Assert.Contains(runs, at => at >= endTime);
            Assert.True(runs.Count <= 3, $"{runs.Count} runs, more than the three occurrences up to the end time.");
        }

        /// <summary>
        /// BRS-BTK-POST-3: a scheduler whose end time has already passed never runs, and stops at once.
        /// </summary>
        [Fact]
        public async Task A_scheduler_whose_end_time_has_passed_never_runs() {
            var runs = 0;
            using var scheduler = Build(DateTime.Now - Hour - Hour, DateTime.Now - Hour, Period, () => Interlocked.Increment(ref runs));

            scheduler.Start();
            await WaitUntilAsync(() => !scheduler.IsRunning(), "a scheduler past its end time stopping");

            Assert.Equal(0, Volatile.Read(ref runs));
        }

        /// <summary>
        /// BRS-BTK-POST-4: <see cref="IJobScheduler.Stop"/> and <see cref="IDisposable.Dispose"/> end the background task
        /// without an exception nobody observes. Before the fix the task read a token source that the stop had cleared, and
        /// ended with a <see cref="NullReferenceException"/> that the finalizer reported as unobserved.
        /// </summary>
        [Fact]
        public async Task Stop_and_Dispose_end_the_background_task_without_an_unobserved_exception() {
            var unobserved = new ConcurrentQueue<Exception>();
            EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, args) => {
                if (args.Exception.ToString().Contains("BoffToolkit.Scheduling", StringComparison.Ordinal)) {
                    unobserved.Enqueue(args.Exception);
                }
            };
            TaskScheduler.UnobservedTaskException += handler;
            try {
                var stoppedLog = new SignallingLogger("Scheduler was canceled.");
                var disposedLog = new SignallingLogger("Scheduler was canceled.");
                var stoppedRan = Signal<bool>();
                var disposedRan = Signal<bool>();
                using var stopped = Build(DateTime.Now, null, Period, () => stoppedRan.TrySetResult(true), stoppedLog);
                var disposed = Build(DateTime.Now, null, Period, () => disposedRan.TrySetResult(true), disposedLog);

                stopped.Start();
                disposed.Start();
                await WaitForAsync(stoppedRan.Task, "the run of the scheduler to stop");
                await WaitForAsync(disposedRan.Task, "the run of the scheduler to dispose");
                stopped.Stop();
                disposed.Dispose();

                // Until both background tasks have ended (their last line), collecting the garbage: a task that ended with
                // an exception nobody observed is reported by its finalizer.
                var deadline = DateTime.UtcNow + Generous;
                while (!(stoppedLog.Seen.Task.IsCompleted && disposedLog.Seen.Task.IsCompleted) && unobserved.IsEmpty) {
                    Assert.True(DateTime.UtcNow < deadline, $"the background tasks did not end within {Generous.TotalSeconds} seconds.");
                    Collect();
                    await Task.Delay(10);
                }
                Collect();
                Collect();

                Assert.True(unobserved.IsEmpty, "an exception nobody observed: " + string.Join(Environment.NewLine, unobserved));
                Assert.True(stopped.IsStopped());
                Assert.False(stopped.IsRunning());
                Assert.False(disposed.IsRunning());
            }
            finally {
                TaskScheduler.UnobservedTaskException -= handler;
            }

            static void Collect() {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }

        /// <summary>
        /// BRS-BTK-POST-4: a scheduler stopped and started again in a row runs again, round after round, and
        /// <see cref="IJobScheduler.IsRunning"/> tells the truth after each step. Before the fix the new loop found the gate
        /// still held by the loop being stopped, returned at once, and the scheduler never ran again while it said it was
        /// running.
        /// </summary>
        [Fact]
        public async Task A_scheduler_stopped_and_started_again_in_a_row_runs_again() {
            const int rounds = 10;
            var round = 0;
            var ran = Enumerable.Range(0, rounds).Select(_ => Signal<bool>()).ToArray();
            using var scheduler = Build(DateTime.Now, null, Period, () => ran[Volatile.Read(ref round)].TrySetResult(true));

            scheduler.Start();
            await WaitForAsync(ran[0].Task, "the first run");
            for (var next = 1; next < rounds; next++) {
                scheduler.Stop();
                Assert.False(scheduler.IsRunning());
                Assert.True(scheduler.IsStopped());

                Volatile.Write(ref round, next);
                scheduler.Start();
                Assert.True(scheduler.IsRunning());
                await WaitForAsync(ran[next].Task, $"the run of round {next + 1}, after a stop and a start in a row");
                Assert.True(scheduler.IsRunning());
            }
        }

        /// <summary>
        /// BRS-BTK-POST-8: a run does not start while the callback of the run before still runs: it is skipped, and the next
        /// run comes at a next occurrence. Periods of 100 ms, and a first callback that holds until the case releases it: the
        /// case waits for two skipped runs (a line of the scheduler's logger), releases the callback, and waits for the next
        /// run; no two callbacks ever run at the same time. Before the fix a run started at each period, so a second
        /// callback entered while the first one held.
        /// </summary>
        [Fact]
        public async Task A_run_does_not_start_while_the_callback_before_still_runs() {
            var entries = 0;
            var concurrent = 0;
            var mostConcurrent = 0;
            using var release = new ManualResetEventSlim(false);
            var firstEntered = Signal<bool>();
            var secondEntered = Signal<bool>();
            var logger = new LinesLogger();
            using var scheduler = Build(DateTime.Now, null, Period, () => {
                var entry = Interlocked.Increment(ref entries);
                var now = Interlocked.Increment(ref concurrent);
                int most;
                while (now > (most = Volatile.Read(ref mostConcurrent)) && Interlocked.CompareExchange(ref mostConcurrent, now, most) != most) { }
                if (entry == 1) {
                    firstEntered.TrySetResult(true);
                    release.Wait(Generous);
                }
                else {
                    secondEntered.TrySetResult(true);
                }
                Interlocked.Decrement(ref concurrent);
            }, logger);

            try {
                scheduler.Start();
                await WaitForAsync(firstEntered.Task, "the first callback");
                var skippedTwice = logger.WhenSeen(SkippedLine, 2);
                await WaitForAsync(Task.WhenAny(skippedTwice, secondEntered.Task), "two skipped runs while the first callback holds");
                Assert.True(Volatile.Read(ref mostConcurrent) == 1, "a second callback started while the first one still ran.");
            }
            finally {
                release.Set();
            }

            await WaitForAsync(secondEntered.Task, "the next run after the first callback ended");
            Assert.Equal(1, Volatile.Read(ref mostConcurrent));
        }

        /// <summary>
        /// BRS-BTK-POST-10: <see cref="IDisposable.Dispose"/> called from two threads at once stops the scheduler once, without
        /// an exception: one dispose stops it, the other returns. Twenty schedulers, each disposed by two threads released
        /// together. Before the fix both threads passed the unsynchronised check, and the second stopped a stopped scheduler
        /// (the line "The task is already stopped.").
        /// </summary>
        [Fact]
        public void Dispose_from_two_threads_at_once_stops_the_scheduler_once_without_an_exception() {
            for (var round = 0; round < 20; round++) {
                var logger = new LinesLogger();
                var scheduler = Build(DateTime.Now.AddHours(1), null, Hour, () => { }, logger);
                scheduler.Start();
                var failures = new ConcurrentQueue<Exception>();
                using var together = new Barrier(2);
                var threads = Enumerable.Range(0, 2).Select(_ => new Thread(() => {
                    together.SignalAndWait();
                    try {
                        scheduler.Dispose();
                    }
                    catch (Exception ex) {
                        failures.Enqueue(ex);
                    }
                }) { IsBackground = true }).ToArray();

                foreach (var thread in threads) {
                    thread.Start();
                }
                foreach (var thread in threads) {
                    Assert.True(thread.Join(Generous), $"a dispose did not return within {Generous.TotalSeconds} seconds.");
                }

                Assert.True(failures.IsEmpty, "a dispose threw: " + string.Join(Environment.NewLine, failures));
                Assert.True(scheduler.IsDisposed());
                Assert.Equal(1, logger.Count("Stopping the currently running task."));
                Assert.Equal(0, logger.Count("The task is already stopped."));
            }
        }

        /// <summary>The line the scheduler writes, at Debug, for a run skipped because the callback before still runs.</summary>
        private const string SkippedLine = "A run was skipped: the callback of the run before is still running.";

        private static IJobScheduler<ITimeSpanPeriodRule> Build(DateTime startTime, DateTime? endTime, TimeSpan period, Action callback, ILogger? logger = null) {
            var withStart = JobSchedulerBuilderTimeSpan.SetStartTime(startTime);
            var withEnd = endTime.HasValue ? withStart.SetEnd(endTime.Value) : withStart.SetNoEnd();
            var step = withEnd
                .SetPeriod(PeriodRuleFactory.CreateTimeSpanPeriodRule(period))
                .SetCallback(callback)
                .SkipRegistry();
            return (logger == null ? step : step.WithLogger(logger)).Build();
        }

        private static TaskCompletionSource<T> Signal<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Waits for <paramref name="signal"/> at most <see cref="Generous"/>; fails the case if it never comes.</summary>
        private static async Task<T> WaitForAsync<T>(Task<T> signal, string what) {
            var winner = await Task.WhenAny(signal, Task.Delay(Generous));
            Assert.True(winner == signal, $"{what} did not come within {Generous.TotalSeconds} seconds.");
            return await signal;
        }

        /// <summary>Waits for <paramref name="signal"/> at most <see cref="Generous"/>; fails the case if it never comes.</summary>
        private static async Task WaitForAsync(Task signal, string what) {
            var winner = await Task.WhenAny(signal, Task.Delay(Generous));
            Assert.True(winner == signal, $"{what} did not come within {Generous.TotalSeconds} seconds.");
            await signal;
        }

        /// <summary>Waits until <paramref name="condition"/> holds, at most <see cref="Generous"/>; fails the case otherwise.</summary>
        private static async Task WaitUntilAsync(Func<bool> condition, string what) {
            var deadline = DateTime.UtcNow + Generous;
            while (!condition()) {
                Assert.True(DateTime.UtcNow < deadline, $"{what} did not come within {Generous.TotalSeconds} seconds.");
                await Task.Delay(10);
            }
        }

        /// <summary>A logger that keeps the lines of the scheduler, counts them, and signals when a line has come often enough.</summary>
        private sealed class LinesLogger : ILogger {
            private readonly ConcurrentQueue<string> _lines = new();
            private readonly ConcurrentQueue<(string Line, int Times, TaskCompletionSource<bool> Seen)> _waits = new();

            public int Count(string line) => _lines.Count(seen => seen == line);

            public Task WhenSeen(string line, int times) {
                var seen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _waits.Enqueue((line, times, seen));
                Check();
                return seen.Task;
            }

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) {
                _lines.Enqueue(formatter(state, exception));
                Check();
            }

            private void Check() {
                foreach (var (line, times, seen) in _waits) {
                    if (!seen.Task.IsCompleted && Count(line) >= times) {
                        seen.TrySetResult(true);
                    }
                }
            }
        }

        /// <summary>A logger that signals when the scheduler writes a given line.</summary>
        private sealed class SignallingLogger(string line) : ILogger {
            public TaskCompletionSource<bool> Seen { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) {
                if (formatter(state, exception) == line) {
                    Seen.TrySetResult(true);
                }
            }
        }
    }
}
