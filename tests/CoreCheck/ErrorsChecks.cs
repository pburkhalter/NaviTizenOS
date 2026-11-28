using System;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Net;
using static Check;

/// <summary>Android's ErrorsTest: what a failure reads like on the TV, never the platform's English (the checks' texts are English).</summary>
static class ErrorsChecks
{
    static async Task RunAsync()
    {
        // networkFailuresInPlainWords (.NET's exceptions for Java's ConnectException, UnknownHostException …)
        Eq("No connection. Is the address right, and is the device switched on?",
            Errors.Text(new SocketException((int)SocketError.ConnectionRefused)), "errors: no connection");
        Eq(Strings.T("net.timeout"), Errors.Text(new SocketTimeoutException("10.0.0.5: no answer in 4000 ms")), "errors: timeout");
        Eq(Strings.T("net.unknown_host_tv"), Errors.Text(new SocketException((int)SocketError.HostNotFound)), "errors: unknown host (Tizen: the TV, not the box)");
        Eq(Strings.T("net.secure"), Errors.Text(new AuthenticationException("certificate changed")), "errors: secure connection");
        Eq(Strings.T("net.dropped"), Errors.Text(new SocketException((int)SocketError.ConnectionReset)), "errors: dropped");
        try { Json.Parse("<html>"); Fail("errors: html parsed"); }
        catch (FormatException e) { Eq(Strings.T("net.bad_answer"), Errors.Text(e), "errors: unexpected answer"); }
        // .NET wraps the cause: Http's IOException around HttpClient's around the socket's.
        Eq(Strings.T("net.unreachable"), Errors.Text(new IOException("127.0.0.1: Connection refused",
            new HttpRequestException("Connection refused", new SocketException((int)SocketError.ConnectionRefused)))), "errors: through the wrappers");
        Eq(Strings.T("net.unreachable"), Errors.Text(new HttpRequestException("Couldn't connect to server")), "errors: a handler's own cause");
        try { await Http.Get("http://127.0.0.1:9/x", timeoutMs: 3000); Fail("errors: a closed port answered"); }
        catch (IOException e) { Eq(Strings.T("net.unreachable"), Errors.Text(e), "errors: a closed port, for real"); }

        // aServiceStatusByItsMeaning
        Eq("The service refused the request (HTTP 404).", Errors.Text(new Http.StatusError(404, "Quick Connect")), "errors: refused");
        Eq(Strings.T("net.server_error", 503), Errors.Text(new Http.StatusError(503, "Login")), "errors: server error");
        Eq(Strings.T("net.login_refused"), Errors.Text(new Http.Unauthorized("Login")), "errors: login refused");
        // The technical message stays for logs and the API.
        Eq("Quick Connect: HTTP 404", new Http.StatusError(404, "Quick Connect").Message, "errors: the message stays");

        // navisOwnTextsStayAsTheyAre
        Eq("Am Fernseher abgelehnt", Errors.Text(new IOException("Am Fernseher abgelehnt")), "errors: own text");
        Eq("Token ungültig", Errors.Text(new AuthExpired("Token ungültig")), "errors: own login text");
        Eq(Strings.T("common.error"), Errors.Text(new Exception("")), "errors: nothing to say");
    }
}
