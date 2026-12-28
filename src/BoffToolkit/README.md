# Boff.Toolkit
A powerful toolkit for caching, pooling, configuration, and scheduling tasks.

## Features
- **Caching**: Efficient in-memory caching solutions.
- **Pooling**: Object pooling for performance optimization.
- **Scheduling**: Advanced periodic task scheduling.
- **JSON validation**: `SchemaValidator` checks JSON text, objects and types against a JSON Schema.
- **Logging**: `CentralLogger<T>` writes into one logger factory for the process, `LoggerResources.LoggerFactory`.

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
`CentralLogger<T>` writes only while `LoggerResources.IsLoggingEnabled` is true, into the factory of `LoggerResources`.
Since 1.10.0 that factory has no minimum level of its own: a line of every level, from Trace, reaches a provider added
to it with `LoggerResources.LoggerFactory.AddProvider(...)`, which chooses what it writes. Its console writes from
`LoggerResources.ConsoleMinimumLevel`, Information, as before. Every level has an overload that attaches an exception
as the logger's exception argument (`LogDebug(exception, message)`, and so on); the text of a line is the one of 1.9.0.

## Installation
Install via NuGet:
```sh
dotnet add package Boff.Toolkit --version 1.10.0
```

## Support and Contact
For questions, support, or commercial extensions:
- Email: [nicola.boffoli@uniba.it](nicola.boffoli@uniba.it)

If you need tailored features or want to use this package in a commercial product, feel free to reach out!