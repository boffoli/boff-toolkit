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
    /// The life of a scheduler: its first run at the start time (BRS-BTK-POST-2), no run after the end time and the stop by
    /// itself (BRS-BTK-POST-3), the stop and the dispose without an exception nobody observes and the start after a stop
    /// (BRS-BTK-POST-4). Every case waits for a signal (a callback, a line of the scheduler's logger, a state reached) with
    /// a generous timeout, never for a fixed time, and reaches no network (BRS-BTK-INV-1).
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
        /// BRS-BTK-POST-3: no run comes after the end time; the scheduler stops by itself, and then
        /// <see cref="IJobScheduler.IsRunning"/> says <c>false</c>.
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
            Assert.All(runs, at => Assert.True(at <= endTime, $"a run came at {at:HH:mm:ss.fff}, after the end time {endTime:HH:mm:ss.fff}."));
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

        /// <summary>Waits until <paramref name="condition"/> holds, at most <see cref="Generous"/>; fails the case otherwise.</summary>
        private static async Task WaitUntilAsync(Func<bool> condition, string what) {
            var deadline = DateTime.UtcNow + Generous;
            while (!condition()) {
                Assert.True(DateTime.UtcNow < deadline, $"{what} did not come within {Generous.TotalSeconds} seconds.");
                await Task.Delay(10);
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
