# S1: Spotify in Navi on a Samsung TV (research, 2026-11-26)

**Question (port plan S1):** can the Tizen app be its own Spotify Connect device „Navi“ like the Android app, which
runs Spotify's Web Playback SDK in a hidden system WebView in its own process (`plugins/spotify/…/WebPlayerService.kt`:
`loadDataWithBaseURL("https://navi.invalid/")`, a JS bridge, `RESOURCE_PROTECTED_MEDIA_ID` granted for Widevine,
autoplay without a gesture)?

**Verdict: not with what is known; only a device test can say yes, and the evidence points to no.** Keep the TV's
Spotify app as the Connect device (decision 4 of the port plan stays). P31 is not built until the stage-1 probe below
passes on the Frame.

**Update 2026-11-27: stage 1 ran on the Q60R and failed (§7):** Chromium-efl is closed to .NET apps there
(`libmarlin.so.0`: Operation not permitted), and the NUI WebView is Samsung's lightweight „Starfish“ engine without
EME, MSE, WebSocket or HTML media. S1 is a no-go; P31 stays unbuilt.

Legend: **verified** = read in the API 5 reference assemblies, Samsung's/Spotify's own pages or source; **report** =
someone else's forum post; **inferred** = my conclusion, not tested.

## 1. Which WebView a .NET app has

| | `Tizen.WebView` (ElmSharp + Chromium-efl) | `Tizen.NUI.WebView` (DALi) |
|---|---|---|
| In API 5 (`tizen.net.api5` 5.0.0.14629) | **verified** public: `WebView(EvasObject parent)`, `LoadUrl`, `LoadHtml(html, baseUrl)`, `Eval`, `EvalWithResult`, `AddJavaScriptMessageHandler(name, handler)` (JS → C#), `GetSettings()` (only `JavaScriptEnabled`, `LoadImageAutomatically`, `DefaultTextEncodingName`, `DefaultFontSize`), `GetContext()` (cache model, cookies), `Chromium.Initialize/Shutdown`, load/title/url events | **verified** hidden API: the type and its methods carry `[EditorBrowsable(Never)]`. Only `LoadUrl`, `LoadHTMLString(html)` (no base URL), `EvaluateJavaScript(script)` (no result), `GetUrl`, history, `ClearCache`, `PageLoadStarted/Finished` |
| Missing for the SDK | no permission/EME callback, no autoplay/user-gesture setting, no suspend/resume, no media hooks (**verified**: not in the surface) | the same, plus no JS → C# channel and no base URL |
| Needs | an ElmSharp `EvasObject` parent, i.e. an Elementary window (**verified** ctor). Navi is a NUI app: a hidden ElmSharp window inside a NUI process is untested (**inferred** risk) | DALi's web-engine plugin in the firmware; not known to exist on TV firmware (**inferred**) |
| On real TVs | Samsung lists the module as supported on TV ([TizenFX API module support](https://developer.samsung.com/smarttv/develop/api-references/tizenfx-api-references.html), **verified**). But Samsung's own docs change of 2019-05-29 says of Xamarin.Forms' WebView (built on `Tizen.WebView`) on TV: „Whole WebView class is limited … Application will fail to launch“ ([Samsung/tizen-docs#733](https://github.com/Samsung/tizen-docs/pull/733), **verified**); Samsung's FAQ: „HTML5 video does not work with Xamarin.Forms.WebView on Samsung Smart TV, because of security policies“ ([Behaviors FAQ](https://developer.samsung.com/tizen/Smart-TV/FAQ/Smart-TV/Behaviors.html), **verified**); „Unable to load DLL 'libchromium-ewk.so'“ on a real TV, fine on the emulator ([forum](https://forum.developer.samsung.com/t/unable-to-load-dll-libchromium-ewk-so/4027), **report**) | no reports found |

Both channels the Android page uses can be rebuilt without bridges (**inferred**): Navi's service already runs a
server, so it can serve the player page on `http://127.0.0.1:<port>/spotify/<random>` (loopback is a secure context
under the W3C Secure Contexts rules, which EME needs; the probe checks `isSecureContext` on M63), hand out the token on
request and take the SDK's events as `fetch` POSTs from the same origin. That works with either WebView, even NUI's.

## 2. EME and Widevine

- **TV web apps (.wgt) have it** (**verified**, [general specifications](https://developer.samsung.com/smarttv/develop/specifications/general-specifications.html)):
  Widevine Modular L1 **v14.1 on Tizen 5.0 (2019, the Q60R)**, **v17.1 on Tizen 7.0 (2023, the Frame)**; PlayReady
  SL2000 v2.5 + SL3000 v3.3 on 5.0 (deprecated for new models); **the TV emulator has no Widevine** (column „No“),
  and „DRM-protected media playback is not supported on the TV emulator“
  ([.NET multimedia guide](https://developer.samsung.com/smarttv/develop/tizen-net-tv/guides/multimedia.html)). EME is
  listed as supported in the [web engine specifications](https://developer.samsung.com/smarttv/develop/specifications/web-engine-specifications.html),
  whose engines are **Chromium M63 (Tizen 5.0)** and **M94 (Tizen 7.0)**. Widevine in web apps still differs by model
  ([report, Tizen forum 2022](https://developer.tizen.org/?p=12123), forum now closed).
- **Inside a .NET app's embedded WebView: unknown.** No Samsung page says EME works there; the „security policies“
  that stop HTML5 video in the Xamarin WebView most likely stop MSE/EME audio too (**inferred**). The .NET player's DRM
  (`Tizen.TV.Multimedia.DRMManager`, privilege `http://developer.samsung.com/privilege/drmplay`; the guide shows
  PlayReady) is for Navi's own player; it cannot serve the SDK, whose licence exchange happens inside its JavaScript.
- **What the SDK asks for** (**verified** by reading the public bundle `https://sdk.scdn.co/embedded/index.js`,
  2026-11-26): key systems `com.widevine.alpha`, `com.microsoft.playready` (+ `.hardware`, `.recommendation`) and
  FairPlay; audio robustness `SW_SECURE_CRYPTO`; MSE. The bundle is transpiled (tslib) and guards newer APIs with shims
  (`globalThis`, `queueMicrotask`, an AbortController stand-in); grep found no `?.`, `??` or object spread, so it
  plausibly parses on M63 (**inferred**). PlayReady being in the list gives Samsung TVs a second chance if Widevine is
  missing in the WebView — whether Spotify licenses PlayReady to the web SDK is unknown.
- Spotify's [Web Playback SDK page](https://developer.spotify.com/documentation/web-playback-sdk) (**verified**):
  Premium (not mobile-only Premium); „supported by most web browsers (Chrome, Firefox, Safari and Microsoft Edge)“ on
  mobile and desktop; iframes must allow `encrypted-media` and `autoplay`. TVs and embedded WebViews are not named.

## 3. Playing while hidden or behind another app

- **Web apps: no.** „When the user switches from your application to another application or TV channel, JavaScript
  execution is paused“ ([Samsung multitasking guide](https://developer.samsung.com/smarttv/develop/guides/fundamentals/multitasking.html),
  **verified**). The SDK streams segments from JavaScript, so a separate .wgt player cannot play while Navi is in
  front. A hybrid package (web UI + .NET service) is „not supported in the TV profile officially“
  ([Tizen docs](https://docs.tizen.org/application/dotnet/get-started/hybrid-application), via the search index; the
  Tizen docs site now shows its closure notice).
- **The service app cannot host it:** a service has no window, and `Tizen.WebView` needs a window as parent
  (**verified** ctor; **inferred** for the service).
- **A second UI app in the package** (ElmSharp, hosting `Tizen.WebView`, window lowered after start) would move
  Chromium off Navi's UI thread like Android's `:spotify` process, but it is behind Navi whenever Navi shows, so it has
  the same open question as a WebView inside Navi while another app is in front (**inferred**).
- **Navi's own UI process keeps running while paused** (measured in this repo, CLAUDE.md „Background service“: its
  threads and server answered with another app in front for 3 minutes). Whether a paused app's Chromium keeps playing
  audio, and whether the TV's audio policy lets it keep the output while YouTube plays, is untested. Playback while
  Navi itself is in front (Musik, Start) is the case that matters most and the only one with a fair chance.

## 4. Privileges, certificate, terms

- Privileges: `http://tizen.org/privilege/internet` (public) for the WebView; nothing partner-level is known to be
  needed. The owner's Samsung certificates are **Public / Individual** (`tools/samsung_cert.py`). Using NUI's hidden
  WebView may be refused by store validation (**inferred**; irrelevant for sideloading).
- **Spotify Developer Terms v10 (effective 2025-05-15), verified** ([terms](https://developer.spotify.com/terms)):
  Section II: „“Approved Devices” means only desktop computers, laptops, netbook PCs, tablets, mobile, and such other
  devices that we approve in writing from time to time.“ Section III.1: streaming SDAs may be developed „(i) for private
  personal use; and (ii) on Approved Devices“. „Streaming“ includes controlling playback, so the Tizen app's existing
  Web API control and the Android box's Web Playback SDK are in the same position as P31 would be: a TV is not an
  Approved Device without Spotify's written approval. The SDK page adds „must not be used in commercial projects without
  Spotify's prior written approval“. Navi is private and non-commercial; the risk is Spotify revoking the client id, not
  a technical block.
- Side finding for both apps ([Developer Policy III](https://developer.spotify.com/policy), **verified**): „Do not
  create a voice-enabled SDA that enables a user to control Spotify with their voice“ — relevant to Navi's
  Home Assistant voice intents for music, not to S1.

## 5. Alternatives

- **The TV's Spotify app as Connect device (today, keep):** Navi starts it by AppControl and transfers playback with
  the Web API; it appears among `/me/player/devices` only while it runs and is signed in (**inferred**; on the Q60R
  2026-11-21 it did not register, most likely signed out, and the box played instead).
- **eSDK / Commercial Hardware:** „available only for approved partners“; „hardware partners must only use the
  embedded SDK“ ([Commercial Hardware FAQ](https://developer.spotify.com/documentation/commercial-hardware/implementation/faqs), **verified**). Not for Navi.
- **Spotify Soloist, librespot and relatives:** native Linux binaries; a TV runs no unsigned native code (S2 note,
  Samsung FAQ Q3 and UEP). librespot is broken for new accounts anyway (`../NaviAndroidTV/docs/research/spotify-connect-2026-11.md`).
- **The Navi box** (where it hangs on the TV) stays the fallback player, as today.

## 6. Recommendation for P31 and the minimal device test

**No-go for now; decide after one probe.** Building P31 (≈ 600 lines C#: the loopback page and its token/event routes
in the service, a WebView host, the plugin's device choice and idle stop, like Android's `WebPlayer`) only makes sense
if stage 1 passes. The emulator cannot answer it (no Widevine), so it needs TV time — **the Frame first** (M94, Widevine
v17.1); only if it passes, the Q60R.

**Stage 1 (≈ 20 min, no Spotify account, nothing of Navi touched):** a throwaway package `ch.pburkhalter.webprobe`
(code under the scratch folder until the owner says go), signed with the existing certificate, installed like Navi
(`sdb push` + `vd_appinstall`), two UI apps:
1. a NUI app with `Tizen.NUI.WebView`, and 2. an ElmSharp app with `Tizen.WebView` (`Chromium.Initialize()`), both
loading `http://127.0.0.1:<port>/probe` from their own `TcpListener`. The page POSTs back (shown in `/diag`): does the
view load at all (or the `libchromium-ewk.so` error), `navigator.userAgent`, `isSecureContext`,
`requestMediaKeySystemAccess` for `com.widevine.alpha` and `com.microsoft.playready` with
`audio/mp4; codecs="mp4a.40.2"` and `SW_SECURE_CRYPTO`, `MediaSource.isTypeSupported` for the same type, and whether a
small clear AAC `<audio>` plays without a key press (the „security policies“ question). The owner: allows the install,
starts each app once with the remote, and says whether a test tone was heard.

**Pass = a view loads, the tone plays, and one key system is granted.** Then **stage 2 (≈ 20 min, the owner's Spotify
login with `streaming`):** the SDK in the passing view → `ready` with a device id, a transfer from the phone, audio,
and the background check (start a song, open YouTube with the remote, listen, come back). Any fail in stage 1 closes
S1 as no-go for both TVs (the Q60R's engine is older).

Not tested here: nothing ran on a TV (no TV contact in this spike). The SDK bundle and the API 5 assemblies were read on
the Mac.

## 7. Stage 1 on the Q60R (2026-11-27)

Run on the living-room Q60R (Tizen 5.0) with the owner's go („Ja, mache das“): a throwaway package
`ch.pburkhalter.webprobe` (the owner's Samsung certificate; privileges `internet`, `network.get` and
`http://developer.samsung.com/privilege/drmplay`, all accepted at install), installed with `vd_appinstall` and run;
Navi was not touched. Removing it needs the TV's own Apps panel (see the end). Each app had its own `TcpListener`
(NUI 8790, ElmSharp 8791) serving the probe page on `http://127.0.0.1:<port>/probe` and the test tone, took the page's
results as POSTs and handed them to the Mac (`GET /result`). The code stayed in the session's scratch folder.
Everything below is **measured**.

**Verdict: no-go on the Q60R.** Neither WebView a .NET app can create has EME, MSE, WebSocket or even an HTML media
element; Chromium is on the TV but closed to the app. Stage 2 was not run, P31 is not built, the TV's Spotify app
stays the Connect device (decision 4).

| | `Tizen.WebView` (ElmSharp, app 2) | `Tizen.NUI.WebView` (app 1) |
|---|---|---|
| View | `Chromium.Initialize()` throws `DllNotFoundException` for `libchromium-ewk.so` (the forum report, confirmed) | created; the page loads ≈ 110 ms after `LoadUrl` |
| Engine | — | **not Chromium**: UA `Mozilla/5.0 (like Gecko/54.0 Firefox/54.0) Starfish/1.0.0/181214_4ba14e2`, Samsung's lightweight web engine (DALi's `libdali-web-engine-lite-plugin.so` → `liblightweight-web-engine.so`) |
| `isSecureContext` | — | undefined (the property does not exist) |
| EME | — | `navigator.requestMediaKeySystemAccess` and `MediaKeys` missing: Widevine, PlayReady (plain, `.recommendation`, `.hardware`) and ClearKey all impossible |
| MSE | — | `MediaSource` missing |
| HTML media, tone | — | no `HTMLMediaElement`/`HTMLAudioElement`, no `Audio`, `play()` and `canPlayType` missing; an `<audio autoplay loop>` tag (AAC and WAV) was never fetched from the server. No answer from the owner came within 10 min of the 18:25 window; nothing could sound anyway |
| Other APIs | — | missing: `WebSocket`, `fetch`, `TextEncoder`, `crypto.getRandomValues`, `Worker`, `AudioContext`; present: XHR, Promise, Symbol, Map, `Uint8Array`, `postMessage`, iframes, `localStorage`, `EventSource`, arrow functions, `window.tizen`; platform `Linux armv7l` |
| Spotify SDK | — | `spotify-player.js` loads and `onSpotifyWebPlaybackSDKReady` fires (345 ms; `Spotify.Player` defined, iframe `sdk.scdn.co/embedded/index.html`). Meaningless for playback: the player in that iframe needs WebSocket, EME and MSE |

**Why Chromium is closed** (the probe's own `dlopen`, read-only): the firmware has Chromium-efl
(`/usr/lib/libchromium-ewk.so`, `libewebkit2.so`, `/usr/lib/chromium-efl/`, `/usr/apps/org.tizen.chromium-efl`) and
DALi's Chromium plugin (`libdali-web-engine-chromium-plugin.so`), but each fails with `libmarlin.so.0: cannot open
shared object file: Operation not permitted`: the Marlin DRM library is closed to a sideloaded .NET app, `drmplay`
granted or not. .NET's exception hides this (it names only its last name variant, `liblibchromium-ewk.so.so … No such
file`). The NUI WebView therefore falls back to the lite plugin, which loads. No privilege a Public/Individual
certificate can get is known to open it (**inferred**).

What it means:
- The only case with a fair chance (playback while Navi is in front, §3) fails before background playback matters: no
  WebView Navi can create decrypts, streams or even plays a clear AAC file.
- A web app (.wgt) has Chromium M63 with Widevine (§2) but pauses in the background (§3) and cannot be Navi; not pursued.
- The Frame (Tizen 7.0) was not probed (the owner's go covered the Q60R only). The same mechanism (Chromium-efl
  linked against a DRM library closed to apps) is likely there (**inferred**); the same probe would settle
  it in ≈ 10 min. Until then S1 stays closed for both TVs.

For a repeat:
- `0 execute <id>` with two UI apps in one package started the second (ElmSharp) app for either id, and
  `0 kill <appid>` of a non-main app fails („General error“); `0 kill <pkgid>` ends all of the package's apps. One UI
  app per package avoids the confusion.
- This firmware's secure shell has no uninstall: `0 vd_appuninstall <id>` (the community's command) and
  `sdb uninstall` answer „closed“, exactly like an unknown command. A probe is deleted in Smart Hub → Apps (its
  settings → Delete) by the owner; switching Developer Mode off would remove Navi too.
- `dlerror` through P/Invoke returns null on its first call (the runtime's own `dlsym` for the binding clears the error
  first); call it once before the `dlopen` that matters.
