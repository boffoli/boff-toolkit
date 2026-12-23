# Boff.Toolkit
A powerful toolkit for caching, pooling, configuration, and scheduling tasks.

## Features
- **Caching**: Efficient in-memory caching solutions.
- **Pooling**: Object pooling for performance optimization.
- **Scheduling**: Advanced periodic task scheduling.
- **JSON validation**: `SchemaValidator` checks JSON text, objects and types against a JSON Schema.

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

## Installation
Install via NuGet:
```sh
dotnet add package Boff.Toolkit --version 1.9.0
```

## Support and Contact
For questions, support, or commercial extensions:
- Email: [nicola.boffoli@uniba.it](nicola.boffoli@uniba.it)

If you need tailored features or want to use this package in a commercial product, feel free to reach out!