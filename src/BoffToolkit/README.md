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
Since 3.0.0 a job scheduler keeps to its times and to its rule:

- the schedulers of a process run side by side (before, only the first scheduler started ever ran);
- the first run: for a period (`CreateTimeSpanPeriodRule`), at the start time (`SetStartTime`), or at once when the start
  time has passed; for a daily, weekly, monthly or annual rule, at the rule's first occurrence at or after the later of
  the start time and the moment of `Start()`, a day, a week, a month or a year after a passed one and never a whole
  interval later, because the interval counts from the first run (before, the start time was ignored: a period ran one period after
  `Start()`, a calendar rule at its first occurrence after `Start()`);
- each next run at the rule's next occurrence after the scheduled moment of the run before, not after the clock, so a
  period does not drift; occurrences missed while the machine slept or was busy make one run;
- the end time (`SetEnd`): no run scheduled after it, a run due at it still comes, and there the scheduler stops by
  itself and `IsRunning()` says `false` (before, the end time was ignored);
- no overlap: a run does not start while the callback of the run before still runs; it is skipped, and the next run comes
  at the rule's next occurrence;
- no callback after a stop: a wait that ends after `Stop()` starts no callback; `Stop()` cancels the background task,
  which ends without an exception; `Dispose()` also waits for it to end, and called from several threads at once stops
  the scheduler once, without an exception; a scheduler stopped can be started again, and runs again;
- an annual rule on 29 February runs on 28 February in a year without it (before, it threw); a day its month never has
  (30 February, 31 April) is refused when the rule is made;
- an HTTP callback (`HttpCallFactory`) is awaited, and holds no thread while it waits for the answer.

## Console
Since 3.0.0 nothing in the package writes to the console: the `BOFF_JSON_VALIDATOR_VERBOSE` switch of
`SchemaValidator` is gone, and an HTTP call no longer prints the answer it reads (one it cannot read still throws
`InvalidOperationException` with the `JsonReaderException` inside). Inside the package, the configuration manager gives
its configuration as indented JSON (`ToJson()`) instead of printing it.

## Installation
Install via NuGet:
```sh
dotnet add package Boff.Toolkit --version 3.0.0
```

## Support and Contact
For questions, support, or commercial extensions:
- Email: [nicola.boffoli@uniba.it](nicola.boffoli@uniba.it)

If you need tailored features or want to use this package in a commercial product, feel free to reach out!