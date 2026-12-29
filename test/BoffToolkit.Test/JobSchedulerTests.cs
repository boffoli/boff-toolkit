using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using BoffToolkit.Scheduling;
using BoffToolkit.Scheduling.HttpCalls;
using BoffToolkit.Scheduling.PeriodRules;
using BoffToolkit.Scheduling.Factories;

namespace BoffToolkit.Test {
    /// <summary>
    /// The scheduler invokes each kind of callback. Every case waits for the callback's own signal (the completed event,
    /// or the request a loopback server receives) with a generous timeout, never for a fixed time: a case passes as soon
    /// as the callback has run, and fails only if it never runs within <see cref="Generous"/>.
    /// </summary>
    public class JobSchedulerTests {
        /// <summary>How long a case waits for the callback before it fails; it returns as soon as the callback has run.</summary>
        private static readonly TimeSpan Generous = TimeSpan.FromSeconds(30);

        /// <summary>The period of the cases: short, so that a case lasts a fraction of a second.</summary>
        private static readonly TimeSpan Period = TimeSpan.FromMilliseconds(100);

        [Fact]
        public async Task JobScheduler_Should_Invoke_DateTimeAsync() {
            // Arrange
            var wasCallbackInvoked = false;
            var completed = Signal();
            var periodRule = PeriodRuleFactory.CreateTimeSpanPeriodRule(TimeSpan.FromSeconds(3));

            using IJobScheduler<ITimeSpanPeriodRule> scheduler = JobSchedulerBuilderTimeSpan
                .SetStartTime(DateTime.Now)
                .SetEnd(DateTime.Now + TimeSpan.FromMinutes(1))
                .SetPeriod(periodRule)
                .SetCallback(() => wasCallbackInvoked = true)
                .AddToRegistry("1")
                .SetCallbackCompleted((sender, args) => {
                    PrintSchedulersState();
                    completed.TrySetResult(args.Result);
                })
                .Build();

            // Act
            scheduler.Start();
            await WaitForAsync(completed, "the callback of a scheduler with an end time");

            // Assert
            Assert.True(wasCallbackInvoked, "The callback should have been invoked.");
        }

        [Fact]
        public async Task JobScheduler_Should_Invoke_Action_Callback() {
            // Arrange
            var wasCallbackInvoked = false;
            var completed = Signal();
            var periodRule = PeriodRuleFactory.CreateTimeSpanPeriodRule(Period);

            using var scheduler = JobSchedulerBuilder<ITimeSpanPeriodRule>
                .SetStartTime(DateTime.Now.AddSeconds(1))
                .SetNoEnd()
                .SetPeriod(periodRule)
                .SetCallback(() => { wasCallbackInvoked = true; }) // a statement, so the Action overload (an expression would be a Func<bool>)
                .AddToRegistry("sched1")
                .SetCallbackCompleted((sender, args) => {
                    Console.WriteLine($"{DateTime.Now}: Callback Completed: " + args.Result);
                    completed.TrySetResult(args.Result);
                })
                .Build();

            // Act
            scheduler.Start();
            var result = await WaitForAsync(completed, "the action");

            // Assert
            Assert.True(wasCallbackInvoked, "The callback should have been invoked.");
            Assert.Null(result);
        }

        [Fact]
        public async Task JobScheduler_Should_Invoke_ActionWithParam_Callback() {
            // Arrange
            var param = "test";
            var receivedParam = string.Empty;
            var completed = Signal();
            var periodRule = PeriodRuleFactory.CreateTimeSpanPeriodRule(Period);

            using var scheduler = JobSchedulerBuilder
                .SetStartTime(DateTime.Now.AddSeconds(1))
                .SetNoEnd()
                .SetPeriod(periodRule)
                .SetCallback<string>((p) => receivedParam = p, param)
                .AddToRegistry("sched1")
                .SetCallbackCompleted((sender, args) => {
                    Console.WriteLine($"{DateTime.Now}: Callback Completed with Param: " + args.Result);
                    completed.TrySetResult(args.Result);
                })
                .Build();

            // Act
            scheduler.Start();
            PrintSchedulersState();
            var result = await WaitForAsync(completed, "the action with a parameter");

            // Assert
            Assert.Equal(param, receivedParam);
            Assert.Null(result);
        }

        [Fact]
        public async Task JobScheduler_Should_Invoke_Func_Callback() {
            // Arrange
            var result = 0;
            var completed = Signal();
            var periodRule = PeriodRuleFactory.CreateTimeSpanPeriodRule(Period);

            using var scheduler = JobSchedulerBuilder<ITimeSpanPeriodRule>
                .SetStartTime(DateTime.Now.AddSeconds(1))
                .SetNoEnd()
                .SetPeriod(periodRule)
                .SetCallback(() => result = 42)
                .AddToRegistry("sched1")
                .SetCallbackCompleted((sender, args) => {
                    Console.WriteLine($"{DateTime.Now}: Callback Completed with Result: " + args.Result);
                    completed.TrySetResult(args.Result);
                })
                .Build();

            // Act
            scheduler.Start();
            PrintSchedulersState();
            var completedWith = await WaitForAsync(completed, "the function");

            // Assert
            Assert.Equal(42, result);
            Assert.Equal(42, completedWith);
        }

        [Fact]
        public async Task JobScheduler_Should_Invoke_FuncWithParam_Callback() {
            // Arrange
            var param = 10;
            var result = 0;
            var completed = Signal();
            var periodRule = PeriodRuleFactory.CreateTimeSpanPeriodRule(Period);

            using var scheduler = JobSchedulerBuilder<ITimeSpanPeriodRule>
                .SetStartTime(DateTime.Now.AddSeconds(1))
                .SetNoEnd()
                .SetPeriod(periodRule)
                .SetCallback<int, int>((p) => result = p * 2, param)
                .AddToRegistry("sched1")
                .SetCallbackCompleted((sender, args) => {
                    Console.WriteLine($"{DateTime.Now}: Callback Completed with Result: " + args.Result);
                    completed.TrySetResult(args.Result);
                })
                .Build();

            // Act
            scheduler.Start();
            PrintSchedulersState();
            var completedWith = await WaitForAsync(completed, "the function with a parameter");

            // Assert
            Assert.Equal(20, result);
            Assert.Equal(20, completedWith);
        }

        [Fact]
        public async Task JobScheduler_Should_Invoke_TaskFunc_CallbackAsync() {
            // Arrange
            var result = 0;
            var completed = Signal();
            var periodRule = PeriodRuleFactory.CreateTimeSpanPeriodRule(Period);

            using var scheduler = JobSchedulerBuilder<ITimeSpanPeriodRule>
                .SetStartTime(DateTime.Now.AddSeconds(1))
                .SetNoEnd()
                .SetPeriod(periodRule)
                .SetCallback(async () => {
                    await Task.Delay(500);
                    result = 42;
                    return result;
                })
                .AddToRegistry("sched1")
                .SetCallbackCompleted((sender, args) => {
                    Console.WriteLine($"{DateTime.Now}: Async Callback Completed with Result: " + args.Result);
                    completed.TrySetResult(args.Result);
                })
                .Build();

            // Act
            scheduler.Start();
            PrintSchedulersState();
            var completedWith = await WaitForAsync(completed, "the asynchronous function");

            // Assert: the completed event comes after the awaited task, with its result.
            Assert.Equal(42, result);
            Assert.Equal(42, completedWith);
        }

        [Fact]
        public async Task JobScheduler_Should_Invoke_TaskFuncWithParam_CallbackAsync() {
            // Arrange
            var param = 10;
            var result = 0;
            var completed = Signal();
            var periodRule = PeriodRuleFactory.CreateTimeSpanPeriodRule(Period);

            using var scheduler = JobSchedulerBuilder<ITimeSpanPeriodRule>
                .SetStartTime(DateTime.Now.AddSeconds(1))
                .SetNoEnd()
                .SetPeriod(periodRule)
                .SetCallback(async (p) => {
                    await Task.Delay(500);
                    return result = p * 2;
                }, param)
                .AddToRegistry("sched1", true)
                .SetCallbackCompleted((sender, args) => {
                    Console.WriteLine($"{DateTime.Now}: Async Callback with Param Completed with Result: " + args.Result);
                    completed.TrySetResult(args.Result);
                })
                .Build();

            // Act
            scheduler.Start();
            PrintSchedulersState();
            var completedWith = await WaitForAsync(completed, "the asynchronous function with a parameter");

            // Assert
            Assert.Equal(20, result);
            Assert.Equal(20, completedWith);
        }

        [Fact]
        public async Task JobScheduler_Should_Invoke_ISchedulable_Callback() {
            // Arrange
            var schedulable = new SchedulableStub();
            var expectedResult = 42;
            var completed = Signal();
            var periodRule = PeriodRuleFactory.CreateTimeSpanPeriodRule(Period);

            using var scheduler = JobSchedulerBuilder<ITimeSpanPeriodRule>
                .SetStartTime(DateTime.Now.AddSeconds(1))
                .SetNoEnd()
                .SetPeriod(periodRule)
                .SetCallback(schedulable)
                .AddToRegistry("sched1", true)
                .SetCallbackCompleted((sender, args) => {
                    Console.WriteLine($"{DateTime.Now}: ISchedulable Callback Completed with Result: " + args.Result);
                    completed.TrySetResult(args.Result);
                })
                .Build();

            // Act
            scheduler.Start();
            PrintSchedulersState();
            var completedWith = await WaitForAsync(completed, "the schedulable");

            // Assert
            Assert.Equal(expectedResult, schedulable.Result);
            Assert.Equal(expectedResult, completedWith);
        }

        /// <summary>
        /// Two schedulers of the same process run at the same time: each one invokes its own callback while the other is
        /// running. Before this was fixed the runner's gate was static, so the second scheduler's runner returned at once and its
        /// callback never ran, while <see cref="IJobScheduler.IsRunning"/> still said it was running.
        /// </summary>
        [Fact]
        public async Task Two_schedulers_run_at_the_same_time() {
            // Arrange
            var first = Signal();
            var second = Signal();
            using var one = Started(first);
            using var other = Started(second);

            // Act and assert: neither is stopped while the other is awaited.
            await WaitForAsync(first, "the first of two schedulers running together");
            await WaitForAsync(second, "the second of two schedulers running together");
            Assert.True(one.IsRunning());
            Assert.True(other.IsRunning());

            IJobScheduler<ITimeSpanPeriodRule> Started(TaskCompletionSource<object?> completed) {
                var scheduler = JobSchedulerBuilderTimeSpan
                    .SetStartTime(DateTime.Now)
                    .SetNoEnd()
                    .SetPeriod(PeriodRuleFactory.CreateTimeSpanPeriodRule(Period))
                    .SetCallback(() => { })
                    .SkipRegistry()
                    .SetCallbackCompleted((sender, args) => completed.TrySetResult(args.Result))
                    .Build();
                scheduler.Start();
                return scheduler;
            }
        }

        [Fact]
        public async Task JobScheduler_Should_Invoke_HttpGetCall() {
            // Arrange
            await using var server = LoopbackServer.Start("ok");
            var completed = Signal();
            var periodRule = PeriodRuleFactory.CreateTimeSpanPeriodRule(Period);

            using var scheduler = JobSchedulerBuilder<ITimeSpanPeriodRule>
                .SetStartTime(DateTime.Now.AddSeconds(1))
                .SetNoEnd()
                .SetPeriod(periodRule)
                .SetCallback(HttpCallFactory.CreateGetCall<string>(server.Url + "get"))
                .AddToRegistry("sched1", true)
                .SetCallbackCompleted((sender, args) => {
                    Console.WriteLine($"{DateTime.Now}: GET Callback Completed with Result: " + args.Result);
                    completed.TrySetResult(args.Result);
                })
                .Build();

            // Act
            scheduler.Start();
            PrintSchedulersState();
            var request = await WaitForAsync(server.FirstRequest, "the GET request");
            var result = await WaitForAsync(completed, "the GET call");

            // Assert
            Assert.Equal(("GET", "/get", ""), request);
            Assert.Equal("ok", result);
        }

        [Fact]
        public async Task JobScheduler_Should_Invoke_HttpPostCall() {
            // Arrange
            await using var server = LoopbackServer.Start("{\"id\":101}");
            var data = new { title = "foo", body = "bar", userId = 1 };
            var completed = Signal();
            var periodRule = PeriodRuleFactory.CreateTimeSpanPeriodRule(Period);

            using var scheduler = JobSchedulerBuilder<ITimeSpanPeriodRule>
                .SetStartTime(DateTime.Now.AddSeconds(1))
                .SetNoEnd()
                .SetPeriod(periodRule)
                .SetCallback(HttpCallFactory.CreatePostCall<object, object>(server.Url + "posts", data))
                .AddToRegistry("sched1", true)
                .SetCallbackCompleted((sender, args) => {
                    Console.WriteLine($"{DateTime.Now}: POST Callback Completed with Result: " + args.Result);
                    completed.TrySetResult(args.Result);
                })
                .Build();

            // Act
            scheduler.Start();
            PrintSchedulersState();
            var request = await WaitForAsync(server.FirstRequest, "the POST request");
            var result = await WaitForAsync(completed, "the POST call");

            // Assert
            Assert.Equal(("POST", "/posts", "{\"title\":\"foo\",\"body\":\"bar\",\"userId\":1}"), request);
            Assert.Contains("101", result?.ToString(), StringComparison.Ordinal);
        }

        [Fact]
        public async Task JobScheduler_Should_Invoke_HttpPutCall() {
            // Arrange
            await using var server = LoopbackServer.Start("{\"id\":1}");
            var data = new { id = 1, title = "foo", body = "bar", userId = 1 };
            var completed = Signal();
            var periodRule = PeriodRuleFactory.CreateTimeSpanPeriodRule(Period);

            using var scheduler = JobSchedulerBuilder<ITimeSpanPeriodRule>
                .SetStartTime(DateTime.Now.AddSeconds(1))
                .SetNoEnd()
                .SetPeriod(periodRule)
                .SetCallback(HttpCallFactory.CreatePutCall<object, object>(server.Url + "posts/1", data))
                .AddToRegistry("sched1")
                .SetCallbackCompleted((sender, args) => {
                    Console.WriteLine($"{DateTime.Now}: PUT Callback Completed with Result: " + args.Result);
                    completed.TrySetResult(args.Result);
                })
                .Build();

            // Act
            scheduler.Start();
            PrintSchedulersState();
            var request = await WaitForAsync(server.FirstRequest, "the PUT request");
            var result = await WaitForAsync(completed, "the PUT call");

            // Assert
            Assert.Equal(("PUT", "/posts/1", "{\"id\":1,\"title\":\"foo\",\"body\":\"bar\",\"userId\":1}"), request);
            Assert.Contains("\"id\"", result?.ToString(), StringComparison.Ordinal);
        }

        [Fact]
        public async Task JobScheduler_Should_Invoke_HttpDeleteCall() {
            // Arrange
            await using var server = LoopbackServer.Start("{}");
            var completed = Signal();
            var periodRule = PeriodRuleFactory.CreateTimeSpanPeriodRule(Period);

            using var scheduler = JobSchedulerBuilder<ITimeSpanPeriodRule>
                .SetStartTime(DateTime.Now.AddSeconds(1))
                .SetNoEnd()
                .SetPeriod(periodRule)
                .SetCallback(HttpCallFactory.CreateDeleteCall<object>(server.Url + "posts/1"))
                .AddToRegistry("sched1")
                .SetCallbackCompleted((sender, args) => {
                    Console.WriteLine($"{DateTime.Now}: DELETE Callback Completed with Result: " + args.Result);
                    completed.TrySetResult(args.Result);
                })
                .Build();

            // Act
            scheduler.Start();
            PrintSchedulersState();
            var request = await WaitForAsync(server.FirstRequest, "the DELETE request");
            var result = await WaitForAsync(completed, "the DELETE call");

            // Assert
            Assert.Equal(("DELETE", "/posts/1", ""), request);
            Assert.NotNull(result);
        }

        private static TaskCompletionSource<object?> Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Waits for <paramref name="signal"/> at most <see cref="Generous"/>; fails the case if it never comes.</summary>
        private static async Task<T> WaitForAsync<T>(TaskCompletionSource<T> signal, string what) {
            try {
                return await signal.Task.WaitAsync(Generous);
            }
            catch (TimeoutException) {
                Assert.Fail($"{what} did not run within {Generous.TotalSeconds} seconds.");
                throw;
            }
        }

        private class SchedulableStub : ISchedulable<int> {
            public int Result { get; private set; }
            public int Execute() {
                Result = 42;
                return Result;
            }
        }

        /// <summary>
        /// An HTTP server on the loopback address, so that the HTTP cases need no network: it answers every request with
        /// the same body, and keeps the method, the path and the body of the first one.
        /// </summary>
        private sealed class LoopbackServer : IAsyncDisposable {
            private readonly HttpListener _listener;
            private readonly string _answer;
            private readonly Task _loop;

            public string Url { get; }

            public TaskCompletionSource<(string Method, string Path, string Body)> FirstRequest { get; } =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            private LoopbackServer(HttpListener listener, string url, string answer) {
                _listener = listener;
                _answer = answer;
                Url = url;
                _loop = Task.Run(ServeAsync);
            }

            public static LoopbackServer Start(string answer) {
                for (var attempt = 1; ; attempt++) {
                    var url = $"http://127.0.0.1:{FreePort()}/";
                    var listener = new HttpListener();
                    listener.Prefixes.Add(url);
                    try {
                        listener.Start();
                        return new LoopbackServer(listener, url, answer);
                    }
                    catch (HttpListenerException) when (attempt < 5) {
                        listener.Close(); // the port was taken in the meantime: another one
                    }
                }
            }

            private static int FreePort() {
                var probe = new TcpListener(IPAddress.Loopback, 0);
                probe.Start();
                try {
                    return ((IPEndPoint)probe.LocalEndpoint).Port;
                }
                finally {
                    probe.Stop();
                }
            }

            private async Task ServeAsync() {
                while (_listener.IsListening) {
                    HttpListenerContext context;
                    try {
                        context = await _listener.GetContextAsync();
                    }
                    catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException) {
                        return; // stopped
                    }

                    try {
                        using (var reader = new StreamReader(context.Request.InputStream, context.Request.ContentEncoding)) {
                            var body = await reader.ReadToEndAsync();
                            FirstRequest.TrySetResult((context.Request.HttpMethod, context.Request.Url!.AbsolutePath, body));
                        }

                        var bytes = System.Text.Encoding.UTF8.GetBytes(_answer);
                        context.Response.ContentType = "application/json";
                        context.Response.ContentLength64 = bytes.Length;
                        await context.Response.OutputStream.WriteAsync(bytes);
                        context.Response.Close();
                    }
                    catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or IOException) {
                        // the client went away, or the server is stopping
                    }
                }
            }

            public async ValueTask DisposeAsync() {
                _listener.Stop();
                _listener.Close();
                await _loop;
            }
        }

        /// <summary>
        /// Prints the state of all schedulers in the registry to the console.
        /// </summary>
        private static void PrintSchedulersState() {
            var schedulers = JobSchedulerRegistry.GetAll();

            foreach (var scheduler in schedulers) {
                string state;

                if (scheduler.IsDisposed()) {
                    state = "Disposed";
                }
                else if (scheduler.IsRunning()) {
                    state = "Running";
                }
                else if (scheduler.IsPaused()) {
                    state = "Paused";
                }
                else if (scheduler.IsStopped()) {
                    state = "Stopped";
                }
                else {
                    state = "Unknown State";
                }

                Console.WriteLine($"Scheduler Type: {scheduler.GetType().Name}, State: {state}");
            }
        }
    }
}
