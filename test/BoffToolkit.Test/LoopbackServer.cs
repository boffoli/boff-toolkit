using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace BoffToolkit.Test {
    /// <summary>
    /// An HTTP server on the loopback address, so that the HTTP cases need no network: it answers every request with
    /// the same body, and keeps the method, the path and the body of the first one. Given a hold, it answers only when the
    /// hold completes, so that a case can look at the client while its request waits.
    /// </summary>
    internal sealed class LoopbackServer : IAsyncDisposable {
        private readonly HttpListener _listener;
        private readonly string _answer;
        private readonly Task? _hold;
        private readonly Task _loop;

        public string Url { get; }

        public TaskCompletionSource<(string Method, string Path, string Body)> FirstRequest { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        private LoopbackServer(HttpListener listener, string url, string answer, Task? hold) {
            _listener = listener;
            _answer = answer;
            _hold = hold;
            Url = url;
            _loop = Task.Run(ServeAsync);
        }

        public static LoopbackServer Start(string answer, Task? hold = null) {
            for (var attempt = 1; ; attempt++) {
                var url = $"http://127.0.0.1:{FreePort()}/";
                var listener = new HttpListener();
                listener.Prefixes.Add(url);
                try {
                    listener.Start();
                    return new LoopbackServer(listener, url, answer, hold);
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

                    if (_hold != null) {
                        await _hold;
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
}
