using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BoffToolkit.Scheduling.Internal.Contexts;

namespace BoffToolkit.Scheduling.Internal.TaskManagers {
    /// <summary>
    /// Manages the scheduling task, including starting, stopping, pausing, and resuming operations.
    /// </summary>
    /// <remarks>
    /// Each start makes a run: a background task with its own <see cref="CancellationTokenSource"/>. Whoever forgets the
    /// current run disposes its token source: a stop, after canceling it, or the run itself when it ends by itself. A start
    /// after a stop makes a new run at once; the run being stopped never touches the new one (BRS-BTK-POST-4). A run also ends by itself, at its end time
    /// (BRS-BTK-POST-3): then <see cref="IsActive"/> says <c>false</c>.
    /// </remarks>
    internal class JobSchedulerTaskManager {
        private readonly JobSchedulerContext _context;
        private readonly object _lock = new();
        private CancellationTokenSource? _current; // the token source of the current run; null when no run is active
        private Task _run = Task.CompletedTask;    // the background task of the last run started
        private volatile bool _paused;

        /// <summary>
        /// Initializes a new instance of the <see cref="JobSchedulerTaskManager"/> class.
        /// </summary>
        /// <param name="context">The JobScheduler context containing configurations and the current state.</param>
        /// <param name="logger">The logger the scheduler writes its lines to; <see cref="NullLogger.Instance"/> when <c>null</c>.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="context"/> is <c>null</c>.</exception>
        internal JobSchedulerTaskManager(JobSchedulerContext context, ILogger? logger = null) {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            Logger = logger ?? NullLogger.Instance;
        }

        /// <summary>
        /// The logger of the scheduler: the task manager, its runner and its states write their lines to it.
        /// </summary>
        internal ILogger Logger { get; }

        /// <summary>
        /// Whether a run is active: started, and neither stopped nor ended at its end time.
        /// </summary>
        public bool IsActive {
            get {
                lock (_lock) {
                    return _current != null;
                }
            }
        }

        /// <summary>
        /// The background task of the last run started; it completes, never faulted, when that run has ended.
        /// </summary>
        public Task Run {
            get {
                lock (_lock) {
                    return _run;
                }
            }
        }

        /// <summary>
        /// Starts a run of the scheduling task in the background.
        /// </summary>
        public void Start() {
            lock (_lock) {
                if (_current != null) {
                    Logger.LogWarning("Attempted to start the scheduler, but it is already running.");
                    return;
                }

                var run = new CancellationTokenSource();
                _current = run;
                _paused = false;
                // On the thread pool, so that the run never needs the caller's synchronization context.
                var token = run.Token; // taken now: a stop may dispose the source before the run begins
                _run = Task.Run(() => RunSchedulingTaskAsync(run, token));
            }
        }

        /// <summary>
        /// Runs the scheduling task until it is stopped or reaches its end time; it never ends with an exception.
        /// </summary>
        /// <param name="run">The token source of this run; disposed here only if the run ends by itself.</param>
        /// <param name="token">The token of <paramref name="run"/>.</param>
        private async Task RunSchedulingTaskAsync(CancellationTokenSource run, CancellationToken token) {
            try {
                await JobSchedulingTaskRunner.RunAsync(_context, token, () => _paused, Logger).ConfigureAwait(false);
            }
            catch (Exception ex) {
                Logger.LogError(ex, "Scheduler encountered an unexpected error.");
            }

            bool endedByItself;
            lock (_lock) {
                // A stop has already forgotten this run (and a start may have made a new one): only a run that is still the
                // current one ended by itself, and then nobody else holds its token source.
                endedByItself = ReferenceEquals(_current, run);
                if (endedByItself) {
                    _current = null;
                    _paused = false;
                }
            }
            if (endedByItself) {
                run.Dispose();
                Logger.LogInformation("Scheduler has stopped running.");
            }
            else {
                Logger.LogInformation("Scheduler was canceled.");
            }
        }

        /// <summary>
        /// Stops the current run: it is canceled and forgotten at once, and its background task ends shortly after.
        /// </summary>
        public void Stop() {
            CancellationTokenSource stopped;
            lock (_lock) {
                if (_current == null) {
                    Logger.LogWarning("Attempted to stop the scheduler, but it is not running.");
                    return;
                }

                stopped = _current;
                _current = null;
                _paused = false;
            }

            // Outside the lock: the cancellation may run the end of the run on this thread, and that end takes the lock.
            // The run no longer owns its token source, which is disposed here; a token of a canceled source stays canceled.
            stopped.Cancel();
            stopped.Dispose();
        }

        /// <summary>
        /// Pauses the current run: it keeps its times, and runs no callback until it is resumed.
        /// </summary>
        public void Pause() {
            lock (_lock) {
                if (_current == null || _paused) {
                    Logger.LogWarning("Attempted to pause the scheduler, but it is not running or already paused.");
                    return;
                }
                _paused = true;
            }
        }

        /// <summary>
        /// Resumes the current run after a pause.
        /// </summary>
        public void Resume() {
            lock (_lock) {
                if (_current == null || !_paused) {
                    Logger.LogWarning("Attempted to resume the scheduler, but it is not running or not paused.");
                    return;
                }
                _paused = false;
            }
        }
    }
}
