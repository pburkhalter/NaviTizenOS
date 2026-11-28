using System;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;
using static Navi.Core.Strings;

namespace Navi.Core.Net
{
    /// <summary>
    /// What went wrong, worded for the person in front of the TV (UI language; Android's core/net/Errors.kt): a network
    /// failure in plain words instead of the platform's English ("Connection refused 127.0.0.1:8096"), a service's error
    /// status by its meaning. Navi's own errors already carry a UI text (<c>IOException(T(…))</c>, a plugin's
    /// <see cref="AuthExpired"/>) and keep it. The exception itself is unchanged: logs and the API keep its technical
    /// message.
    ///
    /// .NET wraps the cause (HttpClient: HttpRequestException → SocketException; <see cref="Http"/>: IOException →
    /// HttpRequestException; a Task: AggregateException), so the chain is followed while an exception only wraps
    /// another; one without a cause is worded as Android words it. An HttpRequestException whose cause is unknown (the TV's
    /// libcurl handler has its own) never got an answer: "no connection".
    /// </summary>
    public static class Errors
    {
        public static string Text(Exception e)
        {
            for (var x = e; x != null; x = x.InnerException)
            {
                var known = Known(x);
                if (known != null) return known;
                if (x.InnerException == null)
                    return x is HttpRequestException ? T("net.unreachable") : !string.IsNullOrWhiteSpace(x.Message) ? x.Message : T("common.error");
            }
            return T("common.error");
        }

        static string Known(Exception e)
        {
            switch (e)
            {
                case Http.Unauthorized _: return T("net.login_refused");
                case Http.StatusError s: return s.Code >= 500 ? T("net.server_error", s.Code) : T("net.refused", s.Code);
                case SocketTimeoutException _: case TimeoutException _: return T("net.timeout");
                case SocketException s: return Socket(s.SocketErrorCode);
                case AuthenticationException _: return T("net.secure");
                case EndOfStreamException _: return T("net.dropped");
                case FormatException _: return T("net.bad_answer");
                default: return null;
            }
        }

        static string Socket(SocketError code)
        {
            switch (code)
            {
                case SocketError.HostNotFound: case SocketError.NoData: case SocketError.TryAgain: return T("net.unknown_host_tv");
                case SocketError.TimedOut: return T("net.timeout");
                case SocketError.ConnectionRefused: case SocketError.HostUnreachable: case SocketError.NetworkUnreachable:
                case SocketError.HostDown: case SocketError.AddressNotAvailable: case SocketError.NetworkDown:
                    return T("net.unreachable");
                default: return T("net.dropped");
            }
        }
    }
}
