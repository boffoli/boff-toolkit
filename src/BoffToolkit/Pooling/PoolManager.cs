using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BoffToolkit.Pooling {
    /// <summary>
    /// Manages a pool of objects for each key, reusing objects instead of creating new ones each time.
    /// This improves performance and reduces the overhead of object creation.
    /// </summary>
    /// <typeparam name="TKey">The type of the key used to identify each pool.</typeparam>
    /// <typeparam name="TValue">The type of objects stored in the pools, which must implement <see cref="IPoolable"/>.</typeparam>
    public class PoolManager<TKey, TValue> : IAsyncDisposable
        where TKey : notnull
        where TValue : class, IPoolable {
        private readonly ConcurrentDictionary<TKey, ConcurrentQueue<TValue>> _pool = new();
        private readonly Func<TKey, TValue> _instanceCreator;
        private readonly int? _maxInstancesPerKey;
        private readonly PoolCleaner<TKey, TValue> _poolCleaner;
        private readonly ILogger _logger;
        private bool _disposed = false;

        /// <summary>
        /// Initializes a new instance of the <see cref="PoolManager{TKey, TValue}"/> class with the specified parameters.
        /// </summary>
        /// <param name="instanceCreator">A function that creates a new instance of the object.</param>
        /// <param name="maxInstancesPerKey">The maximum number of instances to maintain in the pool for each key.</param>
        /// <param name="cleanupInterval">The interval between periodic cleanups.</param>
        /// <param name="maxIdleTime">The maximum idle time before an object is removed.</param>
        /// <param name="logger">The logger the pool writes its lines to; <see cref="NullLogger.Instance"/> when <c>null</c>.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if <paramref name="instanceCreator"/>, <paramref name="cleanupInterval"/>, or <paramref name="maxIdleTime"/> is null or zero.
        /// </exception>
        public PoolManager(Func<TKey, TValue> instanceCreator, int maxInstancesPerKey, TimeSpan cleanupInterval, TimeSpan maxIdleTime, ILogger? logger = null) {
            _logger = logger ?? NullLogger.Instance;
            _instanceCreator = instanceCreator ?? throw new ArgumentNullException(nameof(instanceCreator));
            _maxInstancesPerKey = maxInstancesPerKey;

            // Create and start the pool cleaner
            _poolCleaner = new PoolCleaner<TKey, TValue>(_pool, cleanupInterval, maxIdleTime);
            _poolCleaner.StartCleaning();
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="PoolManager{TKey, TValue}"/> class using
        /// a factory that does not depend on the key.
        /// </summary>
        /// <param name="instanceCreator">A function that creates a new instance of the object.</param>
        /// <param name="maxInstancesPerKey">The maximum number of instances to maintain in the pool for each key.</param>
        /// <param name="cleanupInterval">The interval between periodic cleanups.</param>
        /// <param name="maxIdleTime">The maximum idle time before an object is removed.</param>
        /// <param name="logger">The logger the pool writes its lines to; <see cref="NullLogger.Instance"/> when <c>null</c>.</param>
        public PoolManager(Func<TValue> instanceCreator, int maxInstancesPerKey, TimeSpan cleanupInterval, TimeSpan maxIdleTime, ILogger? logger = null)
            : this(_ => instanceCreator(), maxInstancesPerKey, cleanupInterval, maxIdleTime, logger) {
        }

        /// <summary>
        /// Retrieves an instance of the object for the specified key, or creates a new one if none are available.
        /// </summary>
        /// <param name="key">The key for which to retrieve or create the object.</param>
        /// <param name="activationParams">Optional parameters used to configure the object during activation.</param>
        /// <returns>An instance of the object for the specified key, activated and ready for use.</returns>
        public async Task<TValue> GetOrCreateAsync(TKey key, params object[] activationParams) {
            if (!_pool.TryGetValue(key, out var instances) || instances.IsEmpty) {
                _logger.LogInformation("No instance available in the pool, creating a new instance for key {Key}.", key);
                return await CreateNewInstanceAsync(key, activationParams);
            }

            while (instances.TryDequeue(out var instance)) {
                await instance.ActivateAsync(activationParams);
                _logger.LogInformation("Instance for key {Key} has been activated.", key);

                if (await instance.ValidateAsync()) {
                    _logger.LogInformation("Instance already activated for key {Key}, validated successfully.", key);
                    return instance;
                }
                else {
                    _logger.LogInformation("Validation failed for instance with key {Key}, disposing the instance.", key);
                    await instance.DisposeAsync();
                }
            }

            _logger.LogInformation("Creating a new instance for key {Key} after validation failures.", key);
            return await CreateNewInstanceAsync(key, activationParams);
        }

        /// <summary>
        /// Releases an instance of the object into the pool, preparing it for reuse.
        /// </summary>
        /// <param name="key">The key associated with the object instance.</param>
        /// <param name="instance">The object instance to release.</param>
        public async Task ReleaseAsync(TKey key, TValue instance) {
            await instance.DeactivateAsync();
            _logger.LogInformation("Instance deactivated for key {Key}.", key);

            var instances = _pool.GetOrAdd(key, _ => new ConcurrentQueue<TValue>());
            if (instances.Count < _maxInstancesPerKey) {
                instances.Enqueue(instance);
                _logger.LogInformation("Instance returned to the pool for key {Key}.", key);
            }
            else {
                _logger.LogInformation("The pool for key {Key} is full, disposing the instance.", key);
                await instance.DisposeAsync();
            }
        }

        /// <summary>
        /// Creates a new instance of the object and activates it using the provided creation function.
        /// </summary>
        /// <param name="key">The key for which to create the object.</param>
        /// <param name="activationParams">Optional parameters used to configure the object during activation.</param>
        /// <returns>A new instance of the object, already activated.</returns>
        private async Task<TValue> CreateNewInstanceAsync(TKey key, params object[] activationParams) {
            var newInstance = _instanceCreator(key);
            await newInstance.ActivateAsync(activationParams);
            return newInstance;
        }

        /// <summary>
        /// Releases resources used by the pool manager.
        /// </summary>
        public async ValueTask DisposeAsync() {
            await DisposeAsyncCore();
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Disposes of resources in a manner specific to the derived type.
        /// </summary>
        /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
        protected virtual ValueTask DisposeAsyncCore() {
            if (!_disposed) {
                _poolCleaner?.StopCleaning();
                _disposed = true;
            }
#if NET8_0
            return ValueTask.CompletedTask; // Returns ValueTask for .NET 8.0
#else
            return new ValueTask(Task.CompletedTask); // Converts Task to ValueTask for older frameworks
#endif
        }
    }
}
