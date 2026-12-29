namespace BoffToolkit.Scheduling.Internal.HttpCalls {
    /// <summary>
    /// The asynchronous path of the package's HTTP calls: the callback adapter awaits it, so that a run's HTTP call holds no
    /// thread while it waits for the answer (BRS-BTK-POST-11).
    /// </summary>
    /// <typeparam name="TResult">The type of the result produced by the HTTP call.</typeparam>
    internal interface IAsyncHttpCall<TResult> {
        /// <summary>
        /// Sends the request and reads the answer, awaiting both.
        /// </summary>
        /// <returns>The answer, deserialized as <typeparamref name="TResult"/>.</returns>
        Task<TResult> ExecuteAsync();
    }
}
