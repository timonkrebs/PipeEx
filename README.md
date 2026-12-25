# PipeEx

[![.NET](https://github.com/timonkrebs/PipeEx/actions/workflows/dotnet.yml/badge.svg)](https://github.com/timonkrebs/PipeEx/actions/workflows/dotnet.yml)
[![NuGet](https://img.shields.io/nuget/dt/PipeEx.svg)](https://www.nuget.org/packages/PipeEx)
[![NuGet](https://img.shields.io/nuget/vpre/PipeEx.svg)](https://www.nuget.org/packages/PipeEx)

PipeEx passes the result of one function directly into the next one. The code reads in the order in which it runs,
without nested calls, temporary variables or `await`:

```csharp
using PipeEx;
using PipeEx.StructuredConcurrency;

public Task<string> Greet(int id) => id.I(LoadUserAsync)
                                       .I(user => user.Name)
                                       .I(name => $"Hello {name}!");
```

## Packages

| Package | What it adds | Needs at least |
| --- | --- | --- |
| `PipeEx` | [`I`](#synchronous-pipes) for synchronous functions | .NET 8 |
| `PipeEx.StructuredConcurrency` | [`I`](#asynchronous-pipes) for asynchronous functions, [`Let`](#concurrent-steps-with-let) to run them at the same time, and [cancellation](#cancellation) | .NET 9 |
| `PipeEx.ConditionalExpressions` | [`If`, `When` and `Guard`](#conditional-expressions) | .NET 8 |
| `PipeEx.ResultChaining` | [`Result` and `Then`](#result-chaining) for functions that can fail, without exceptions | .NET 8 |

Install the ones that you need, for example with `dotnet add package PipeEx`. They have no dependencies, not even on
each other. Each one has a namespace with the same name.

The version is still 0.x, so the API can change. The [releases](https://github.com/timonkrebs/PipeEx/releases) say what
is new.

## Synchronous pipes

`I` (for *infer*) passes a value on to a function. A tuple with 2 to 13 elements becomes separate arguments:

```csharp
public int Calc(int x) => x.I(FuncY)
                           .I(y => (y + 2, y + 4))
                           .I((a, b) => a + b);
```

## Asynchronous pipes

With `PipeEx.StructuredConcurrency`, the functions can also be asynchronous. Every stage waits for the one before it,
even if it ignores its result. A pipe can start with a value or with a task, and you can await or return it like a
`Task<T>`:

```csharp
public Task Ship(Order order) => SaveAsync(order)                      // a Task without a result
                                    .I(_ => LoadAddressAsync(order))   // waits for SaveAsync first
                                    .I(address => new Label(order.Id, address))
                                    .I(PrintAsync);
```

- A function can return a `Task` or a `ValueTask`, with or without a result, or another pipe. The stage only ends when
  that has ended, and fails if it fails.
- Install and import `PipeEx` too. Its `I` starts the pipes that begin with a value and a synchronous function.
- A pipe is a `StructuredTask<T>`. `pipe.AsTask()` returns a `Task<T>` where one is needed, for example for
  `Task.WhenAll`, for `WaitAsync`, or as the result of an ASP.NET Core minimal API.

### Concurrent steps with `Let`

`Let` starts a function that runs alongside the pipe, like `async let` in Swift. The next stage waits for its result and
gets it as a further parameter:

```csharp
public Task<Invoice> Bill(int id) =>
    LoadOrderAsync(id)
        .Let(() => LoadRatesAsync())                         // starts right away, alongside LoadOrderAsync
        .Let(order => LoadCustomerAsync(order.CustomerId))   // starts once the order is there
        .I((order, rates, customer) => CreateInvoice(order, rates, customer));
```

Only the next stage can take these values. It takes all of them or none, so use a discard for one that it does not need:
`(order, _, customer) => …`. A pipe can have two of them at a time, and a third `Let` before the next stage is a compile
error.

### The end of a pipe

A pipe ends when nothing in it is running any more, also after a failure: it waits for every value of a `Let`, even if no
stage takes it, and for every pipe that a function has returned. So nothing uses your resources after its end. If several
parts fail, the pipe fails with the first failure in the order of the chain.

A failure does not stop the parts that are still running. To stop them, cancel the pipe. To stop waiting for them, use
`pipe.AsTask().WaitAsync(timeout)`.

### Cancellation

```csharp
StructuredTask<int> pipe = x.I((v, ct) => FetchAsync(v, ct))     // ct is the token of the pipe
                            .I((v, ct) => ProcessAsync(v, ct));
pipe.CancellationTokenSource.Cancel();                           // interrupts the running stage
```

A function gets the token as its last parameter, also after a tuple and in `Let`. It has to return a `Task<T>`. A function
that does not take the token is not interrupted: the pipe waits for it, and then ends as cancelled.

To use a token that you already have, start the pipe with it:

```csharp
public Task<int> Handle(int id, CancellationToken ct) =>
    new StructuredTask<int>(LoadAsync(id), ct).I((v, ct) => FetchAsync(v, ct));
```

- `x.I(FetchAsync)` calls `FetchAsync(v)`, even if there is a `FetchAsync(v, ct)`, too. To pass on the token, write
  `(v, ct) => FetchAsync(v, ct)`.
- After a pair, `(a, b) => …` means its two elements, unless `b` is used as a token. Right after a `Let`, it means the
  whole pair and the value of the `Let`.
- Cancelling a pipe also cancels the pipes that its functions have returned and that are still running. If several pipes
  need the same result, share it as a `Task<T>`. Otherwise, cancelling one of them cancels it for all.

### Threads and resources

The functions of a pipe run where the code after an `await` would run, for example on the UI thread. So they can change
the UI:

```csharp
public Task ShowUser(int id) => LoadUserAsync(id).I(user => nameLabel.Text = user.Name);
```

The stages run one after the other. So they can share a resource that is not thread-safe, such as an EF Core
`DbContext`. Only a `Let` runs at the same time as other parts of the pipe, so it needs a `DbContext` of its own.

- Do not block the UI thread with `.Wait()` or `.Result` on a pipe. As with every `async` method, the pipe would wait for
  this thread, and the thread for the pipe.
- A pipe does not dispose the values that it passes on. Open and close a resource, such as a file, inside one stage.

## Conditional expressions

`If` with two branches returns the result. With one branch it starts a chain, which `ElseIf` continues and `Else` ends.
The first branch whose condition holds wins, and nothing after it runs. A branch is a value or a function, which can be
asynchronous:

```csharp
public int Calc(int x) => x.If(x => x <= 2, x => x + 2, x => x - 2);

public string Grade(int score) =>
    score.If(s => s >= 90, "A")
         .ElseIf(s => s >= 80, "B")
         .Else(s => $"F ({s})");
```

`When` runs an action if a condition holds, and returns the source. `Guard` does the same, but `Else` can follow, for the
case that the condition does not hold. In a chain of guards, the first condition that does not hold skips the rest:

```csharp
order.When(o => o.IsRush, o => logger.LogRush(o))
     .Guard(o => o.IsValid, o => Submit(o))
     .Else(o => Reject(o));
```

All of them also accept a `Task<T>` and wait for it:

```csharp
public Task<string> Categorize(int id) =>
    LoadItemAsync(id).If(item => item.IsCached, item => item, EnrichAsync)
                     .If(item => item.Score >= 90, FetchPremiumLabelAsync)
                     .ElseIf(item => item.Score >= 50, "standard")
                     .Else("basic");
```

- In an [asynchronous pipe](#asynchronous-pipes), use them inside a stage: `id.I(LoadItemAsync).I(item => item.When(…))`.
- To wait for a `ValueTask<T>` before them, add `.AsTask()` to it.
- C# 12, the default for .NET 8, needs help after a task: write `(Item? item) => item is null` for a condition that fits
  the task as well as its result, and add `.AsTask()` to a `ValueTask<T>` that a function of `If` returns.

## Result chaining

A function that can fail returns a `Result<TSuccess, TFailure>`, or a task of it. It can simply return the success or the
failure:

```csharp
Result<Order, Failure> Check(Order order) => order.Lines.Count > 0 ? order : new EmptyOrder();
```

`Then` chains such functions. A failure skips the rest of the chain. An exception is not a failure: it ends the chain as
usual.

```csharp
public Task<string> Process(int id) =>
    LoadOrderAsync(id).ToSuccess<Order, Failure>()
        .Then(Check)
        .IfThen(order => order.IsUrgent, BookCourierAsync)
        .Then(SaveAsync, onFailure: CancelCourierAsync)
        .Match(order => $"Order {order.Id} is on its way.", failure => failure.Reason);
```

| Method | What it does |
| --- | --- |
| `Then(job)` | Runs a job with the success value. The success of the job can have another type. |
| `Then(job, onFailure)` | If the job fails, `onFailure` can tidy up. It gets the value from before the job and the failure, and returns the failure to go on with. |
| `IfThen(condition, job)` | Runs the job only if the condition holds for the value. |
| `ThenForEach(getItems, job)` | Runs the job for one item after the other, until it fails. |
| `ThenWaitForAll(jobs)` | Runs asynchronous jobs at the same time. Goes on with the value from before them, or with the first failure in the order of the jobs. To use their results, pass a function that merges them before the jobs: `(order, results) => …`. |
| `ThenWaitForFirst(jobs)` | Runs asynchronous jobs at the same time. Goes on with the result of the one that ends first, even if it is a failure. |
| `ToResult(convert)` | Converts the success value to another type. |
| `Match(onSuccess, onFailure)` | Ends the chain: calls the function that fits, and returns its result. |

- All of them work after a `Result` and after a task of it, and synchronous and asynchronous jobs can be mixed. Only
  `onFailure` has to be asynchronous if its job is, and synchronous if it is not.
- For jobs that take a `CancellationToken`, pass it after them: `.Then(SaveAsync, ct)`. It is checked before each job.
  `ThenWaitForFirst` also uses it to cancel the jobs that are still running. With parallel jobs it comes first:
  `.ThenWaitForFirst(ct, true, BookCourierAsync, BookPostAsync)`.
- C# does not convert a value of an interface type to a `Result`. Write `.ToSuccess<TSuccess, TFailure>()` or
  `.ToFailure<TSuccess, TFailure>()` there.
- In an [asynchronous pipe](#asynchronous-pipes), continue the chain inside a stage: `.I(result => result.Then(SaveAsync))`.

`PipeEx.ResultChaining` is based on [OneOf.Chaining](https://github.com/andrewjpoole/OneOf.Chaining) by Andrew Poole and
Alex Steele.

## Contributing

Contributions are welcome! Fork the repository and open a pull request. For major changes, please open an issue first to
discuss what you would like to change.

The code needs the .NET 10 SDK. `dotnet test` runs the tests, and `dotnet pack` compares the public API with the last
release.
