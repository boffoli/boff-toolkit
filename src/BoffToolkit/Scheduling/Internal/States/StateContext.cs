using BoffToolkit.Scheduling.Internal.States;
using BoffToolkit.Scheduling.Internal.TaskManagers;

namespace BoffToolkit.Scheduling.Internal {
    /// <summary>
    /// Represents the context for managing the states of a JobScheduler.
    /// </summary>
    /// <remarks>
    /// One transition at a time, under a lock. Each state calls the task manager once per transition. A run that ended by
    /// itself at its end time leaves the task manager inactive: before every transition and every question the context
    /// goes back to the stopped state, so that <see cref="IsRunning"/> tells the truth and a start after it starts again
    /// (BRS-BTK-POST-3, BRS-BTK-POST-4).
    /// </remarks>
    internal class StateContext {
        private readonly object _lock = new();
        private readonly JobSchedulerTaskManager _taskManager;

        /// <summary>
        /// Gets the current state of the JobScheduler.
        /// </summary>
        internal IJobSchedulerState CurrentState { get; private set; }

        // Constants for error messages
        private const string NewStateNullErrorMessage = "The new state cannot be null.";

        /// <summary>
        /// Initializes a new instance of the <see cref="StateContext"/> class, in the stopped state.
        /// </summary>
        /// <param name="taskManager">The task manager of the JobScheduler.</param>
        /// <exception cref="ArgumentNullException">Thrown when the task manager is null.</exception>
        public StateContext(JobSchedulerTaskManager taskManager) {
            _taskManager = taskManager ?? throw new ArgumentNullException(nameof(taskManager));
            CurrentState = new StoppedState(taskManager);
        }

        /// <summary>
        /// Sets a new state for the JobScheduler; called by the states, inside a transition.
        /// </summary>
        /// <param name="newState">The new state to set.</param>
        /// <exception cref="ArgumentNullException">Thrown when the new state is null.</exception>
        public void SetState(IJobSchedulerState newState) {
            CurrentState = newState ?? throw new ArgumentNullException(nameof(newState), NewStateNullErrorMessage);
        }

        /// <summary>
        /// Starts the JobScheduler.
        /// </summary>
        public void Start() => Transition(state => state.Start(this));

        /// <summary>
        /// Stops the JobScheduler.
        /// </summary>
        public void Stop() => Transition(state => state.Stop(this));

        /// <summary>
        /// Pauses the JobScheduler.
        /// </summary>
        public void Pause() => Transition(state => state.Pause(this));

        /// <summary>
        /// Resumes the JobScheduler if it has been paused.
        /// </summary>
        public void Resume() => Transition(state => state.Resume(this));

        /// <summary>Whether the JobScheduler is stopped, by a stop or at its end time.</summary>
        public bool IsStopped() => Ask(state => state.IsStopped());

        /// <summary>Whether the JobScheduler is paused.</summary>
        public bool IsPaused() => Ask(state => state.IsPaused());

        /// <summary>Whether the JobScheduler is running: started, and neither stopped nor past its end time.</summary>
        public bool IsRunning() => Ask(state => state.IsRunning());

        private void Transition(Action<IJobSchedulerState> transition) {
            lock (_lock) {
                Settle();
                transition(CurrentState);
            }
        }

        private bool Ask(Func<IJobSchedulerState, bool> question) {
            lock (_lock) {
                Settle();
                return question(CurrentState);
            }
        }

        /// <summary>
        /// Goes back to the stopped state when the run has ended by itself.
        /// </summary>
        private void Settle() {
            if (!CurrentState.IsStopped() && !_taskManager.IsActive) {
                CurrentState = new StoppedState(_taskManager);
            }
        }
    }
}
