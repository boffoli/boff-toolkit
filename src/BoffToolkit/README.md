# Boff.Toolkit
A powerful toolkit for caching, pooling, configuration, and scheduling tasks.

## Features
- **Caching**: Efficient in-memory caching solutions.
- **Pooling**: Object pooling for performance optimization.
- **Scheduling**: Advanced periodic task scheduling.
- **JSON validation**: `SchemaValidator` checks JSON text, objects and types against a JSON Schema.
- **Logging**: none of its own since 2.0.0; the pools and the scheduler write to an optional `ILogger` you give them.
  Since 3.0.0 nothing in the package writes to the console either.

## JSON validation and licences
Since 1.9.0 `SchemaValidator` runs on [JsonSchema.Net](https://github.com/json-everything/json-everything) (MIT), held
below 9.0.0, because the binaries of 9.x carry a maintenance-fee EULA. It replaced Newtonsoft.Json.Schema (AGPL-3.0 or
commercial), which allowed 1000 validations an hour in a process without a licence. The public members did not change. The verdicts
are those of 1.8.x on a corpus of about 3,400 cases, RedCrab's schemas and documents and engine edges, with five known
differences on edges RedCrab does not use (`SchemaValidatorCorpusTests`). The error messages are JsonSchema.Net's, in the
form `#/Path: keyword: message`.

The direct and indirect dependencies are MIT (JsonSchema.Net, JsonPointer.Net, Json.More.Net, Humanizer.Core,
Newtonsoft.Json, AutoFixture, Fare, Microsoft.Extensions.*), except NETStandard.Library 1.6.1 and the System.* 4.3.0
packages that Fare brings, which are under the free MICROSOFT .NET LIBRARY licence. None is AGPL or asks a fee.

## Logging
Since 2.0.0 Boff.Toolkit has no logging of its own: `BoffToolkit.Logging` (`CentralLogger<T>`, `LoggerResources`) and
`BoffToolkit.Exceptions.ExceptionLogger` are gone, and the package references only
`Microsoft.Extensions.Logging.Abstractions`, no provider. The pools and the job scheduler take an optional `ILogger`
from whoever makes them and write their lines to it; without one they write to `NullLogger.Instance`, that is nowhere.
An exception goes to the logger as its exception argument, never copied into the text of the line. Nothing is static:
each pool and each scheduler has the logger it was given. The routine lines of a pool (an instance created, activated, validated,
returned, disposed) and the scheduler's "Callback executed successfully." are written at Debug; failures at Warning or Error.

```csharp
ILogger logger = loggerFactory.CreateLogger("Pools");

var pool = new PoolManager<string, Connection>(
    key => new Connection(key), maxInstancesPerKey: 4,
    cleanupInterval: TimeSpan.FromMinutes(1), maxIdleTime: TimeSpan.FromMinutes(5),
    logger);                                   // optional, the last argument

// A helper of a poolable: PoolHelperBase<TPoolable>(TPoolable poolable, ILogger? logger = null)
sealed class ConnectionHelper(Connection connection, ILogger logger)
    : PoolHelperBase<Connection>(connection, logger) { /* ... */ }

var scheduler = JobSchedulerBuilderTimeSpan
    .SetStartTime(DateTime.Now)
    .SetNoEnd()
    .SetPeriod(PeriodRuleFactory.CreateTimeSpanPeriodRule(TimeSpan.FromMinutes(1)))
    .SetCallback(() => Work())
    .SkipRegistry()
    .WithLogger(logger)                        // optional
    .Build();
```

## Scheduling
Since 3.0.0 a job scheduler keeps to its times, and the schedulers of a process run side by side (before, the runner's
gate was static, and only the first scheduler started ever ran):

- the first run comes at the start time (`SetStartTime`), or at once when the start time has passed; each next run at the
  period rule's next occurrence after the run before;
- no run comes after the end time (`SetEnd`): there the scheduler stops by itself, and `IsRunning()` says `false`;
- `Stop()` cancels the background task, which ends without an exception; `Dispose()` also waits for it to end; a
  scheduler stopped can be started again, and runs again.

## Console
Since 3.0.0 nothing in the package writes to the console: the `BOFF_JSON_VALIDATOR_VERBOSE` mode of `SchemaValidator`
is gone, an HTTP call no longer prints the answer it reads (one it cannot read still throws `InvalidOperationException`
with the `JsonReaderException` inside), and the configuration manager gives its configuration as indented JSON with
`ToJson()` instead of printing it with `PrintConfigAsJson()`.

## Installation
Install via NuGet:
```sh
dotnet add package Boff.Toolkit --version 3.0.0
```

## Support and Contact
For questions, support, or commercial extensions:
- Email: [nicola.boffoli@uniba.it](nicola.boffoli@uniba.it)

If you need tailored features or want to use this package in a commercial product, feel free to reach out!