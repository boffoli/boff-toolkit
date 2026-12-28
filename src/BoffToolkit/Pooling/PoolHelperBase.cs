using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BoffToolkit.Pooling {
    /// <summary>
    /// Abstract base class for managing pooling operations of <see cref="IPoolable"/> objects.
    /// </summary>
    /// <typeparam name="TPoolable">
    /// The type of object managed in the pool, which implements <see cref="IPoolable"/>.
    /// </typeparam>
    /// <remarks>
    /// Initializes a new instance of the <see cref="PoolHelperBase{TPoolable}"/> class.
    /// </remarks>
    /// <param name="poolable">The object managed in the pool.</param>
    /// <param name="logger">The logger the helper writes its lines to; <see cref="NullLogger.Instance"/> when <c>null</c>.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown if <paramref name="poolable"/> is <c>null</c>.
    /// </exception>
    public abstract class PoolHelperBase<TPoolable>(TPoolable poolable, ILogger? logger = null) where TPoolable : class, IPoolable {
        /// <summary>
        /// The object managed in the pool.
        /// </summary>
        protected readonly TPoolable _poolable = poolable ?? throw new ArgumentNullException(nameof(poolable));

        /// <summary>
        /// The logger the helper writes its lines to: the one given, or <see cref="NullLogger.Instance"/>.
        /// </summary>
        private readonly ILogger _logger = logger ?? NullLogger.Instance;

        /// <summary>
        /// Activates the object if it is not already active.
        /// </summary>
        /// <param name="activationParams">Optional parameters for activation.</param>
        /// <returns>A <see cref="Task"/> representing the asynchronous activation operation.</returns>
        public async Task ActivateAsync(params object[] activationParams) {
            if (!_poolable.IsActive) {
                await ActivateSpecificAsync(activationParams);
                _poolable.IsActive = true;
                _poolable.LastUsedTime = DateTime.UtcNow;
                _logger.LogInformation("{Poolable} activated.", typeof(TPoolable).Name);
            }
        }

        /// <summary>
        /// Validates the current state of the object.
        /// </summary>
        /// <returns>
        /// <c>true</c> if the validation succeeds; otherwise, <c>false</c>.
        /// </returns>
        public async Task<bool> ValidateAsync() {
            if (!_poolable.IsActive) {
                return false;
            }

            try {
                if (!await ValidateSpecificAsync()) {
                    _logger.LogError("Validation of {Poolable} failed.", typeof(TPoolable).Name);
                    return false;
                }
            }
            catch (Exception ex) {
                _logger.LogError(ex, "Validation error for {Poolable}.", typeof(TPoolable).Name);
                return false;
            }

            _logger.LogInformation("Validation of {Poolable} succeeded.", typeof(TPoolable).Name);
            return true;
        }

        /// <summary>
        /// Deactivates the object if it is active.
        /// </summary>
        /// <returns>A <see cref="Task"/> representing the asynchronous deactivation operation.</returns>
        public async Task DeactivateAsync() {
            if (_poolable.IsActive) {
                await DeactivateSpecificAsync();
                _poolable.IsActive = false;
                _logger.LogInformation("{Poolable} deactivated.", typeof(TPoolable).Name);
            }
        }

        /// <summary>
        /// Disposes resources used by the object manager.
        /// </summary>
        /// <returns>A <see cref="ValueTask"/> representing the asynchronous disposal operation.</returns>
        public async ValueTask DisposeAsync() {
            if (_poolable.IsActive) {
                await DeactivateAsync();
            }
            await DisposeSpecificAsync();
            _poolable.IsActive = false;
            _logger.LogInformation("{Poolable} disposed.", typeof(TPoolable).Name);
        }

        /// <summary>
        /// Activates the object in a manner specific to the derived type.
        /// </summary>
        /// <param name="activationParams">Optional parameters for activation.</param>
        /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
        protected abstract Task ActivateSpecificAsync(params object[] activationParams);

        /// <summary>
        /// Validates the object's state in a manner specific to the derived type.
        /// </summary>
        /// <returns>
        /// A <see cref="Task{TResult}"/> representing the asynchronous operation, 
        /// with a boolean result indicating whether validation succeeded.
        /// </returns>
        protected abstract Task<bool> ValidateSpecificAsync();

        /// <summary>
        /// Deactivates the object in a manner specific to the derived type.
        /// </summary>
        /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
        protected abstract Task DeactivateSpecificAsync();

        /// <summary>
        /// Disposes resources in a manner specific to the derived type.
        /// </summary>
        /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
        protected abstract Task DisposeSpecificAsync();
    }
}