# PipeEx

[![.NET](https://github.com/timonkrebs/PipeEx/actions/workflows/dotnet.yml/badge.svg)](https://github.com/timonkrebs/PipeEx/actions/workflows/dotnet.yml)
[![NuGet](https://img.shields.io/nuget/dt/PipeEx.svg)](https://www.nuget.org/packages/PipeEx) 
[![NuGet](https://img.shields.io/nuget/vpre/PipeEx.svg)](https://www.nuget.org/packages/PipeEx)

PipeEx is a lightweight C# library that enables fluent, pipe-like function chaining. By leveraging the `I` (Infer) extension method, you can pass the result of one function directly into the next, resulting in cleaner and more maintainable code.

## Table of Contents

- [Features](#features)
- [Installation](#installation)
- [Usage](#usage)
  - [Synchronous Operations](#synchronous-operations)
  - [Asynchronous Operations](#asynchronous-operations)
  - [Conditional Expressions](#conditional-expressions)
  - [Result Chaining](#result-chaining)
  - [Structured Concurrency](#structured-concurrency)
- [Planned Features](#planned-features)
- [Contributing](#contributing)

## Features

- **Fluent Syntax:** Create readable chains of function calls.
- **Asynchronous Support:** Seamlessly chains both synchronous and asynchronous operations (`Task<T>`).
- **Conditional Expressions:** Express if / else if / else logic, conditional side effects and guards as fluent expressions, synchronously or asynchronously.
- **Result Chaining:** Railway oriented chaining of methods that can succeed or fail, without exceptions for control flow.
- **Structured Concurrency:** Run asynchronous steps concurrently with `Let` and flow a cancellation token along the pipe — and into each stage's job, so work already in flight can be cancelled, not just observed between stages.
- **Simplified Code:** Reduces nesting and complexity, making your code easier to maintain.
- **Lightweight:** No dependencies without compromising on expressiveness.

## Installation

`PipeEx.StructuredConcurrency` needs .NET 9 or later, the other packages need .NET 8 or later.

Install PipeEx via NuGet:

```bash
dotnet add package PipeEx
```

For Structured Concurrency support, install:

```bash
dotnet add package PipeEx.StructuredConcurrency
```

For Result Chaining support, install:

```bash
dotnet add package PipeEx.ResultChaining
```

For Conditional Expressions support, install:

```bash
dotnet add package PipeEx.ConditionalExpressions
```

## Usage

### Synchronous Operations

The core feature of PipeEx is the `I` extension method. It lets you pipe the output of one function as the input to the next:

```csharp
public int Calc(int x) => x.I(FuncY)
                           .I(x => x + 2);
```

You can also automatically destructure tuples:

```csharp
public int Calc(int x) => x.I(x => (x + 2, x + 4))
                           .I((x, y) => x + y);
```

### Asynchronous Operations

`PipeEx.StructuredConcurrency` extends the pipe to asynchronous operations (the base `PipeEx` package
is synchronous only). The library automatically handles awaiting tasks:

```csharp
// awaiting is handled automatically (requires PipeEx.StructuredConcurrency)
public Task<int> Calc(int x) => x.I(FuncXAsync)
                                 .I(x => x + 2)
                                 .I(FuncYAsync)
                                 .I(FuncY);
```

### Conditional Expressions

`PipeEx.ConditionalExpressions` turns conditional logic into fluent expressions.

`If()` with both branches produces a value directly. With a single branch it starts a lazily evaluated if / else if / else chain, which is extended with any number of `ElseIf()` branches and terminated with `Else()`, which produces the final value. The first matching branch wins, later predicates and transformations are not evaluated. Branches can be funcs, constant values or asynchronous:

```csharp
public int Calc(int x) => x.If(x => x <= 2, x => x + 2, x => x - 2);
public string Calc(int x) => x.If(x => x <= 2, "Woohoo", "Noooo");              // constant values
public Task<int> Calc(int x) => x.If(x => x <= 2, FuncXAsync).Else(x => x);     // async branch

public string Grade(int score) =>
    score.If(s => s >= 90, "A")
         .ElseIf(s => s >= 80, "B")
         .ElseIf(s => s >= 70, _ => "C")
         .Else("F");
```

`When()` conditionally executes a side effect and returns the source for further chaining. `Guard()` does the same but remembers whether the condition matched, so a chain of guards can be closed with an `Else()` that only runs when the previous condition was skipped:

```csharp
order.When(o => o.IsRush, o => logger.LogRush(o))
     .Guard(o => o.IsValid, o => Submit(o))
     .Else(o => Reject(o));
```

All of these compose with asynchronous pipes: every extension method also accepts a `Task<T>` source and asynchronous transformations or actions (`Func<T, Task>` / `Func<T, Task<TResult>>`), so conditionals can sit in the middle of an async chain:

```csharp
public Task<string> Categorize(int x) =>
    LoadAsync(x).If(v => v.IsCached, v => v, EnrichAsync)
                .If(v => v.Score >= 90, FetchPremiumLabelAsync)
                .ElseIf(v => v.Score >= 50, "standard")
                .Else("basic");
```

If a function returns a `ValueTask`, add `.AsTask()`, as in `o => channel.Writer.WriteAsync(o).AsTask()`. Without it,
the pipe can continue before the function has finished.

### Result Chaining

`PipeEx.ResultChaining` brings fluent, railway oriented method chaining (inspired by [OneOf.Chaining](https://github.com/andrewjpoole/OneOf.Chaining)) without any dependencies. Methods that can succeed or fail simply return a `Result<TSuccess, TFailure>` (or a `Task` of it) and can then be chained. A failure short-circuits the rest of the chain.

Turn this:

```csharp
public async Task<Result<WeatherReport, Failure>> Handle(string region, DateTime date)
{
    var isValidRequest = await regionValidator.Validate(region);
    if (!isValidRequest)
        return new UnsupportedRegionFailure();

    var dateCheckPassed = await dateChecker.CheckDate(date);
    if (!dateCheckPassed)
        return new InvalidRequestFailure();

    var report = WeatherReport.Create(region, date);
    var cacheResult = await cache.TryPopulate(report);
    if (cacheResult.PopulatedFromCache)
        return cacheResult;

    return await weatherForecastGenerator.Generate(cacheResult);
}
```

into this:

```csharp
public async Task<Result<WeatherReport, Failure>> Handle(string region, DateTime date) =>
    await WeatherReport.Create(region, date)
        .ToSuccess<WeatherReport, Failure>()
        .Then(regionValidator.ValidateRegion)
        .Then(dateChecker.CheckDate)
        .Then(cache.TryPopulate)
        .IfThen(report => report.PopulatedFromCache is false,
            weatherForecastGenerator.Generate);
```

The package includes:

- `Then()` which enables fluent chaining of any method that returns a `Result<TSuccess, TFailure>` or a `Task<Result<TSuccess, TFailure>>`. Synchronous and asynchronous jobs can be mixed freely.
- An overload of `Then()` which takes an `onFailure` func, useful for tidying up previous work. It can also mutate the failure result (but not turn it into a success).
- `IfThen()` which takes a condition func; the next job is only invoked when it returns true.
- `ThenForEach()` which invokes a job once per item produced from the current success value, breaking on the first failure.
- `ToResult()` which converts the success value at the end of a chain into a new type.
- `ThenWaitForAll()` and `ThenWaitForFirst()` which execute jobs in parallel, with an optional result merging strategy.
- Versions of all extension methods with cancellation support (`CancellationToken` is checked between links and passed into each job; `ThenWaitForFirst` signals cancellation to the remaining jobs once the first one completes).

```csharp
var result = await report.ToSuccess<WeatherReport, Failure>()
    .Then(ValidateRegion)
    .ThenWaitForAll(FetchTemperature, FetchWind, FetchHumidity)
    .Then(PersistReport, onFailure: (report, failure) => Cleanup(report, failure))
    .ToResult(report => new WeatherReportResponse(report));
```

### Structured Concurrency

`PipeEx.StructuredConcurrency` extends the `I` pipe so asynchronous steps flow through a
`StructuredTask<T>` that carries a `CancellationTokenSource` along the chain. Awaiting the chain
works just like awaiting a `Task<T>`:

```csharp
// awaiting is handled automatically, just like the core async pipe
public Task<int> Calc(int x) => x.I(FuncXAsync)
                                 .I(x => x + 2)
                                 .I(FuncYAsync);
```

Every stage waits for the one before it, even if it ignores its value. A plain `Task` or `ValueTask` is awaited
too, whether a function returns it or the pipe starts with it, so its failure is not lost:

```csharp
SaveAsync(x).I(_ => NotifyAsync());   // waits for SaveAsync first
```

Only a `ValueTask<T>` is passed on as it is. Add `.AsTask()` to it.

If the source is a `Task<T>` and `PipeEx` is imported too, a function that fits both the task and its result,
such as `_ => NotifyAsync()` or `v => v.Let(…)`, is an ambiguous call for C#. Give the parameter its type there:

```csharp
LoadAsync(id).I((int _) => NotifyAsync());   // waits for LoadAsync first
```

Keep the `StructuredTask<T>` instead of awaiting it immediately and you can cancel the whole
pipeline from the outside through its `CancellationTokenSource`:

```csharp
StructuredTask<int> task = x.I(FuncXAsync).I(FuncYAsync);
task.CancellationTokenSource.Cancel();   // observed between pipeline stages
```

By default the carried token is only *observed between stages* and at the end of the pipe: a stage that is
already running is awaited to completion before the pipe ends as cancelled. To let a running stage stop
the moment cancellation is requested, take a `CancellationToken` as the stage's last parameter and pass it
into the asynchronous work — PipeEx flows the pipe's own token in for you, so cancelling the chain
interrupts whichever stage is in flight:

```csharp
StructuredTask<int> task = x.I((v, ct) => FetchAsync(v, ct))     // ct is the pipe's token
                            .I((v, ct) => ProcessAsync(v, ct));
task.CancellationTokenSource.Cancel();   // interrupts the running stage, not just between stages
```

The same `(…, CancellationToken)` shape works on the tuple-destructuring overloads and on `Let`, so a
concurrently running `Let` observes the token and is interrupted too:

```csharp
x.Let((v, ct) => LoadAAsync(v, ct))      // started immediately, observes the token while running
 .Let((v, ct) => LoadBAsync(v, ct))
 .I((source, a, b) => source + a + b);
```

If a stage fits both with and without the token, PipeEx uses it without: `x.I(FetchAsync)` calls
`FetchAsync(v)` even when a `FetchAsync(v, ct)` exists too. Write `(v, ct) => FetchAsync(v, ct)` to pass
the token on. Likewise, `(a, b) => …` on a two-element tuple means its two elements, unless `b` is used
as a token. Right after a `Let`, it means the whole tuple and the value of the `Let`.

Cancelling a pipe also cancels the pipes that its stages have returned. If several pipes need the same result,
share it as a `Task<T>`. Otherwise, cancelling one of them cancels it for all.

#### Concurrent async-let with `Let`

`Let` starts an additional asynchronous computation that runs concurrently with the source (inspired by
Swift's `async let`). The next stage takes its value as a further parameter:

```csharp
public Task<int> Combine(int x) =>
    x.Let(() => LoadAAsync(x))    // started immediately, runs concurrently
     .Let(() => LoadBAsync(x))    // also started immediately
     .I((source, a, b) => source + a + b);
```

That stage starts once the source and all values are there. The first failure ends the pipe, and any later
one is still observed in the background (so nothing surfaces as an unobserved task exception). A stage takes
all values or none, so use a discard for one that it does not need:

```csharp
x.Let(() => LoadAAsync(x))
 .Let(() => LoadBAsync(x))
 .I((source, _, b) => source + b);   // LoadAAsync's result is awaited but not used here
```

The source can also be a `Task<T>` or a pipe. A function without parameters starts right away, one with a
parameter once the result is there:

```csharp
LoadOrderAsync(id)
    .Let(() => LoadRatesAsync())                         // runs alongside LoadOrderAsync
    .Let(order => LoadCustomerAsync(order.CustomerId))   // starts with the loaded order
    .I((order, rates, customer) => CreateInvoice(order, rates, customer));
```

Only the stage right after the `Let` can take its value. A pipe can have at most two of them at a time, so a
third `Let` before that stage is a compile error.

A pipe also waits for a value that no stage takes. The stages after the `Let` run alongside it, but the pipe
ends only when the value is there, and fails if it fails. If a stage fails first, the pipe ends right away.

```csharp
x.Let(() => LoadAAsync(x))   // runs alongside FuncXAsync
 .I(FuncXAsync);             // the pipe ends when both have finished
```

> This package is pre-release. A chain holds a `CancellationTokenSource`; dispose the final
> `StructuredTask<T>` (for example with `using`) when you need deterministic cleanup. Await it first: a
> pipe that is disposed while it is still running goes on to its end, but can no longer be cancelled.
>
> If you create a pipe with a token from outside, `new StructuredTask<T>(task, token)`, always dispose the
> final pipe. Otherwise a part of it stays in memory for as long as the source of that token lives. If a
> stage returns such a pipe, it is disposed together with the pipe around it.

## Planned Features

- **Resource Management:** Enhanced handling for resources that are not thread-safe (like EF Core DbContext or WPF UI updates).

## Contributing

Contributions are welcome! If you would like to submit improvements, please fork the repository and open a pull request. For major changes, please open an issue first to discuss what you would like to change.
