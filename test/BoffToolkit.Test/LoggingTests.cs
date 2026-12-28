using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections.Concurrent;
using BoffToolkit.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

namespace BoffToolkit.Test;

/// <summary>
/// The global logger factory and <see cref="CentralLogger{T}"/> (BDL-BTK-POST-1, BDL-BTK-POST-2, BDL-BTK-POST-3,
/// BDL-BTK-INV-1). One provider is added to the process's factory for every case, and each case reads only the lines
/// of its own category.
/// </summary>
[Collection(nameof(LoggingTests))]
public sealed class LoggingTests {
    private static readonly Recorder Lines = AddOnce();

    private static Recorder AddOnce() {
        var recorder = new Recorder();
        LoggerResources.LoggerFactory.AddProvider(recorder);
        return recorder;
    }

    private static IReadOnlyList<Line> Of<T>() =>
        Lines.All.Where(line => line.Category == typeof(T).FullName!.Replace('+', '.')).ToList();

    private static void Enabled(Action write) {
        var was = LoggerResources.IsLoggingEnabled;
        LoggerResources.IsLoggingEnabled = true;
        try {
            write();
        }
        finally {
            LoggerResources.IsLoggingEnabled = was;
        }
    }

    private sealed class TraceAndDebug;
    private sealed class EveryLevel;
    private sealed class PlainText;
    private sealed class Disabled;

    [Fact]
    public void A_provider_added_to_the_factory_receives_the_trace_and_the_debug_lines() {
        Enabled(() => {
            CentralLogger<TraceAndDebug>.LogTrace("a trace line");
            CentralLogger<TraceAndDebug>.LogDebug("a debug line");
        });

        var lines = Of<TraceAndDebug>();
        Assert.Contains(lines, line => line.Level == LogLevel.Trace && line.Text.Contains("a trace line", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Level == LogLevel.Debug && line.Text.Contains("a debug line", StringComparison.Ordinal));
    }

    [Fact]
    public void The_console_writes_from_information_and_any_other_provider_receives_every_level() {
        var console = typeof(ConsoleLoggerProvider).FullName;

        Assert.False(LoggerResources.Writes(console, "any", LogLevel.Trace));
        Assert.False(LoggerResources.Writes(console, "any", LogLevel.Debug));
        Assert.True(LoggerResources.Writes(console, "any", LogLevel.Information));
        Assert.True(LoggerResources.Writes(console, "any", LogLevel.Error));
        Assert.Equal(LogLevel.Information, LoggerResources.ConsoleMinimumLevel);
        foreach (var level in new[] { LogLevel.Trace, LogLevel.Debug, LogLevel.Information, LogLevel.Critical }) {
            Assert.True(LoggerResources.Writes(typeof(Recorder).FullName, "any", level));
            Assert.True(LoggerResources.Writes(null, "any", level));
        }
    }

    [Fact]
    public void A_factory_made_as_the_processs_writes_the_console_from_information_and_every_level_to_a_provider_added() {
        using var factory = LoggerResources.CreateLoggerFactory();
        var console = factory.CreateLogger("bdl.console");

        Assert.False(console.IsEnabled(LogLevel.Trace));
        Assert.False(console.IsEnabled(LogLevel.Debug));
        Assert.True(console.IsEnabled(LogLevel.Information));

        var recorder = new Recorder();
        factory.AddProvider(recorder);
        var both = factory.CreateLogger("bdl.both");
        both.LogDebug("reaches the provider added");
        Assert.Contains(recorder.All, line => line.Category == "bdl.both" && line.Level == LogLevel.Debug);
    }

    [Fact]
    public void Every_level_attaches_an_exception_as_the_loggers_exception_argument() {
        var errors = new Dictionary<LogLevel, Exception> {
            [LogLevel.Trace] = new InvalidOperationException("trace"),
            [LogLevel.Debug] = new InvalidOperationException("debug"),
            [LogLevel.Information] = new InvalidOperationException("information"),
            [LogLevel.Warning] = new InvalidOperationException("warning"),
            [LogLevel.Error] = new InvalidOperationException("error"),
            [LogLevel.Critical] = new InvalidOperationException("critical"),
        };

        Enabled(() => {
            CentralLogger<EveryLevel>.LogTrace(errors[LogLevel.Trace], "at trace");
            CentralLogger<EveryLevel>.LogDebug(errors[LogLevel.Debug], "at debug");
            CentralLogger<EveryLevel>.LogInformation(errors[LogLevel.Information], "at information");
            CentralLogger<EveryLevel>.LogWarning(errors[LogLevel.Warning], "at warning");
            CentralLogger<EveryLevel>.LogError(errors[LogLevel.Error], "at error");
            CentralLogger<EveryLevel>.LogCritical(errors[LogLevel.Critical], "at critical");
        });

        var lines = Of<EveryLevel>();
        foreach (var (level, error) in errors) {
            var line = Assert.Single(lines, l => l.Level == level);
            Assert.Same(error, line.Exception);
            Assert.StartsWith($"Log{level}: at {error.Message}, Args: ", line.Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_text_of_a_line_is_the_one_of_1_9_0() {
        var error = new InvalidOperationException("boom");

        Enabled(() => {
            CentralLogger<PlainText>.LogDebug("the debug {0}", 1);
            CentralLogger<PlainText>.LogException(error, "the exception");
        });

        var lines = Of<PlainText>();
        Assert.Contains(lines, line => line.Level == LogLevel.Debug && line.Text.StartsWith("LogDebug: the debug {0}, Args: ", StringComparison.Ordinal));
        var thrown = Assert.Single(lines, line => line.Level == LogLevel.Error);
        Assert.StartsWith("LogException: the exception, Args: ", thrown.Text, StringComparison.Ordinal);
        Assert.Same(error, thrown.Exception);
    }

    [Fact]
    public void With_logging_disabled_nothing_is_written() {
        var was = LoggerResources.IsLoggingEnabled;
        LoggerResources.IsLoggingEnabled = false;
        try {
            CentralLogger<Disabled>.LogDebug("not written");
            CentralLogger<Disabled>.LogError(new InvalidOperationException("x"), "not written");
        }
        finally {
            LoggerResources.IsLoggingEnabled = was;
        }

        Assert.Empty(Of<Disabled>());
    }

    private sealed record Line(string Category, LogLevel Level, string Text, Exception? Exception);

    private sealed class Recorder : ILoggerProvider {
        public ConcurrentQueue<Line> All { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(categoryName, All);

        public void Dispose() { }

        private sealed class Logger(string category, ConcurrentQueue<Line> lines) : ILogger {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                lines.Enqueue(new Line(category, logLevel, formatter(state, exception), exception));
        }
    }
}
