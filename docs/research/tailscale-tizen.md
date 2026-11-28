# S2: Tailscale („tailnet“ flavour) on a Samsung TV (research, 2026-11-26)

**Question (port plan S2):** can the Tizen app get the Android `tailnet` flavour — a tsnet node (Go, `c-shared`) in
the background service, loaded by P/Invoke, with Navi's traffic to the owner's media library routed through it?

**Verdict: no-go.** A sideloaded or self-signed tpk cannot load a native library it ships: Samsung allows `DllImport`
into an app's own `.so` only when the library is signed through a Seller Office partner group, and the TV kernel
refuses unsigned libraries. Even with that signature, Go inside the .NET runtime is a configuration Microsoft does not
support. P32 should leave the plan; friends with a Samsung TV use an Android TV / Google TV device with Navi's existing
`tailnet` build. The owner's two TVs are at home and need none of it.

Legend: **verified** = read in Samsung's/Microsoft's pages, the .NET source or this repo's packages; **report** =
third party; **inferred** = my conclusion, not tested.

## 1. Native code in a .NET tpk

- Samsung's [Tizen .NET TV Q&A](https://developer.samsung.com/smarttv/develop/faq/tizen-net-tv.html) (**verified**),
  Q3: „No. For security reasons, you cannot use the DllImport attribute to call methods from native ".so" libraries
  within the TizenFX framework. However, you can use the DllImport attribute to call methods from signed native ".so"
  libraries within your application package. **You must be a member of a Seller Office partner group to build or sign
  native ".so" libraries.**“
- SkiaSharp is no precedent: Q1 lists SkiaSharp 1.60.3, HarfBuzzSharp, Newtonsoft.Json, WebSocket4Net as part of the
  2019 TVs' framework (**verified**); apps must not ship those (Q4). Its native part is the firmware's, not the app's.
- **UEP** (Unauthorized Execution Prevention) on Tizen TVs checks a signature on executables, libraries and modules in
  writable partitions: „Every unsigned library cannot be loaded (even by processes owned by root)“
  ([Analysis of Tizen Security Model, MDPI 2021](https://mdpi.com/2076-3417/11/24/12031), **report**, academic). So
  developer mode does not open it either (**inferred**): the Q60R accepting the SDK's test signature (this repo,
  CLAUDE.md „Install“) concerns the managed tpk, whose DLLs are not ELF files.
- The owner's certificates are **Public / Individual** (`tools/samsung_cert.py`, **verified**); partner status would
  mean a company account in Seller Office (**inferred**: out of reach for a private project).
- A separate Go **executable** (Microsoft's advice below) is native code too, and third-party native apps are
  partner-only on Samsung TVs (CLAUDE.md „App type“).

## 2. If a signed library were possible: the platform facts

| | Q60R (2019, Tizen 5.0) | Frame (2023, Tizen 7.0) |
|---|---|---|
| ABI | .NET RID `tizen.5.0.0-armel` (**verified**, `tizen.net` 5.0.0.14629 `runtime.json`: its ARM RIDs are `tizen-armel`, `tizen.4.0.0-armel`, `tizen.5.0.0-armel`, no arm64): 32-bit ARM EABI without the hard-float calling convention, `armv7l` (**inferred** from the RID's name) | not verified; the same package runs there, so 32-bit `armel` userspace is likely (**inferred**) |
| glibc | 2.24 per Tizen's 5.0 API docs ([OPENSRC GLIBC](https://docs.tizen.org/iot/api/5.0/tizen-iot-headed/group__OPENSRC__GLIBC__FRAMEWORK.html), via the search index; the Tizen docs site now shows its closure notice). Samsung adapts the platform, so the TV may differ | not found |
| .NET | Core 2.1 (`Tizen.NET.PlatformManifest.txt`: System.Net.Http 4.2.1.0 / 4.6.26814.2, **verified**) | newer (this repo: TLS 1.3 there); exact version not verified |
| Go build | `GOOS=linux GOARCH=arm GOARM=7 CGO_ENABLED=1 -buildmode=c-shared` with an `arm-linux-gnueabi` C compiler against glibc ≤ 2.24 (e.g. `zig cc -target arm-linux-gnueabi.2.24`; **inferred**, not tried). Go 1.24+ needs Linux ≥ 3.2 | the same library |

**Go in the .NET process is unsupported.** Microsoft: „The Go programming language is not supported for in-process
interoperability. The Go runtime imposes requirements on being hosted in a process with another runtime. Specifically,
that requirement is the use of the SA_ONSTACK flag on threads that run signal handlers. These requirements are not
currently met by .NET. The recommended way to interoperate with golang is to use a golang-hosted process …“
([ABI support](https://learn.microsoft.com/en-us/dotnet/standard/native-interop/abi-support#golang), **verified**;
open since 2024-12: [dotnet/runtime#110368](https://github.com/dotnet/runtime/issues/110368)). On Android the node sits
in ART, which Tailscale's own app proves; CoreCLR is a different host. A cgo `init` that re-registers the runtime's
handlers with `SA_ONSTACK` might work around it (**inferred**, a crash risk to test, not a fix Microsoft supports).

Memory and CPU, from Android (`../NaviAndroidTV/docs/plugins.md` → Tailscale): the `:tailnet` process 27–29 MB PSS
(≈ 13 MB private dirty, the rest the 16 MB library's clean pages); Go has no ChaCha20 assembly for 32-bit ARM, so a
Jellyfin stream would cost far more CPU on the TVs than on the emulator (**inferred**).

## 3. Routing on .NET Core 2.1 (what would replace Android's SOCKS5 + ProxySelector)

- **SOCKS in `HttpClient`: no.** The default `SocketsHttpHandler` of 2.1 throws for any proxy but `http`:
  `if (proxyUri != null && proxyUri.Scheme != UriScheme.Http) throw new NotSupportedException(...)`
  ([HttpConnectionPoolManager.cs, release/2.1](https://github.com/dotnet/corefx/blob/release/2.1/src/System.Net.Http/src/System/Net/Http/SocketsHttpHandler/HttpConnectionPoolManager.cs), **verified**).
  SOCKS came with .NET 6 ([.NET 6 networking](https://devblogs.microsoft.com/dotnet/dotnet-6-networking-improvements)).
- The Q60R seems to run `CurlHandler` instead (this repo's `ImageCache` works around a libcurl TLS failure; **inferred**
  from that). CurlHandler sets `CURLPROXY_HTTP` but passes the proxy's full URI
  ([CurlHandler.EasyRequest.cs](https://github.com/dotnet/corefx/blob/release/2.1/src/System.Net.Http/src/System/Net/Http/CurlHandler/CurlHandler.EasyRequest.cs), **verified**),
  and libcurl lets a `socks5h://` prefix decide the type („Without a scheme prefix, CURLOPT_PROXYTYPE can be used“,
  [CURLOPT_PROXY](https://curl.se/libcurl/c/CURLOPT_PROXY.html), **verified**). So SOCKS might work there by accident —
  not something to build on.
- **`ClientWebSocket`** (Navi.Core's `WebSocketText`) always runs on `SocketsHttpHandler` in 2.1 and honours
  `Options.Proxy` ([WebSocketHandle.Managed.cs](https://github.com/dotnet/corefx/blob/release/2.1/src/System.Net.WebSockets.Client/src/System/Net/WebSockets/WebSocketHandle.Managed.cs), **verified**): http proxies only.
- **The design that would work everywhere:** the node offers an **HTTP proxy** on 127.0.0.1 (CONNECT for https and
  wss, absolute-form for plain http; tailscaled has one in userspace mode, `--outbound-http-proxy-listen`, since 1.16:
  [userspace networking](https://tailscale.com/kb/1112/userspace-networking)), with a
  random password per start. Navi.Core's `Http` and `WebSocketText` get one `IWebProxy` whose `IsBypassed` is
  Android's `TunnelRules` (tailnet ranges, MagicDNS, listed hosts, the library's server). TLS stays end to end, so
  certificate pins are unchanged. Fail closed like Android: the proxy answers a failed dial itself (502); .NET does not
  retry directly once a proxy is set (**inferred**).
- **The player cannot use a proxy:** `Tizen.Multimedia.Player` has `Cookie` and `UserAgent`, nothing for proxies
  (**verified**, API 5 docs), and the platform fetches the stream itself. The node would need a loopback reverse proxy
  (`http://127.0.0.1:<port>/<secret>/…` → the library) and the player those URLs; whether the TV's media process may
  open the app's loopback port is untested.
- [tailscale/libtailscale](https://github.com/tailscale/libtailscale) (official C API over tsnet,
  `tailscale_loopback` = SOCKS5 + LocalAPI) shows the C route works in general; it is native code, so §1 applies.

## 4. Cost if Samsung ever signed it (P32)

≈ 2.3k lines and 5–7 agent days, plus device sessions on both TVs: Go ≈ 600 new lines (C exports instead of
`jni_android.go`, the HTTP proxy, the media reverse proxy, a `netmon` interface getter if netlink is denied, the
`SA_ONSTACK` fix-up, a build script for `arm-linux-gnueabi`), reusing `node.go`; C# ≈ 1.7k (the plugin like Android's
`TailscalePlugin`, `TunnelRules` with checks, the `IWebProxy`, the player's URL rewrite, node lifecycle and idle stop in
`NaviService`, P/Invoke, setup flow and phone page, i18n); a second tpk with `lib/` for the library. Blocked on the
partner signature, which this project does not have.

## 5. Alternatives for a friend's Samsung TV

- **An Android TV / Google TV device with Navi's `tailnet` build** (exists, tested on the emulator): the cheapest and
  only zero-code path.
- Tailscale's own clients do not run on Tizen; a managed (C#) WireGuard + DERP + userspace TCP stack does not exist and
  would be a project of its own; Tailscale's WebAssembly client (`tsconnect`) would need a web engine, which runs into
  S1's WebView problems and pauses when hidden.
- Making the library reachable without Tailscale contradicts the owner's setup (`play.example.com` is
  tailnet-only on purpose).

## 6. Recommendation and the device test that would settle it

**Drop P32 (or mark it „no-go, partner signature needed“)**; decision 5 of the port plan stays. No TV time is needed.
If the owner wants the native question closed by measurement: a 10-minute test on the Frame with a throwaway tpk
carrying a five-line C library (`int navi_probe(void){return 42;}`, built for `arm-linux-gnueabi`) in `lib/`, called by
`DllImport` from a NUI app, which also reports `RuntimeInformation.ProcessArchitecture`, `/proc/cpuinfo`'s model, the
kernel from `/proc/version` and the `GNU C Library … version` string read from `libc.so.6` in `/diag`. Expected:
`DllNotFoundException` / „Operation not permitted“ (UEP). Only a 42 would reopen S2. The owner allows the install and
starts the app once.

Not tested here: nothing ran on a TV (no TV contact in this spike).
