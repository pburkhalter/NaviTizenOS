using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace Navi.Core.Api
{
    /// <summary>
    /// The UI app's answer to a request of the service (<see cref="UiRequests"/>): done with a message and maybe data (the
    /// player's state as JSON), or refused with the API's status (400, 404, 409) and why. Android's API calls the activity
    /// on its main thread and gets this back directly; on a TV the UI is another process.
    /// </summary>
    public sealed class UiReply
    {
        /// <summary>200 = done, else the status the API answers with (an <see cref="ApiError"/> in the UI).</summary>
        public int Status { get; }
        /// <summary>The message (done) or the reason (refused); null = none.</summary>
        public string Text { get; }
        /// <summary>A JSON answer (written with <see cref="Json.Write"/>), or null.</summary>
        public string Data { get; }

        UiReply(int status, string text, string data) { Status = status; Text = text; Data = data; }

        public bool Ok => Status == 200;

        public static UiReply Done(string text = null, object data = null) => new UiReply(200, text, data == null ? null : Json.Write(data));

        public static UiReply Refused(int status, string text) => new UiReply(status == 200 ? 400 : status, text ?? "refused", null);

        /// <summary>The reply as the API answers it: its message, or the refusal as an <see cref="ApiError"/>.</summary>
        public string MessageOrThrow()
        {
            if (!Ok) throw new ApiError(Status, Text);
            return Text ?? "ok";
        }

        /// <summary>The reply's data (parsed), or the refusal as an <see cref="ApiError"/>.</summary>
        public object DataOrThrow()
        {
            if (!Ok) throw new ApiError(Status, Text);
            return Data == null ? null : Json.Parse(Data);
        }

        /// <summary>The bundle items of this reply to request [id] (MessagePort: string items only).</summary>
        public Dictionary<string, string> Items(string id)
        {
            var d = new Dictionary<string, string>
            {
                [UiProtocol.Request] = id, [UiProtocol.ReplyStatus] = Status.ToString(CultureInfo.InvariantCulture),
            };
            if (Text != null) d[UiProtocol.ReplyText] = Text;
            if (Data != null) d[UiProtocol.ReplyData] = Data;
            return d;
        }

        /// <summary>A reply read from a bundle ([item] gives an item's text or null); null when it is none.</summary>
        public static (string id, UiReply reply) Read(Func<string, string> item)
        {
            var id = item(UiProtocol.Request);
            if (string.IsNullOrEmpty(id) || !int.TryParse(item(UiProtocol.ReplyStatus), NumberStyles.Integer, CultureInfo.InvariantCulture, out var status))
                return (null, null);
            return (id, new UiReply(status, item(UiProtocol.ReplyText), item(UiProtocol.ReplyData)));
        }
    }

    /// <summary>
    /// The service's requests to the UI app that wait for its answer (docs/api.md → How the processes work together): each
    /// gets an id, goes out through [send] (the MessagePort "navi.ui"; a fake UI in tests/ApiCheck) and is answered on the
    /// service's own port, matched by its id. A request the UI does not take (not running, not listening) is null at once;
    /// one it does not answer in time is a 503 like Android's main thread that does not answer (a late answer is dropped).
    /// Any thread.
    /// </summary>
    public sealed class UiRequests
    {
        /// <summary>How long a request waits for the UI by default (Android's Bg.onMain: 3 s).</summary>
        public const int DefaultTimeoutMs = 3000;

        readonly Func<IDictionary<string, string>, bool> send;
        readonly ConcurrentDictionary<string, TaskCompletionSource<UiReply>> pending = new ConcurrentDictionary<string, TaskCompletionSource<UiReply>>();
        readonly string prefix = ApiStore.RandomToken(4) + "-";
        long next;

        /// <summary>[send]: hands a request's items to the UI; false when it cannot be delivered.</summary>
        public UiRequests(Func<IDictionary<string, string>, bool> send) { this.send = send; }

        /// <summary>Requests that still wait for their answer (diagnostics).</summary>
        public int Waiting => pending.Count;

        /// <summary>
        /// Asks the UI to run [command] with [args] (texts; empty ones are left out) and waits for its answer: null when the
        /// UI cannot be reached; an <see cref="ApiError"/> 503 when it does not answer within [timeoutMs].
        /// </summary>
        public async Task<UiReply> Ask(string command, IDictionary<string, string> args, int timeoutMs = DefaultTimeoutMs)
        {
            var id = prefix + Interlocked.Increment(ref next).ToString(CultureInfo.InvariantCulture);
            var done = new TaskCompletionSource<UiReply>(TaskCreationOptions.RunContinuationsAsynchronously);
            pending[id] = done;
            try
            {
                if (!send(UiProtocol.RequestItems(command, args, id))) return null;
                if (await Task.WhenAny(done.Task, Task.Delay(timeoutMs)).ConfigureAwait(false) != done.Task)
                    throw new ApiError(503, "Navi is busy; try again in a moment.");
                return done.Task.Result;
            }
            finally { pending.TryRemove(id, out _); }
        }

        /// <summary>A reply that came in on the service's port ([item]: an item's text or null); false when no request waits for it.</summary>
        public bool Received(Func<string, string> item)
        {
            var (id, reply) = UiReply.Read(item);
            return id != null && pending.TryRemove(id, out var done) && done.TrySetResult(reply);
        }
    }
}
