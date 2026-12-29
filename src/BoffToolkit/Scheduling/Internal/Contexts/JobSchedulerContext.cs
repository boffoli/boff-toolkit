using BoffToolkit.Scheduling.PeriodRules;
using BoffToolkit.Scheduling.Internal.Callbacks;

namespace BoffToolkit.Scheduling.Internal.Contexts {
    /// <summary>
    /// Context for the JobScheduler that holds the necessary information for scheduling.
    /// </summary>
    internal class JobSchedulerContext {
        /// <summary>
        /// Start time of the job.
        /// </summary>
        public DateTime StartTime { get; }

        /// <summary>
        /// End time of the job, if any.
        /// </summary>
        public DateTime? EndTime { get; }

        /// <summary>
        /// Period rule for the job.
        /// </summary>
        public IPeriodRule PeriodRule { get; }

        /// <summary>
        /// Callback adapter for executing the scheduled actions.
        /// </summary>
        public ICallbackAdapter CallbackAdapter { get; }

        /// <summary>
        /// The gate of this scheduler's scheduling loop: at most one loop of this scheduler runs at a time. Each scheduler
        /// has its own, so that the schedulers of a process never wait for one another.
        /// </summary>
        public SemaphoreSlim RunnerGate { get; } = new(1, 1);

        /// <summary>
        /// The run whose callback started last, or <c>null</c> before the first one; only the loop that holds
        /// <see cref="RunnerGate"/> writes it. A run does not start while this one has not completed (BRS-BTK-POST-8), also
        /// across a stop and a start.
        /// </summary>
        public Task? LastRun { get; set; }

        /// <summary>
        /// The wait the loop makes between two runs, a part at a time: <see cref="Task.Delay(TimeSpan, CancellationToken)"/>.
        /// A seam for the tests only, which replace it to reach a moment that real time cannot (BRS-BTK-POST-7).
        /// </summary>
        internal Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

        /// <summary>
        /// Initializes a new instance of the <see cref="JobSchedulerContext"/> class.
        /// </summary>
        /// <param name="startTime">The start time of the job.</param>
        /// <param name="periodRule">The period rule for the job.</param>
        /// <param name="callbackAdapter">The callback adapter.</param>
        /// <param name="endTime">The end time of the job, or <c>null</c> for no end time.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="startTime"/> is not a valid date.</exception>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="periodRule"/> or <paramref name="callbackAdapter"/> is <c>null</c>.
        /// </exception>
        public JobSchedulerContext(DateTime startTime, IPeriodRule periodRule, ICallbackAdapter callbackAdapter, DateTime? endTime = null) {

            if (endTime.HasValue && endTime <= startTime) {
                throw new ArgumentException("The end time must be greater than the start time.", nameof(endTime));
            }

            PeriodRule = periodRule ?? throw new ArgumentNullException(nameof(periodRule), "The period rule cannot be null.");
            CallbackAdapter = callbackAdapter ?? throw new ArgumentNullException(nameof(callbackAdapter), "The callback adapter cannot be null.");
            StartTime = startTime;
            EndTime = endTime;
        }
    }
}