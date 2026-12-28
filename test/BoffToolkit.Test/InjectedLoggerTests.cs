using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BoffToolkit.Pooling;
using BoffToolkit.Scheduling;
using BoffToolkit.Scheduling.Factories;
using BoffToolkit.Scheduling.PeriodRules;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BoffToolkit.Test;

/// <summary>
/// Boff.Toolkit 2.0.0 has no logging of its own: the pools and the scheduler write to the <see cref="ILogger"/> given by
/// whoever makes them, and to <see cref="NullLogger"/> without one (BML-BTK-POST-1, BML-BTK-POST-2).
/// </summary>
public sealed class InjectedLoggerTests {
    private static readonly Assembly Toolkit = typeof(PoolManager<,>).Assembly;

    [Fact]
    public void The_package_has_no_logging_of_its_own_and_references_only_the_abstractions() {
        var types = Toolkit.GetTypes();
        Assert.DoesNotContain(types, type => type.Namespace == "BoffToolkit.Logging");
        Assert.DoesNotContain(types, type => type.FullName == "BoffToolkit.Exceptions.ExceptionLogger");

        var references = Toolkit.GetReferencedAssemblies().Select(name => name.Name).ToList();
        Assert.Contains("Microsoft.Extensions.Logging.Abstractions", references);
        Assert.DoesNotContain(references, name => name!.StartsWith("Microsoft.Extensions.Logging", StringComparison.Ordinal)
            && name != "Microsoft.Extensions.Logging.Abstractions");
    }

    [Fact]
    public void No_type_of_the_package_holds_a_static_logger() {
        const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var statics = Toolkit.GetTypes()
            .SelectMany(type => type.GetFields(Statics).Select(field => (type, field.Name, Type: field.FieldType))
                .Concat(type.GetProperties(Statics).Select(property => (type, property.Name, Type: property.PropertyType))))
            .Where(member => typeof(ILogger).IsAssignableFrom(member.Type) || typeof(ILoggerFactory).IsAssignableFrom(member.Type))
            .Select(member => $"{member.type.FullName}.{member.Name}")
            .ToList();
        Assert.Empty(statics);
    }

    [Fact]
    public async Task A_pool_given_a_logger_writes_its_lines_to_it() {
        var logger = new RecordingLogger();
        var pool = new PoolManager<string, Pooled>(() => new Pooled(logger), 1, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1), logger);

        var first = await pool.GetOrCreateAsync("a");
        await pool.ReleaseAsync("a", first);
        var again = await pool.GetOrCreateAsync("a");
        await pool.ReleaseAsync("a", again);
        await pool.ReleaseAsync("a", new Pooled(logger));
        await pool.DisposeAsync();

        Assert.Contains(logger.Lines, line => line.Level == LogLevel.Information
            && line.Text == "No instance available in the pool, creating a new instance for key a.");
        Assert.Contains(logger.Lines, line => line.Level == LogLevel.Information && line.Text == "Instance returned to the pool for key a.");
        Assert.Contains(logger.Lines, line => line.Level == LogLevel.Information
            && line.Text == "Instance already activated for key a, validated successfully.");
        Assert.Contains(logger.Lines, line => line.Level == LogLevel.Information && line.Text == "The pool for key a is full, disposing the instance.");
        Assert.Contains(logger.Lines, line => line.Level == LogLevel.Information && line.Text == "Pooled activated.");
        Assert.Contains(logger.Lines, line => line.Level == LogLevel.Information && line.Text == "Pooled disposed.");
        Assert.Contains(logger.Lines, line => line.Template == "No instance available in the pool, creating a new instance for key {Key}."
            && Equals(line.Values["Key"], "a"));
    }

    [Fact]
    public async Task A_pool_helper_attaches_the_exception_of_a_failed_validation_never_its_text() {
        var logger = new RecordingLogger();
        var failure = new InvalidOperationException("the secret text of the failure");
        var pooled = new Pooled(logger, failure);

        await pooled.ActivateAsync();
        Assert.False(await pooled.ValidateAsync());

        var line = Assert.Single(logger.Lines, line => line.Level == LogLevel.Error);
        Assert.Same(failure, line.Exception);
        Assert.Equal("Validation error for Pooled.", line.Text);
        Assert.DoesNotContain("secret", line.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_pool_without_a_logger_works_and_writes_to_the_null_logger() {
        var pool = new PoolManager<string, Pooled>(() => new Pooled(null), 1, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        var pooled = await pool.GetOrCreateAsync("a");
        Assert.True(pooled.IsActive);
        await pool.ReleaseAsync("a", pooled);
        Assert.Same(pooled, await pool.GetOrCreateAsync("a"));

        Assert.Same(NullLogger.Instance, Field(pool, "_logger"));
        Assert.Same(NullLogger.Instance, Field(pooled.Helper, "_logger"));
        await pool.DisposeAsync();
    }

    [Fact]
    public void A_scheduler_given_a_logger_writes_its_lines_to_it_and_without_one_to_the_null_logger() {
        // Never started: the runner's semaphore is shared by every scheduler of the process, and the timed cases use it.
        var logger = new RecordingLogger();
        using var logged = Scheduler(step => step.WithLogger(logger));

        logged.Pause();
        logged.Resume();
        logged.Stop();

        Assert.Contains(logger.Lines, line => line.Level == LogLevel.Warning
            && line.Text == "Attempted to stop the scheduler, but it is not running.");
        Assert.Contains(logger.Lines, line => line.Level == LogLevel.Warning
            && line.Text == "Attempted to pause while in the stopped state. Operation is not valid.");
        Assert.Contains(logger.Lines, line => line.Level == LogLevel.Warning
            && line.Text == "Attempted to resume while in the stopped state. Operation is not valid.");
        Assert.Contains(logger.Lines, line => line.Level == LogLevel.Warning && line.Text == "The task is already stopped.");
        Assert.True(logged.IsStopped());

        using var silent = Scheduler(step => step);
        silent.Pause();
        silent.Resume();
        silent.Stop();
        Assert.True(silent.IsStopped());
        var state = Field(Field(silent, "_context")!, "<CurrentState>k__BackingField")!;
        var taskManager = Field(state, "_taskManager")!;
        Assert.Same(NullLogger.Instance, taskManager.GetType().GetProperty("Logger", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(taskManager));
    }

    [Fact]
    public void The_builder_refuses_a_null_logger() {
        Assert.Throws<ArgumentNullException>(() => Scheduler(step => step.WithLogger(null!)));
    }

    private static IJobScheduler<ITimeSpanPeriodRule> Scheduler(
        Func<BoffToolkit.Scheduling.BuilderSteps.IBuildableStep<ITimeSpanPeriodRule>, BoffToolkit.Scheduling.BuilderSteps.IBuildableStep<ITimeSpanPeriodRule>> configure) =>
        configure(JobSchedulerBuilderTimeSpan
            .SetStartTime(DateTime.Now.AddHours(1))
            .SetNoEnd()
            .SetPeriod(PeriodRuleFactory.CreateTimeSpanPeriodRule(TimeSpan.FromHours(1)))
            .SetCallback(() => { })
            .SkipRegistry())
        .Build();

    private static object? Field(object target, string name) {
        for (var type = target.GetType(); type != null; type = type.BaseType) {
            var field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field != null) {
                return field.GetValue(target);
            }
        }
        throw new MissingFieldException(target.GetType().FullName, name);
    }

    /// <summary>A poolable whose helper takes the logger given; its validation can fail with an exception.</summary>
    private sealed class Pooled(ILogger? logger, Exception? failure = null) : PoolableBase<Pooled> {
        public PoolHelperBase<Pooled> Helper => _poolHelper;

        protected override PoolHelperBase<Pooled> CreatePoolHelper() => new PooledHelper(this, logger, failure);

        private sealed class PooledHelper(Pooled pooled, ILogger? logger, Exception? failure) : PoolHelperBase<Pooled>(pooled, logger) {
            protected override Task ActivateSpecificAsync(params object[] activationParams) => Task.CompletedTask;

            protected override Task<bool> ValidateSpecificAsync() => failure == null ? Task.FromResult(true) : throw failure;

            protected override Task DeactivateSpecificAsync() => Task.CompletedTask;

            protected override Task DisposeSpecificAsync() => Task.CompletedTask;
        }
    }

    private sealed record Line(LogLevel Level, string Text, string? Template, IReadOnlyDictionary<string, object?> Values, Exception? Exception);

    /// <summary>An <see cref="ILogger"/> that keeps every line written to it, at every level.</summary>
    private sealed class RecordingLogger : ILogger {
        private readonly ConcurrentQueue<Line> _lines = new();

        public IReadOnlyList<Line> Lines => _lines.ToList();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) {
            var values = state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? pairs.ToDictionary(pair => pair.Key, pair => pair.Value)
                : new Dictionary<string, object?>();
            values.TryGetValue("{OriginalFormat}", out var template);
            _lines.Enqueue(new Line(logLevel, formatter(state, exception), template as string, values, exception));
        }
    }
}
