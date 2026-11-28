> **Owner decision, 2026-11-27:** not built — Spotify on Tizen stays with the TV's own Spotify app as the Connect device („Spotify bleiben wir beim App, das ist ok“). Kept as research for later.

# A librespot-style Spotify Connect receiver in C# for Navi on Tizen (research, 2026-11-27)

**Question (owner, 2026-11-27):** „Nimm librespot, wenn es Stand jetzt funktioniert — aber nur für Tizen.“ Can Navi on
the Q60R (Tizen 5.0, TizenFX API 5, .NET Core 2.1, 32-bit ARM, no native code: S2 §1) be its own Connect device
„Navi“ through a managed port of librespot?

**Verdict: conditional.** Technically yes: a C# port is possible on the TV's runtime, and an MIT-licensed, complete
C# port of librespot already exists to start from (§3). But librespot only plays for accounts that Spotify still gives
the legacy AES audio keys. Since Nov 2025 more and more accounts are refused, and on 2026-11-19 Spotify said these
devices are „being phased out“ (§1). **Building is a go only if the owner's account passes a 15-minute test on the
Mac (stage 0, §7).** If it fails, the answer is no-go and nothing should be built.

Legend: **verified** = read in the source, release, issue or vendor page linked; **report** = a third party's
statement (forum, issue comment); **inferred** = my conclusion, not tested. Nothing ran here: no Spotify login, no
device contact, no repo edits.

## 1. Does librespot work in Nov 2026?

| | State |
|---|---|
| librespot (Rust, MIT) | last release **v0.8.0, 2025-11-10**; commits on `dev` until 2026-11-07 (three README edits that add the warning below), connect and dealer fixes in Oct 2026 (**verified**, releases and commits) |
| go-librespot (Go, **GPL-3.0**) | **v0.10.7, 2026-11-18**; v0.10.x since 2026-09-18 with connect-state, vorbis and access-point fixes (**verified**) |
| librespot-java (Apache-2.0) | last release v1.6.5, 2024-12-31; last push 2025-11-07: unmaintained (**verified**) |

**Breakage, last 12 months:**
- **Audio keys (2025-11 → now, unfixed).** README warning (2026-11-07): „Accounts created after an apparent cutoff
  date can no longer obtain the audio decryption keys … `audio key error 0 1`. No workaround is currently known.“
  Issue #1649 is locked (**verified**). A maintainer's summary on 2026-11-07: broken for accounts created after a
  cutoff „apparently sometime in 2024/2025“. Official clients use another key scheme, „PlayPlay“, which is white-box DRM
  in obfuscated native code; published keys get DMCA takedowns, and go-librespot had a PlayPlay hook and had to remove
  it (**verified** quotes, #1649 and go-librespot #317). Reports after that are not limited to new accounts: a
  „regular (non-random) username“ refused by both librespot and go-librespot (2026-10-30), an account from „around
  2019“ refused (2026-11-05), and old accounts that play but get „storms“ of key errors (rate limiting suspected,
  2026-10-07) (**report**).
- **Spotify's own word (2026-11-19, via Volumio's forum, quoted by both projects):** „these devices are being phased out
  for security reasons. Currently, only accounts that have played on an eSDK v1 device within the last year can
  continue to use them; new accounts can unfortunately no longer be enabled“ (**report**: second-hand, but posted
  in both projects by their maintainers).
- **Login5 (2026-08-10).** Access tokens from any client id other than Spotify's desktop „keymaster“ id get
  `INVALID_CREDENTIALS` at Login5. go-librespot's owner calls it „structural and definitive“ (#364, closed); librespot
  #1737 (**verified**). A maintainer: third-party keys „still work for the Web API … they only closed off access to
  their private endpoints“ (**verified** quote). **So the Spotify developer app Navi already has cannot log the
  receiver in.**
- **Zeroconf (2026-10):** current Spotify apps send an empty blob to librespot's `addUser` unless it reports version
  2.12.0 (PR #1847, open) (**verified**). Not needed here: Navi does not use discovery.
- **Lossless:** Spotify Lossless (FLAC up to 24-bit/44.1 kHz) launched on 2025-09-10 (**verified**, Spotify
  newsroom). FLAC keys come only through PlayPlay („the keys to lossless don't work via shannon“, librespot #1583;
  go-librespot disabled FLAC without its PlayPlay plugin) (**report**). **The best Navi could play is Ogg Vorbis 320 kbit/s.**

**Auth paths that work today (for an account that still gets keys):** OAuth with the desktop client id
`65b708073fc0480ea92a077233ca87bd` (librespot `KEYMASTER_CLIENT_ID`, **verified** in `core/src/config.rs`). There are
two flows: (a) PKCE with librespot's fixed redirect `http://127.0.0.1:5588/login` and its long scope list incl.
`streaming` (**verified**, the URL in #1649's log); (b) **the OAuth device authorization flow**
(`accounts.spotify.com/oauth2/device/authorize`; the person types a code at `spotify.com/pair`, nothing to paste
back; merged to `dev` on 2026-08-22, not in a release; only whitelisted ids, the desktop id among them) (**verified**,
PR #1745). (b) fits a TV best. Then the token logs in to the access point (`AUTHENTICATION_SPOTIFY_TOKEN`). APWelcome
returns reusable stored credentials, Login5 trades them for access tokens, and spclient needs a client token
(**verified**, librespot and the C# port's `Login5`/`Session`).

**Account bans:** no report found of an account banned for ordinary listening through librespot (issue threads, web
search 2026). Spotify disabled the accounts behind the Dec 2025 scrape of 86 M tracks (**report**, The Record).
librespot's maintainers mention Spotify's „occasional demand or threat“ against the project (**verified** quote,
#1649). Navi would present itself as Spotify's desktop client, which Spotify's terms forbid. The owner has accepted
that.

## 2. The minimal protocol subset (a receiver that plays what the phone sends)

Reference to port from: **librespot-dotnet** (§3, MIT, C#); librespot `dev` (MIT) is the arbiter. **Not go-librespot:**
it is GPL-3.0, and sharing Navi with a friend would distribute it. Estimates are lines of C# 8 for netstandard2.0.

| Part | What | ≈ lines |
|---|---|---|
| Access point | `apresolve`, TCP :4070/443/80, handshake (DH over the 768-bit MODP group, RSA-1024 PKCS#1 SHA-1 check of the server key, HMAC-SHA1 key derivation), Shannon codec, packet framing, auth with token / stored credentials, ping-pong, country and product info | 1,100 |
| Login | device flow + refresh (desktop id), Login5 with its hashcash challenge, client token | 700 |
| Protobuf | hand-written wire codec (varint, fixed, length-delimited) + only the fields used: keyexchange, authentication, login5, clienttoken, connect (PutStateRequest, Device, PlayerState, ProvidedTrack, Cluster, TransferState), context, metadata (Track, AudioFile), storage-resolve | 1,800 |
| spclient | `/extended-metadata` or `/metadata/4/track` (file ids), `/storage-resolve/files/audio/interactive/<id>` (CDN URLs), `PUT /connect-state/v1/devices/<id>`, `/context-resolve/v1/<uri>` (+ autoplay) | 600 |
| Dealer | `wss://dealer.spotify.com` with Navi.Core's own WebSocket, pings, the `Spotify-Connection-Id` that registers „Navi“, requests and their replies | 500 |
| Connect state | a reduced Spirc: transfer, play, pause/resume, seek, next/prev, shuffle/repeat, queue, volume; the track list and index; a state push on every change | 2,000 |
| Audio | audio-key request (AP packets 0x0c/0x0d), CDN range fetch, AES-128-CTR (fixed IV `72e067fb…`), skip Spotify's 0xa7-byte Ogg header (`SPOTIFY_OGG_HEADER_END`, **verified** in `playback/src/player.rs`), loopback HTTP route with Range | 600 |
| TV glue | sink on `Tizen.Multimedia.Player`, position/end events → state, the next track prepared ahead, plugin target „Navi“, login page (QR to spotify.com/pair), idle stop | 1,000 |
| **Total** | | **≈ 8,300** |

For comparison, the whole of librespot-dotnet is ≈ 1.49 MB of C# (≈ 37 k lines, 174 files). Its Core is 449 KB and its
Connect 224 KB (`Spirc.cs` alone is 2,724 lines). Out on purpose: discovery/mDNS, Mercury beyond what the AP needs,
local files, MP3 podcasts, the decoders, normalisation, the event service.

## 3. Existing .NET implementations

| | License | State | Use for Navi |
|---|---|---|---|
| **librespot-dotnet** in [dasMulli/tune-shuttle](https://github.com/dasMulli/tune-shuttle) (Martin Ullrich) | **MIT**: librespot's notice kept, Shannon from the MIT `shannon` crate (**verified** LICENSE) | „Port complete“ of librespot v0.8.0 + `dev` up to `e023adb` (2026-10-05), every `.rs` file mapped, incl. the device flow; „verified end to end on 2026-10-09“ (Connect from the Spotify app, pause/seek/skip/volume/transfer); repo created 2026-10-10, pushed 2026-11-23 (**verified** README; the end-to-end claim is the author's) | **The reference.** It targets **net10.0** with `UInt128`, `Aes.EncryptEcb`, collection expressions, file-scoped namespaces, Google.Protobuf + Grpc.Tools, NVorbis, NLayer, NAudio. That means a backport to C# 8/netstandard2.0, not a drop-in. Known issue: NVorbis reads the whole stream for `TotalSamples` |
| [christosk92/WaveeMusic](https://github.com/christosk92/WaveeMusic) | MIT | active (2026-11-26); Windows only, .NET 10 NativeAOT; PlayPlay in a **private** repo that drives the installed Spotify DLL (**verified**, `docs/guide/playplay-private-split.md`) | Reading only: its notes on FLAC (no 0xa7 header, keys only through PlayPlay) |
| werwolf2303/librespot-csharp | none stated | 4 ★, last push 2026-03-02 | no (no license) |
| SaverinOnRails/Librespot.Gonet, LibreSpotUWP, others | — | wrappers around native go-librespot/librespot | no (native code) |

## 4. The TV's .NET: crypto, protobuf, network

The protocol code fits Navi.Core (netstandard2.0, checked on the Mac like CoreCheck); the TV glue goes in the tizen50
projects (.NET Core 2.1 APIs; `NaviService/SelfSigned.cs` already uses one).
- **AES-CTR:** `Aes.Create()` with `CipherMode.ECB` + `PaddingMode.None` and `CreateEncryptor().TransformBlock` over
  a counter kept by hand. That replaces the port's `UInt128`/`EncryptEcb` (**verified** in netstandard2.0; the C#
  port's `AesCtr.cs` is 93 lines). Throughput: 40 KB/s at 320 kbit/s (**inferred**: trivial).
- **DH:** `System.Numerics.BigInteger.ModPow` (netstandard2.0). Bytes need reversing plus a 0x00 pad for unsigned
  values, because the `isUnsigned/isBigEndian` constructors are .NET Core 2.1+. One 768-bit ModPow per connect.
- **SHA-1, HMAC-SHA1, RSA verify** (`RSA.ImportParameters` + `VerifyData(…, SHA1, Pkcs1)`): all in netstandard2.0
  (**verified**: API surface; the port's `Handshake.cs` uses exactly these).
- **Protobuf:** hand-written (repo rule: no dependencies). Google.Protobuf 3.x does run on netstandard2.0 (+ System.Memory),
  but it is ≈ 0.5 MB plus generated code for 46 `.proto` files (**inferred**).
- **Network:** raw `TcpClient` to the AP; HTTPS to `spclient.wg.spotify.com`, `login5.spotify.com`,
  `clienttoken.spotify.com`, `*.scdn.co`; WSS to the dealer. The TV's libcurl fails some TLS servers, and Navi's
  `ImageCache` already falls back to `SslStream` (CLAUDE.md). The Web API (`api.spotify.com`) already works from the
  TV (**inferred** from the Spotify plugin running there). HTTP/1.1 is enough for spclient (**inferred**).

## 5. Audio without an own pipeline

- **Ogg Vorbis on the TV:** Samsung's developer media specifications (the parent page, undated, no model years)
  have a music table: „*.flac FLAC FLAC“ and „*.ogg OGG Vorbis“, with no limitations listed (**verified**). The 2019
  and 2023 per-year music pages answer 404. Samsung's support page for its QLED TVs lists „Music: MP3 M4A MPA AAC
  **FLAC OGG** WMA Wav Midi **Vorbis** Ape AIFF ALAC“ (**verified**, Samsung ZA, updated 2020-10-05). The 2019 video
  tables carry Vorbis only inside WebM, „5.1 channel supported“, 8–48 kHz (**verified**). Which model years the music
  table covers is unknown. Whether `Tizen.Multimedia.Player`
  plays a plain `.ogg` from `http://127.0.0.1` is **inferred** (it is the same platform player that plays Navi's
  Jellyfin `MediaUriSource` streams). Check 0b below settles it.
- **Design:** the receiver decrypts on the fly and serves `http://127.0.0.1:<port>/spotify/<random>/<file>.ogg` with
  `Content-Length` and Range. The 0xa7 header is dropped, so the bytes are a plain Ogg Vorbis stream. Seeking works
  because CTR decrypts any offset. The TV player decodes in hardware/firmware (**inferred**); position comes from
  `GetPlayPosition`.
- **Gaps:** a Player prepares in 170–310 ms on the Q60R (Navi's music, CLAUDE.md). Prepare the next track on a second
  Player, or serve a chained Ogg on one URL (**inferred**: gapless untested, and the TV may limit Player instances).
- **Fallback, only if the player refuses Ogg:** NVorbis (MIT, netstandard2.0, 0.10.5 stable / 1.0.0-rc.2 of
  2026-07-13; **verified** NuGet/GitHub) → PCM → `Tizen.Multimedia.AudioPlayback`, which Navi's Sounds already use.
  Managed Vorbis decoding on the 2019 ARM CPU is a CPU-cost risk (**inferred**).
- **Where it runs:** connection, dealer and state belong in NaviService, which stays up after the UI exits (CLAUDE.md
  „Background service“). Whether a service app may output sound (its `background-category` is only
  `background-network` today; Tizen has a `media` category) and whether a paused UI keeps playing are both unknown
  (**inferred**). If not: the service raises Navi's Musik player on a transfer (AppControl, as for `pair`), the way
  TV Spotify apps come to the front.

## 6. Risks

1. **Account eligibility (decisive).** The owner's account either gets AES keys or it does not, and Spotify says that
   path is being phased out. If it passes today, it may stop for good on any day, and the only known way around it
   (PlayPlay) is native code (impossible on the TV) and DMCA territory.
2. **Breakage cadence:** a server-side change roughly every 3–9 months (2025-11 keys, 2026-08 Login5, 2026-10
   zeroconf). The fixes came from upstream within days (Login5: workaround merged 2026-08-18/22) or never (keys).
   Each fix then has to be ported into Navi's C#: hours to days. Upstream is thin („would benefit from a more active
   maintainer“, 2026-11-05).
3. **Identity:** the receiver claims desktop client 1.2.52 (`SpotifyVersion` 124200290 in the port). Spotify could
   require newer client versions or client-token attestation (**inferred**).
4. **Account risk:** against Spotify's terms; no ban reports for normal use. Keep it looking like listening: no disk
   cache of audio, prefetch only the next track, no bulk metadata crawls (**inferred**).
5. **Quality:** Ogg Vorbis 320 at most, no Lossless.
6. **TV unknowns:** Ogg over loopback in the player, audio from the service or a paused UI, TLS to Spotify's hosts
   with libcurl, a second Player instance.
7. **Size:** ≈ 8 k new lines to own, against Android's 600-line WebView approach.

## 7. Plan in stages (each stage gates the next)

| Stage | Where | Work | Needs from the owner | Pass |
|---|---|---|---|---|
| **0a: account gate** (≈ 15 min) | Mac | the official `librespot` 0.8.0 (Homebrew bottle, MIT; uninstall afterwards) with `--name "Navi Test" --enable-oauth --disable-discovery --cache <scratch>/ls-cache` | one sign-in in the Mac's browser (desktop client id, its scopes incl. `streaming`); on the phone choose „Navi Test“ and play ≥ 10 tracks from an album, an own playlist and Liked Songs. Never reuse or read an existing token; the cache is deleted afterwards | sound, and no `audio key error` in the log. **Fail → stop: no-go** |
| **0b: TV player** (≈ 10 min) | Q60R | Navi's developer `POST /play-test` with a public `.ogg` Vorbis file, then the same file from a loopback route with Range | the go for TV time; listen | sound, seek works. Fail → NVorbis + AudioPlayback, re-estimate |
| **1: one track in C#** (≈ 2–3 agent-days) | Mac | Navi.Core port: AP + Shannon + device flow + Login5 + client token + metadata + storage-resolve + key + CDN + decrypt → loopback `.ogg`; a CoreCheck-style console | one code entered at spotify.com/pair; open the loopback URL in Chrome (it plays Ogg) | the track plays; stored credentials are reused on the second run |
| **2: Connect on the Mac** (≈ 4–5 agent-days) | Mac | dealer, connect-state, reduced Spirc, state pushes, volume, queue | phone tests: transfer, pause, seek, skip, shuffle; „Navi“ in the device list | all commands mirrored; Navi's Web API view shows the device as active |
| **3: on the TV** (≈ 3 agent-days + 2 TV sessions) | Q60R | receiver in NaviService, Player sink, plugin target „Navi“ before the TV's Spotify app, login row (QR to spotify.com/pair), off 10 min after the last playback | install go, the pair code on the phone, listening tests incl. another app in front | plays from the phone and from Navi's Musik page, 1 h without a gap > 0.5 s |

Licence housekeeping for stages 1–3: keep librespot's and librespot-dotnet's MIT notices in a THIRD-PARTY file;
nothing from go-librespot.

## Sources (read 2026-11-27)
- librespot: [releases](https://github.com/librespot-org/librespot/releases) ·
  [README warning](https://github.com/librespot-org/librespot/blob/dev/README.md) ·
  [#1649 audio key](https://github.com/librespot-org/librespot/issues/1649) ·
  [#1737 INVALID_CREDENTIALS](https://github.com/librespot-org/librespot/issues/1737) ·
  [PR #1744 desktop-id token](https://github.com/librespot-org/librespot/pull/1744) ·
  [PR #1745 device flow](https://github.com/librespot-org/librespot/pull/1745) ·
  [PR #1847 zeroconf 2.12.0](https://github.com/librespot-org/librespot/pull/1847) ·
  [#1583 lossless](https://github.com/librespot-org/librespot/issues/1583) ·
  [config.rs client ids](https://github.com/librespot-org/librespot/blob/dev/core/src/config.rs) ·
  [player.rs 0xa7](https://github.com/librespot-org/librespot/blob/dev/playback/src/player.rs)
- go-librespot: [releases](https://github.com/devgianlu/go-librespot/releases) ·
  [#364 Login5](https://github.com/devgianlu/go-librespot/issues/364) ·
  [#279 key error + Spotify's statement](https://github.com/devgianlu/go-librespot/issues/279) ·
  [#317 PlayPlay](https://github.com/devgianlu/go-librespot/issues/317) ·
  [Volumio forum post](https://community.volumio.com/t/2026-spotify-plugin/77605/30)
- C#: [tune-shuttle / librespot-dotnet](https://github.com/dasMulli/tune-shuttle/tree/main/librespot-dotnet) ·
  [WaveeMusic](https://github.com/christosk92/WaveeMusic) · [NVorbis](https://github.com/NVorbis/NVorbis) ·
  [librespot-java](https://github.com/librespot-org/librespot-java)
- Samsung: [media specifications (music table)](https://developer.samsung.com/smarttv/develop/specifications/media-specifications.html) ·
  [QLED file types](https://www.samsung.com/za/support/tv-audio-video/what-file-types-does-my-samsung-qled-tv-play/) ·
  [2019 TV video specifications](https://developer.samsung.com/smarttv/develop/specifications/media-specifications/2019-tv-video-specifications.html)
- Spotify: [Lossless launch, 2025-09-10](https://newsroom.spotify.com/2025-09-10/lossless-listening-arrives-on-spotify-premium-with-a-richer-more-detailed-listening-experience/) ·
  scrape response: [The Record](https://therecord.media/spotify-disables-scraping-annas)
- This repo: `docs/research/spotify-tizen.md` (S1, §7 the WebView probe), `docs/research/tailscale-tizen.md` §1
  (no native code), `docs/research/player-tizen.md` §2 (decoders), `../NaviAndroidTV/docs/research/spotify-connect-2026-11.md`.
