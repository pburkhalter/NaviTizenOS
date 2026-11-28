# S4: Navi's player on Samsung TVs (research, 2026-11-26)

**Question (port plan S4, P12, P23, risk 3):** can the Tizen app play the library like Android's own player
(`app/player/`: platform `MediaPlayer` on the video plane, direct play / remux / transcode from the device's decoders,
the menu with Audio, Untertitel, Qualität, Geschwindigkeit, Bild, Kapitel, Folgen, Info) with
`Tizen.Multimedia.Player` on TizenFX API 5, and how does `DeviceCaps` get its facts there?

**Verdict: yes for almost everything, with three known gaps and one shift.** The API 5 player has track selection,
subtitle hooks, display modes, stream info, buffering and error events (all **verified** in the reference
assemblies). Gaps: **speed** (documented as refused for streaming, and Samsung mutes the sound at any rate other than
1×), **no HTTP headers** (the token goes in the URL, as today), **no output facts** (no display-mode, HDR or
passthrough query). Shift: **the decoders cannot be probed** (`MediaCodec` is not offered on TVs, and API 5's codec
enums have no HEVC, VP9, AV1, AC3 or E-AC3), so `DeviceCaps` becomes Samsung's spec tables per model year and panel,
chosen from the TV's own device API. Nothing blocks P12 or P23. Eleven checks on the Q60R and three on the Frame
(section 7) settle the open points in one session.

**Measured on the Q60R on 2026-11-27 (section 9):** the player works once the window is no longer switched with
`SetTransparency(true)` (that made the TV pause Navi and take the decoder away: hotfix `939ef8c`). Corrections to the
paper: speed is accepted but not usable (the owner saw and heard no 1.5×), an in-player switch between two E-AC3
tracks goes silent (audio changes restream), the 32-stream limit does not apply to the native player, embedded text
subtitles arrive through `SubtitleUpdated`, and unsupported audio tracks are simply missing from the track list.

Nothing ran on a TV (the owner has not given TV time). Legend: **verified** = read in the API 5 reference
assemblies (`.tools/nuget/packages/tizen.net.api5/5.0.0.14629`, dumped with a throwaway System.Reflection.Metadata
tool) or in Samsung's, Tizen's or Jellyfin's own pages and sources; **report** = someone else's experience (forum,
code comment); **inferred** = my conclusion; **check N** = settled by device check N in section 7.

## 1. `Tizen.Multimedia.Player` in API 5

| Need | API 5 member (verified) | Behaviour by the docs | Status |
|---|---|---|---|
| Source, display | `SetSource(new MediaUriSource(url))`; `Display = new Display(Window.Instance)` (Idle only) | „The NUI.Window.BackgroundColor must be NUI.Color.Transparent for the Display to be rendered correctly“ (TizenFX API5 `Display.cs`); a `Display` „already assigned to another player“ throws `ArgumentException` | works today (`VideoPlayer.cs`, not yet tried on a TV) |
| HTTP headers (token) | only `Cookie`, `UserAgent` (Idle) | no header API in API 5 or API 10 (Tizen player reference, verified) | token in the URL (`api_key`, as `JellyfinPlugin` does today) |
| Prepare, play, pause | `PrepareAsync()`, `Start()`, `Pause()`, `State`, `Unprepare()`, `Dispose()` | „only one video player can be played at one time“ (class remark) | works; release serially (check 11) |
| Seek | `SetPlayPositionAsync(int ms, bool accurate)`, `…NanosecondsAsync` (since 5) | accurate: „might be considerably slow“; else „the nearest keyframe position“; non-seekable content throws `InvalidOperationException` | check 6 |
| Position, duration | `GetPlayPosition()`, `StreamInfo.GetDuration()` | Ready/Playing/Paused | works |
| Audio tracks | `AudioTrackInfo`: `GetCount()`, `GetLanguageCode(i)` (ISO 639-1, „und“ → null), `Selected { get; set; }` | Ready, Playing **or** Paused (native `player_select_track` since 2.4); no codec, channels or title per track | switch while playing: check 3 |
| Text tracks (in-band) | `SubtitleTrackInfo` (same shape) | Samsung's AVPlay FAQ: internal subtitles need the TV's „Caption“ setting on (report for AVPlay, inferred for .NET) | not needed (Jellyfin lists every track) |
| External subtitles | `SetSubtitle(path)`, `ClearSubtitle()` (Idle), `SetSubtitleOffset(ms)` (Playing/Paused), event `SubtitleUpdated` (`Text`, `Duration`, on an internal thread) | „Only MicroDVD/SubViewer(*.sub), SAMI(*.smi), and SubRip(*.srt) subtitle formats are supported“; the path must be a **local file** (`File.Exists` in TizenFX) | not needed: Navi draws SRT itself (section 4) |
| Speed | `SetPlaybackRate(float)` −5…5, not 0; Ready/Playing/Paused | throws `InvalidOperationException` for „Streaming playback“; „The sound will be muted, when the playback rate is under 0.0 or over 2.0“; Samsung's .NET TV guide: „If you use the SetPlaybackRate() method to set the playback rate to a value that is not 1.0, sound is muted“ | **likely not possible** for Jellyfin streams (check 4) |
| Picture (Bild) | `DisplaySettings.Mode` = `LetterBox` / `CroppedFull` / `FullScreen` (+ `OriginalSize`, `OriginalOrFull`, `Roi`), `SetVideoRoi` (since 5) | no state restriction listed for `Mode` | while playing: check 5 |
| HLS quality | `AdaptiveVariants`: `AvailableAdaptiveVariants`, `SetMaxLimit(bandwidth, w, h)` (since 5) | „used for adaptive streaming(hls/mpeg dash) only“ | not needed: Qualität restreams with a bit rate cap like Android (`SetMaxLimit` only picks among a master playlist's variants) |
| Info facts | `StreamInfo`: `GetVideoCodec()`, `GetAudioCodec()` (free-form names from the backend; GStreamer-style in Tizen's open-source player, Samsung's unknown), `GetVideoProperties()` (fps, bit rate, size), `GetAudioProperties()` (rate, channels, bit rate); event `VideoStreamChanged` (size, fps, bit rate) | Ready/Playing/Paused | „Dekodiert“ from these; values: check 2 |
| Buffering | event `BufferingProgressChanged` (`Percent`), `BufferingTime` (pre/re-buffer ms, Idle, since 5), `GetDownloadProgress()` | „buffering status of streaming“ | whether it fires for a static HTTP file: check 2/6 |
| First frame | **none** (no `VIDEO_RENDERING_START`) | — | the first position move after `Start()` (section 4) |
| End, errors, interruptions | `PlaybackCompleted`; `ErrorOccurred` (`PlayerError`: `ConnectionFailed`, `ServiceDisconnected`, `NotSupportedFile`, `AudioCodecNotSupported` „but video can be played“, `VideoCodecNotSupported`, `SubtitleNotSupported`, `InvalidUri`, `NoSuchFile`, `DrmNotPermitted`, `SeekFailed`, `InvalidState`, `BufferSpace`, `InternalError`, `NoSpaceOnDevice`); `PlaybackInterrupted` (`ResourceConflict` only); `ResourceLimitException` | handlers run on internal threads | works; `Ui.Post` everything |
| Frame capture (trickplay) | `CaptureVideoAsync()` (feature `multimedia.raw_video`) | Samsung: not supported in the TV player class | not needed (Android has no trickplay either) |

**Newer than API 5 (not usable from our API 5 package without reflection; verified in TizenFX API6/API8/API9/API10
branches):** `AudioCodecType`, `AudioOffload`, `AudioPitch`/`AudioPitchEnabled` and `PrepareAsync(CancellationToken)`
(API 6 = Tizen 5.5), `VideoCodecType` (API 11 = Tizen 8.0), the `NotAvailableException` for audio offload (API 6);
the codec enums gained `Av1`, `Ac3`, `Eac3`, `Dts`, `Opus` in API 8 and `Hevc`, `Vp9`, `Vc1` in API 9. Pitch-kept speed
would need API 6 and still meets Samsung's mute rule: not worth a reflection path.

**Samsung-specific (verified on developer.samsung.com and in the Tizen.NET.TV NuGet references):**
- `Tizen.TV.Multimedia.Player` (derived from the plain player) adds only PlayReady DRM (`SetDrm`) and, from firmware
  5.5.2, `SetFixedMaxResolution`; its constructor's doc says „The player is allowd only for platform level signed
  applications now“, which contradicts Samsung's guide. **Use the plain `Tizen.Multimedia.Player`.**
- `Tizen.TV.Multimedia.ESPlayer` (elementary streams, what JuvoPlayer uses) is **partner-level**
  (`http://developer.samsung.com/privilege/esplay`, „SDK Support N“), and bundled native `.so` files need a Seller
  Office partner signature (Samsung's .NET TV FAQ Q3). Not available to us.
- Samsung's TizenFX module table: `Tizen.Multimedia.MediaPlayer` TV = Yes, `Tizen.Multimedia.MediaCodec` TV = **No**.
- NUI's `VideoView` (API 5) has only Play/Pause/Stop/Forward/Backward, Looping, Muted, Volume, Underlay: no tracks,
  rate or stream info. Not an alternative.
- Remote keys reach the window as NUI key names (`XF86AudioPlay`, `XF86AudioRewind`, … are handled today, untested);
  `Window.GrabKey`/`GrabKeyTopmost` exist in API 5 if a media key needs a grab (check 9).

## 2. The TVs' decoders

From Samsung's per-year spec pages (verified; the web AVPlay and the .NET player share the platform player, inferred)
and jellyfin-web's Tizen branches (what jellyfin-tizen has played for years; report). Samsung's tiers are Seller
Office model groups, not panel classes.

| | QE65Q60R (2019, Tizen 5.0, group **19TV_PREMIUM**, UHD) | QE32LS03C (2023, Tizen 7.0, group **23TV_PREMIUM3** „UHD“; the 32″ panel is FHD) |
|---|---|---|
| H.264 | BP/MP/HP, 4096×2160@30 / 3840×2160@60, 60 Mbit/s; „UHD: Level 5.1“ (jellyfin-web asks 5.2 for apps on 5.0+) | 4096×2160@60, 1080p@120, 60 Mbit/s; FHD level 4.2, UHD 5.1 |
| HEVC | Main, Main 10, 4096×2160@60, 80 Mbit/s, level 5.1; „Supported only for MKV/MP4/TS containers“ | 3840×2160@120, 80 Mbit/s, level 5.2; the page says only „Main“ for PREMIUM3 (Main 10 for every other 2023 group: almost certainly a page error, check F2) |
| VP9 | Profile 0/2, 3840×2160@60, 80 Mbit/s, listed under WebM only (MKV: check 2) | the same |
| AV1 | **no** (no row in any 2019 table) | 3840×2160@120, 40 Mbit/s (MKV/MP4/WebM) |
| MPEG-2, VC-1, MPEG-4 ASP | 1080p@60, 20 Mbit/s (VC-1 AP L4 not; GMC 2+ not) | the same |
| HDR | not on the video pages; HDR10/HDR10+/HLG only in the adaptive-streaming guide; jellyfin-web treats every Tizen as HDR10 + HLG, never Dolby Vision; the HDR badge: check 2 | the same; whether the FHD Frame does HDR: check F2 |
| Dolby Vision | none (jellyfin-web: „Tizen TV does not support Dolby Vision at all, but it can safely play the HDR fallback“) | none |
| Audio decoded | AC-3, DD+ („5.1 channel supported“), AAC, HE-AAC, MP3, LPCM, Opus, Vorbis („5.1“), WMA, MPEG-H, AC-4 | AC3, DD+, AAC, HE-AAC, MP3, LPCM, Opus, Vorbis, WMA, AC-4 |
| DTS | **no**: „The DTS Audio codec is not supported on 2019 TVs“ | **no**: „not supported since 2023 TV models running Tizen 7.0“ |
| TrueHD, Atmos | TrueHD in no list (no); DD+ JOC not mentioned (plays as DD+, inferred) | the same |
| FLAC in video | not in the video tables (music only); jellyfin-web: „FLAC audio in video plays with a delay on Tizen“ | the same |
| Opus | jellyfin-web: „On Tizen 3/4/5, OPUS is supported only in MKV/WebM“ | MKV/WebM (MP4 „appears“ to work on 6+, report) |
| Containers | AVI, MKV, ASF, MP4, 3GP, MOV, FLV, VRO, VOB, PS, TS, WebM; jellyfin-web: more than 32 streams in a file fail below Tizen 6.5 | the same (no stream limit) |
| HLS | v7; jellyfin-web remuxes into **MPEG-TS with HEVC** on Tizen (unlike Android's box: H.264 only); fMP4 HLS from 5.0, opt-in there | the same |
| Subtitles (player's own) | external SRT/SMI/SUB from a local file; AVPlay also SAMI, SMPTE-TT, WebVTT | the same |
| Panel, OS | 3840×2160, 1920×1080 graphics plane (Samsung: app resolution „1920x1080 (All models)“) | 1920×1080; „from the 2023 lineup onwards will support OS Upgrade“: it may run Tizen 8+ later, the decoders stay 2023's |

The 32″ Frame's FHD panel is from Samsung's product line, not from the spec pages (which list LS03C only under the
UHD group); check F1 reads its `resolution`.

Passthrough over ARC/eARC is not Navi's concern on a TV: the TV decodes AC3/E-AC3 itself and forwards to a soundbar
by its own sound output settings, which no API 5 call reads (inferred from the API surface). DTS cannot be passed
through either: Samsung's support pages say DTS „is only available on models released before 2018“ (report). So the
TV takes 5.1 Dolby (`MaxAudioChannels` 6, like jellyfin-web) and DTS/TrueHD sources are transcoded by the server to
AC3 5.1 (Android's `hlsAudio` order with 5.1 already does that).

## 3. `DeviceCaps` → `PlaybackDevice` → Jellyfin profile on Tizen

**Facts, read once per process on a worker (P23 `DeviceProbe`):**
- The TV's own device API `http://127.0.0.1:8001/api/v2/` (the Samsung plugin and `ApiStore` already read
  `device.ip`/`developerIP` from it): `device.model` (a code like „19_…_UHD“: year and panel, inferred from Samsung's
  model codes), `device.modelName` („QE65Q60RATXZG“), `device.resolution` („3840x2160“). Which fields the Q60R and the
  Frame return: check 1.
- `Tizen.System.Information.TryGetValue<string>("http://tizen.org/feature/platform.version", out v)` („5.0“),
  `http://tizen.org/system/model_name`, `http://tizen.org/system/build.string` (verified key names; Samsung's values:
  check 1). Platform version → year (4.0 2018, 5.0 2019, 5.5 2020, 6.0 2021, 6.5 2022, 7.0 2023) only as a fallback,
  because OS upgrades from 2023 on break it.
- No runtime codec probe: `MediaCodec` is not offered on TVs and API 5's `MediaFormatVideoMimeType` /
  `MediaFormatAudioMimeType` cannot even name HEVC, VP9, AV1, AC3 or E-AC3 (verified). `AudioManager.GetConnectedDevices()`
  lists device types (Hdmi among them) but no formats; what it returns on a TV: check 1.

**Tables (P12, data):** one base table per Samsung generation, then the panel cap, then what check 2 changes.
- **2019 UHD base** (the Q60R's row, also for older and unknown TVs): h264 (high|main|baseline|constrained baseline;
  3840×2160; level 51), hevc (main|main 10; 3840×2160; 10-bit; level 153; containers mkv/mp4/ts), vp9 (profile
  0|profile 2; 3840×2160; 10-bit; webm, mkv after check 2), mpeg2video and vc1 (1920×1080; MPEG-4 ASP is in Samsung's
  table, but jellyfin-web says „New Samsung TV don't support XviD/DivX“: left to the server). Audio aac, mp3, ac3,
  eac3, mp2, vorbis, opus, pcm_s16le, pcm_s24le; no dts, truehd, flac. HDR hdr10, hdr10plus, hlg (`videoRanges` then adds the DOVI fallbacks as on Android). Max
  bit rate 60 Mbit/s (Android's „Automatisch“; the decoders take 80, the TV's network link may not: inferred), 6
  audio channels, `MaxStreams` 32.
- **2020+**: + av1 (main; 3840×2160; 10-bit). **2022+ (Tizen 6.5)**: no stream limit. **2023+**: hevc level 156.
- **FHD panel** (resolution 1920×1080, e.g. the 32″ Frame): every codec capped at 1920×1080, 40 Mbit/s, until check F2
  shows the decoder takes 4K (jellyfin-web caps FHD Tizen panels at 20 Mbit/s).
- Name „Navi (Samsung QE65Q60RATXZG)“; `Summary` one `/diag` line like Android's log.

**The Jellyfin profile on Tizen differs from Android's in three device facts that today live inside Android's
`JfPlayback` as constants (Android's MatroskaExtractor and NuPlayer facts):**
1. **What a container carries** (`containerAudio`): on Tizen MKV takes ac3/eac3 (so the E-AC3 MKV that made Android
   remux plays directly), opus only in mkv/webm, no flac in any video container, pcm in mkv/mp4/ts.
2. **HLS video codecs** (`HLS_VIDEO_DEFAULT` = h264 on Android): Tizen takes h264 and hevc in MPEG-TS.
3. **At most 32 streams** in a file below Tizen 6.5 (a `ContainerProfiles` condition `NumStreams` ≤ 32, as jellyfin-web
   sends).

**Request to P02/P08 (contract):** give `PlaybackDevice` three optional members so the plugin stays platform-free and
Android keeps its behaviour by passing nothing: `ContainerAudio` (container → audio codecs; null = the plugin's
table), `HlsVideoCodecs` (null = h264; the existing config `plugins.jellyfin.hlsVideoCodecs` still overrides),
`MaxStreams` (0 = none). The rest of Android's profile code (codec conditions, `videoRanges`, subtitle profiles, the
fallback ladder, `tokenInUrl = true`) applies unchanged.

**C# shapes.** P12, `src/Navi.Core/Player/DeviceCaps.cs` (no Tizen API; CoreCheck-tested):

```csharp
/// What one TV is (P23's DeviceProbe reads it once): the TV API's device fields and the platform version.
public sealed class DeviceFacts
{
    public string Model = "", ModelName = "", Platform = "";
    public int PanelWidth, PanelHeight;   // 0 = unknown
    public int Year;                      // from Model ("19_…"), else from Platform; 0 = unknown
    public static DeviceFacts Parse(string apiV2Json, string platformVersion);
}

/// One generation's decoders as Samsung documents them (docs/research/player-tizen.md), as data.
public sealed class TvCodecs
{
    public string Id;                                          // "2019-uhd", "2023-uhd", …
    public IReadOnlyList<VideoCodecCaps> Video;                // P02's VideoCodecCaps: size, 10-bit, profiles, level
    public IReadOnlyCollection<string> Audio, Containers, HlsVideo, Hdr;
    public IReadOnlyDictionary<string, string[]> ContainerAudio;
    public int MaxBitrate, MaxStreams;
}

public static class DeviceCaps
{
    public static TvCodecs For(DeviceFacts f);                 // generation by year, then the FHD cap
    public static PlaybackDevice Build(DeviceFacts f);         // cached per process; Summary for /diag
    public static OutputFacts Output(DeviceFacts f);           // panel size and HDR types; refresh rate 0, passthrough empty
    public static string Summary { get; }
}
```

P23, `src/Navi/Player/DeviceProbe.cs` (Tizen): `static Task<DeviceFacts> Read()` — the `/api/v2/` GET (3 s
timeout, control characters stripped as `LocalServer.DeveloperIp` does) and the `Information` keys, once, from
`Player.Warm` 5 s after start like Android; on failure `DeviceFacts` with only `Platform`, which yields the 2019 table
(the weakest TV) at 1920×1080.

## 4. The engine behind P12's `PlaybackSession`

Android's `Engine` speaks `MediaPlayer` (track type ints, `onInfo(what)`, headers). P12 should define the interface
in platform terms so `TizenEngine` (P23) and the CoreCheck fakes implement it:

```csharp
public interface IEngine
{
    IEngineEvents Events { set; }
    void Open(string url);                 // the token travels in the URL: Tizen has no header API
    void Prepare();                        // OnPrepared or OnError follows
    void Start(); void Pause();
    void SeekTo(long ms);                  // OnSeekComplete; throws when not seekable
    long Position { get; }                 // throws in a state without one
    long Duration { get; }
    int Count(TrackKind k);                // audio / text, per kind, in the file's order
    string Language(TrackKind k, int i);   // ISO 639-1 or null
    int Selected(TrackKind k);
    void Select(TrackKind k, int i);       // throws when the platform refuses it now (→ restream)
    void SetSpeed(float speed);            // throws NotSupportedException when refused (→ the menu hides the speed)
    void SetFit(Fit fit);                  // throws when it needs a new prepare (→ restream from the position)
    void Release();                        // queued on the serial release thread (Android's Releases)
}
public interface IEngineEvents
{
    void OnPrepared(); void OnError(EngineError kind, string code);
    void OnBuffering(bool on); void OnFirstFrame(); void OnSeekComplete(); void OnCompleted(); void OnInterrupted();
    void OnVideoSize(int w, int h); void OnTimedText(string text);
}
```

`TizenEngine` mapping (inferred from the API, details by checks 2, 6, 7): `OnPrepared` = `PrepareAsync` done; first
frame = the first `GetPlayPosition()` that moved after `Start()` (polled every 100 ms, only until it moves);
buffering = `BufferingProgressChanged` below 100 → on, 100 → off; seek complete = the seek task done; errors:
`ConnectionFailed`/`ServiceDisconnected` → network, `NotSupportedFile`/`VideoCodecNotSupported` → format,
`AudioCodecNotSupported` → format (the fallback ladder's REMUX/TRANSCODE, like Android's missing audio track),
`InvalidUri` → open, `DrmNotPermitted` → denied, `NoSuchFile` → missing, the rest → unknown; `PlaybackInterrupted` →
interrupted (stop and report, as the app's pause does today). Android's missing-track check at prepare works with
`AudioTrackInfo.GetCount()`. Audio index mapping: the server's audio streams in file order ↔ the player's audio
indices 0…n−1, cross-checked by language (check 3). All events arrive on internal threads → `Ui.Post`, then the
session's single-thread rules hold.

**Subtitles stay Navi's**, exactly as on Android: the server's SRT per text track (`PlaybackSource.subtitles`),
fetched on pick, parsed and timed by Core's `Subtitles`/`SubtitleController` against `GetPlayPosition()`, delay and
look applied by Navi; picture subtitles burnt in by the server. No local files, no `SetSubtitle`. The native path
(`SetSubtitle` on a downloaded .srt + `SubtitleUpdated` + `SetSubtitleOffset`) is a fallback nobody needs today.

## 5. The overlay over the video plane

**How it works (today's `VideoPlayer` + `App.cs`, verified in code; the plane model is inferred from the docs):** the
player draws into the TV's video plane (decoded and scaled by the TV's hardware, the player running in the platform's
media service: `ServiceDisconnected` = „Socket connection lost“); the window turns transparent
(`BackgroundColor` (0,0,0,0); **not** `SetTransparency(true)`, see section 9), the app hides its backdrop, pages, clock and fairy and stops
the frame loop; the overlay is a layer on the 1920×1080 graphics plane, which the TV mixes over the 4K video per pixel.

**What Android's menu needs:** the control bar (13 round buttons), one list panel of up to ≈ 12 rows (Untertitel:
Aus, the tracks, Grösse, Hintergrund, Position, Verzögerung), a card strip of 5½ stills (Kapitel, Folgen; ±6 loaded
around the focus), Info (≈ 12 label/value rows, refreshed every 2 s), the progress row (time text and knob every
second while the chrome shows), the subtitle line (outline, shadow or a box per line), a spinner while loading.

**Known limits and risks:**
- **Blending of soft edges** (the rim's glow, the Lichtsaum, the panel `#101d39cc`, the shade bands) over video:
  premultiplied vs straight alpha between DALi and the TV's mixer can give dark or bright fringes (inferred; check 8).
- **Video smoothness while the UI animates:** decoding and scaling do not touch our GPU work (inferred), but the
  Q60R's CPU is shared by the player service's demuxer (up to 80 Mbit/s over HTTP), .NET and DALi; a card with texts
  already costs 20–30 ms there (measured 2026-11-21). Check 8 watches the video while panels open and the fairy flies.
- **Stills:** remote pictures only through `ImageCache` at card size (Jellyfin's `maxWidth`), never full-size (30–40
  ms per local full-size cover, measured).
- **HDR video under an SDR UI:** the TV maps the graphics plane; whether the design's colours hold over HDR10 (check 8).

**Keeping it cheap (rules for P23; they keep Android's rule „nothing of a panel runs while it is closed“ and add the
Q60R's text cost):**
1. Nothing renders while the chrome is hidden: no loop, no timer but the cue edges and the session's 5 s stall look;
   DALi redraws only on change.
2. The player screen is built once per player while the first stream prepares (the UI is idle then; check 2 says
   for how long): the bar, one panel with a pool of 12 rows, the Info's 12 rows, the strip's 8 cards (rebound while
   it scrolls: a season of 20 episodes built as cards on open would cost ≈ 0.5 s at the measured card cost), two
   subtitle lines. Opening a panel rebinds texts (set only on change) and shows it; S3's label numbers decide whether
   a rebind is spread over calm frames. Closing hides it and drops its stills.
3. The progress row: fixed-size labels, `Text` only when the string changes (once a second), the fill and knob as
   size/position writes; Info rows rewrite only changed values.
4. Fades: one `Opacity` on the overlay layer (150–200 ms); no endless animation over a playing video (the spinner
   only while nothing plays).
5. Subtitles: `TextLabel` with API 5's `Outline`/`Shadow` maps (verified); „Halbtransparent“ = a 9-patch box per line
   sized from the label's natural size, set once per cue.
6. The fairy stays away in the player (today's behaviour).

## 6. Capability table

| Android player feature | Tizen (API 5) | Status | Fallback |
|---|---|---|---|
| Direct play / remux / transcode from the decoders | spec tables + `/api/v2/` facts (section 3) | works as data; tables: check 2 | conservative tables; the fallback ladder catches misses |
| Token as a header | — (Cookie, UserAgent only) | not possible | token in the URL (`tokenInUrl = true`; HLS playlists keep it: check 7) |
| Prepare, start, pause, resume, end, reports | `PrepareAsync`, `Start`, `Pause`, `PlaybackCompleted`; reports in Core | works (today's player) | — |
| First frame | — | not possible | first position move after `Start()` |
| Buffering, stall watch | `BufferingProgressChanged`; position | check 2/6 | the stall watch on the position alone |
| Seek −10/+30, resume | `SetPlayPositionAsync(ms, accurate)` | check 6 | key frame (`accurate = false`) |
| Error kinds, fallback ladder | `ErrorOccurred(PlayerError)`, `AudioTrackInfo.GetCount()` | works | — |
| Audio track in direct play | `AudioTrackInfo.Selected` while playing | check 3 | restream with the server's `AudioStreamIndex` (as for HLS on Android) |
| Track wording „Deutsch · E-AC3 · 5.1“ | the server's `MediaTrack` facts (Tizen gives only languages) | works (Core) | — |
| Text subtitles drawn by Navi, delay, look | Core's `Subtitles` on `GetPlayPosition()`; `TextLabel` Outline/Shadow | works | native `SetSubtitle` + `SubtitleUpdated` + `SetSubtitleOffset` |
| Picture subtitles | server burn-in | works | — |
| In-band text tracks (no track list) | `SubtitleTrackInfo` + `SubtitleUpdated` | not needed | — |
| Geschwindigkeit 0.5–2× | `SetPlaybackRate` | likely not possible (refused for streaming; muted ≠ 1×): check 4 | the button hidden after the first refusal (or kept with a note if it plays muted) |
| Bild: Anpassen / Füllen / Strecken | `DisplaySettings.Mode` `LetterBox` / `CroppedFull` / `FullScreen` | check 5 | set before prepare + restream from the position |
| Qualität | restream with `PlaybackDevice.WithMaxBitrate` (`AdaptiveVariants` not needed) | works | — |
| Info: method, reason, container, video, audio, bit rate | the server's `StreamFacts` (Core) | works | — |
| Info: Dekodiert | `VideoStreamChanged` / `StreamInfo.GetVideoProperties()` | check 2 | the source's size |
| Info: Ausgabe (mode, HDR) | — | not possible at runtime | the panel size and HDR types from the facts; no refresh rate |
| Info: Ton-Durchleitung | — (the TV decodes; ARC is its own setting) | not possible | a Tizen-only row text (`player.info.passthrough_tv`, `.tizen.json`) |
| Kapitel with stills, Folgen, ⏮ ⏭ | Jellyfin images via `ImageCache`; Core | works (cost: check 8) | — |
| Intro skip, next episode, resume question | Core (`Marks`) + UI | works | — |
| One decoder, releases in order | `Stop`/`Unprepare`/`Dispose` on a worker; one video player at a time | check 11 | Android's `Releases` wait (3 s) |
| Interruptions (Home, Source, standby) | `PlaybackInterrupted`, app pause | check 10 | stop and report (today) |
| Remote's own keys | NUI key names; `Window.GrabKey` | check 9 | the menu |
| HDR10 / HDR10+ / HLG | the TV's player switches the panel | check 2 | — |
| Dolby Vision | — | not possible | its HDR10/HLG/SDR base layer (`DOVIWith*`), else the server tone-maps |
| DTS, TrueHD | — | not possible | the server transcodes to AC3 5.1 |
| Library app as player (Moonfin) | the Jellyfin Tizen app takes no item | platform-specific | Navi's player only |
| Demo streams | `MediaUriSource` on Android's `tools/demo_media` server | inferred: works once the server binds the LAN (it binds 127.0.0.1) | — |

## 7. Open device checks (one session with the owner's go; the Q60R first)

**Before the session (no TV):**
- **Probe build** (scratch branch off `port/s4`, not merged): today's 0.2.0 with `/play-test` extended to
  `{"url", "op": "audio <i>" | "rate <r>" | "mode <LetterBox|CroppedFull|FullScreen>" | "seek <ms> [accurate]" | "info"
  | "panel"}`, every player event and key name with a timestamp in `/diag` (prepare ms, buffering %, first position
  move, seek ms, `VideoStreamChanged`, `PlayerError`, interruptions, `StreamInfo`, track counts and languages), and
  `GET /probe` (the `Information` keys of section 3, the `/api/v2/` fields `model`, `modelName`, `resolution`,
  `AudioManager.GetConnectedDevices()`). `"panel"` shows a test overlay: a 12-row panel `#101d39cc` with rim and
  Lichtsaum 9-patches, 6 stills, a progress row ticking every second, a subtitle line with outline, opened and closed
  10× with fades. URLs carry the token: never logged (today's rule).
- **Test items** chosen from the owner's library by their streams (no TV needed: the token of Android's
  `tools/jellyfin_check.sh` on the Mac): (a) 4K HEVC Main 10 HDR10 MKV with E-AC3 5.1 + a second audio track in
  another language + an SRT; (b) 1080p H.264 MKV with AC3 + DTS; (c) 4K HEVC MP4 with AAC; (d) VP9 profile 2 in WebM
  and in MKV; (e) MKV with FLAC or Opus; (f) an HDR10+ or HLG clip and a Dolby Vision 8.1 file (Jellyfin's test
  videos at repo.jellyfin.org can be added to the library); (g) a file with more than 32 streams if one exists. Plus
  three Jellyfin HLS URLs from PlaybackInfo with the Tizen profile of section 3: an H.264/AAC transcode, an
  HEVC/E-AC3 remux in TS, a 4 Mbit/s cap.
- **The owner:** the TV's go, Navi's install, Jellyfin's Quick Connect on the hero (the token on the TV).

**Q60R (≈ 90 min):**

| # | Steps | Expected | What we learn |
|---|---|---|---|
| 1 | `GET /probe` | model code with „19_“ and „UHD“, modelName QE65Q60R…, resolution 3840x2160, platform 5.0 | the `DeviceFacts` fields and the table choice (P12/P23) |
| 2 | Play (a)–(g) by `/play-test`; per item: picture, sound, the TV's HDR badge, prepare ms, `/diag` events and `StreamInfo` | (a)(c) play, HDR badge on (a); (b) video with sound only on AC3, DTS selected → `AudioCodecNotSupported` or silence; (d) WebM plays, MKV ?; (e) ?; DV 8.1 plays as HDR10; (g) fails? | the table switches (vp9 in MKV, flac, opus, stream limit, HDR10+/HLG), the error an unsupported track gives (fallback trigger), the codec names, whether buffering fires for a static file |
| 3 | (a) playing: `audio 1`, then `audio 0`; `info` before and after | sound changes within ≈ 1 s without a stop; `Selected` follows; languages in file order | in-player switch or restream (`Tracks.needsNewStream` on Tizen); the index mapping |
| 4 | (c) playing: `rate 1.5`, `0.5`, `2`, `1` | per the docs: `InvalidOperationException` (streaming), or muted sound | whether Geschwindigkeit exists on Tizen, and in which form |
| 5 | (a) and a 4:3 clip playing: `mode CroppedFull`, `FullScreen`, `LetterBox` | instant change, no re-prepare | Bild = a property write, or a restream |
| 6 | (a) playing: `seek` +10 s, −10 s, +30 min with accurate false and true; the same on the HLS transcode beyond its encoded part | key frame seeks ≤ 1 s; accurate slower; HLS waits for the encoder | the seek flag, the stall limits for P12 |
| 7 | The three HLS URLs (token only in the URL) | all play; the cap plays at 4 Mbit/s | `HlsVideoCodecs` h264,hevc for Tizen; the token reaches sub-playlists and segments |
| 8 | (a) playing: `panel` 10×, then once more with the fairy loop on; `/diag` frame stats and PSS | no fringes, colours right over HDR, no video judder, panel open within one frame budget | blending, prebuilt or built-on-open panels, the per-frame label budget over video |
| 9 | During playback press ⏯, ⏪, ⏩, ⏹, INFO, the colour keys and the number keys | key names in `/diag` without a grab | the remote's media keys (P23's key table), whether `GrabKey` is needed |
| 10 | During playback: Home (Smart Hub), Source, then power off and on (App Booting) | `PlaybackInterrupted` or the app's pause; Navi stops, reports STOP, comes back on Start | P23's lifecycle rules |
| 11 | Stop and start another item at once, 5×; an episode to its end (the next one starts) | each prepares; no `ResourceLimitException` | whether Android's release wait is needed |

**The Frame (later, with the wave-4 spot checks, ≈ 20 min):** F1 = check 1 (which table the 32″ FHD Frame really
follows, whether it runs Tizen 7.0 or an upgrade); F2 = check 2 with (a), (c), an AV1 item and a 4K HEVC Main 10
item (does the FHD model decode 4K and HDR?); F3 = check 8 once (the newer DALi).

## 8. What this means for P12 and P23

- **Nothing blocks either package.** P12 builds the session, prefs, subtitles, marks and `DeviceCaps` (tables of
  section 3) against `IEngine` with fakes; P23 builds `TizenEngine`, `DeviceProbe` and the screen in the preview. The
  open checks change table entries and two UI rules, not the design.
- **Decisions for the orchestrator:** (1) the three optional `PlaybackDevice` members of section 3 (P02's
  `Media.cs`, used by P08); (2) the `IEngine` shape of section 4 (per-kind tracks, no headers, refusals as
  exceptions); (3) the Tizen-specific menu rules until the checks say otherwise: Geschwindigkeit hidden after the
  first refusal, Audio restreams when `Select` is refused, „Ton-Durchleitung“ with its own text. parity.md: Player
  rows „partial“ with these notes once P23 lands.
- **Defaults until checked:** h264/hevc/vp9 (WebM only) at 4K, mpeg2/vc1 at 1080p, MPEG-4 ASP to the server, no AV1
  on 2019, no DTS/TrueHD/FLAC-in-video, opus in mkv/webm, `MaxStreams` 32, HLS h264+hevc in TS, key-frame seeks, the
  token in the URL, FHD panels capped at 1080p.

## 9. Measured on the Q60R (2026-11-27, 09:11–09:48)

The probe build (scratch branch `s4-probe` on d219591, never merged: player operations on `/play-test`, `GET /facts`,
a Quick Connect route that kept the token on the TV, a test overlay) on the Q60R; Jellyfin connected by the TV's own
Quick Connect (its own revocable device entry, authorized from the Mac); public Jellyfin test clips served from the
Mac; library items chosen by their stream facts only. The owner watched and listened for the visual and audible
items. The input could not be read (IP Control is not paired on this TV; sources go through the box) and the session
never switched it; Navi was left on Start with the hotfix installed. The Frame was skipped (not reachable).

**Facts (check 1):** `model_name` QE65Q60RATXZG, `manufacturer` Samsung, `platform.version` 5.0, `profile` tv, build
`TIZEN-5.0-TRUNK2019-MuseM-HOTFIX-RELEASE_20260727.3`, screen 1920×1080; features `multimedia.raw_video`,
`multimedia.media_codec`, `multimedia.player.stream_info` false. The TV API: `model` **„19_MUSEM_QTV“** (year
prefix, chassis, „QTV“ — no panel suffix: the panel comes from `resolution` 3840x2160), `FrameTVSupport` false.
`AudioManager`: the built-in speaker only. `MediaStreamSource`: video H264SP, audio Aac/Pcm. `MediaCodec`:
`PlatformNotSupportedException`. `Tizen.System.ProcessMemoryUsage`: `UnauthorizedAccessException` (PSS needs
another source for the debug overlay).

**The window (blocker, fixed):** with `Window.SetTransparency(true)` (today's `VideoPlayer` path) the TV paused Navi
and sent `PlaybackInterrupted(ResourceConflict)` 70–280 ms after `Start()`, for a 4K HEVC and a 1080p H.264 clip
alike; the owner saw the picture for about a second. With only the transparent `BackgroundColor` every stream below
played and Navi stayed in front; the owner saw the picture and heard the sound. Hotfix `939ef8c` (branch
`hotfix/player-window` on 338fa57, installed 09:48; self-check: an H.264 clip played, Navi still in front after 13 s,
no pause or error).

| Stream (direct play unless noted) | Result |
|---|---|
| HEVC Main 10 HDR10 1080p MKV, E-AC3 5.1 ×2 + AAC ×2, 3 SRT | plays; prepare 1.1 s; 4 audio and 3 text tracks with ISO 639-1 codes |
| HEVC Main 10 4K SDR MKV, E-AC3 · Dolby Vision 8.1 1080p MKV · 4K HEVC HDR10 60 fps MP4, 40 Mbit/s · 4K DV 8.1 MP4 · H.264 MP4 | play (the owner: no HDR badge noticed on the HDR10 episode; the 4K HDR10 clip „sieht heller aus“) |
| H.264 MKV, AC3 + DTS | plays the AC3; **the DTS track is not in the player's list** |
| HEVC MKV, TrueHD + AC3 + PGS | plays the AC3; TrueHD and the PGS tracks are not in the lists |
| DTS-only MKV | `ErrorOccurred(AudioCodecNotSupported)` right after prepare |
| HEVC MKV, FLAC + Opus + AC3 + AAC | plays; all 6 tracks listed, FLAC selected and reported (its sound not checked); `StreamInfo` says 1920×1088 for this 1080p file |
| VC-1 Advanced (L3) MKV, 40 Mbit/s | plays |
| H.264 MKV with 33 streams | plays (28 text tracks listed): **no 32-stream limit** in the native player |
| AV1 1080p MP4 · Dolby Vision 5 MP4 | fail in prepare with **-26472440**, a code not in `PlayerError` (map it to „format“) |
| HLS from Jellyfin 12.4 (TS profile, token only in the URL): HEVC + E-AC3 remux · H.264/AAC transcode · 4 Mbit/s cap | all play; `AdaptiveVariants` lists the one variant; `SubtitleTrackInfo` throws for HLS. The server keeps the token in the master, variant and every segment URL (checked from the Mac) |
| 6 streams started back to back without waiting for the release | all prepared (0.5–0.9 s), no `ResourceLimitException` |

| Check | Result |
|---|---|
| Start | prepare 0.2–1.4 s; the first position move 40–1220 ms after `Start()` (the first-frame stand-in works) |
| Audio switch while playing (check 3) | `Selected` accepted in ≈ 180 ms and `StreamInfo` follows (E-AC3 5.1 ↔ AAC 2 ch); **the owner: German stereo worked, English E-AC3 5.1 stayed silent** — a switch between the two E-AC3 tracks does not reach the speaker. Audio changes restream until a re-check |
| Embedded text subtitles | `SubtitleTrackInfo.Selected` + `SubtitleUpdated` deliver every cue's text and duration (no „Caption“ setting needed); empty events at seeks |
| Speed (check 4) | `SetPlaybackRate(1.5)` accepted on HTTP direct play (≈ 0.6 s, then ≈ 3.4 s rebuffering) and the position advanced 1.5× (12.2 s in 8 s), but **the owner saw nothing faster and heard a silent step**: not usable, Geschwindigkeit hidden |
| Picture (check 5) | `LetterBox` / `FullScreen` / `CroppedFull` while playing in ≤ 1 ms; the owner: the picture changed each time. `Roi` accepted |
| Seeks (check 6) | ≈ 3.3 s on a direct-play MKV (a 0 → 100 % buffering run), 1.9 s on HLS; `accurate` made no difference; landing within ≈ 1–4 s of the target |
| Buffering | `BufferingProgressChanged` runs of ≈ 100 events from 0 % to 100 % around seeks and speed changes, a short one at the start |
| Overlay (check 8) over the HDR episode: a 12-row panel `#101d39cc`, focus 9-patch, halo, scrim, 6 masked stills, progress ticking, outlined subtitle line; 10 fades of 180 ms | built in 43 ms; rebinding 24 labels 0.5–0.6 ms (max 0.8); a 16 ms UI timer's gaps p50 15, p99 54–62, max 281 ms (first run) / 78 ms; 10 of ≈ 765 gaps over 40 ms. The owner's visual verdict was not taken (session ended) |
| Keys (check 9) | volume up/down and Back reach the window; the media keys were not checked |
| A green stripe at the bottom | only in one episode, direct and transcoded alike: part of that source's own picture (the owner); not reproduced with other files |

**Not done (next TV time):** the media keys and Home (check 10), the overlay's look over HDR, FLAC's sound, a clean
re-check of speed with sound, an audio switch between two tracks of different codecs vs. the same codec, the Frame
(F1–F3). Added with the port of Android 6ef6b79: whether the video plane keeps a released player's last frame (an
episode played to its end while the next one loads, another item started from the API, a fallback, an item that fails:
the shutter must show black under the poster or error, never the old picture, and a track change must keep the
picture without a black flash).

**What changes for P12/P23:** (1) never `SetTransparency(true)` (done in `939ef8c`); (2) `DeviceCaps`: no
`MaxStreams` for the Q60R (the request in section 3 shrinks to `ContainerAudio` and `HlsVideoCodecs`), the year from
the `model` prefix and the panel from `resolution`; AV1 and DV 5 out, as tabled; (3) the engine maps the server's
audio tracks to the player's by the codecs the TV plays (unsupported tracks are missing from its list), and maps
-26472440 to a format error (fallback ladder); (4) Audio restreams on Tizen (`Tracks.needsNewStream` true) and
Geschwindigkeit is hidden; (5) for direct play, embedded text subtitles may come from `SubtitleUpdated` instead of the
server's SRT (no extraction wait) — Navi still draws them; (6) the overlay's build and rebind costs are small; panels
need no pooling for text cost alone.

## Sources (fetched 2026-11-26)

- Samsung: [2019 TV video specifications](https://developer.samsung.com/smarttv/develop/specifications/media-specifications/2019-tv-video-specifications.html),
  [2023 TV video specifications](https://developer.samsung.com/smarttv/develop/specifications/media-specifications/2023-tv-video-specifications.html),
  [media specifications](https://developer.samsung.com/smarttv/develop/specifications/media-specifications.html),
  [general specifications](https://developer.samsung.com/smarttv/develop/specifications/general-specifications.html),
  [TV model groups](https://developer.samsung.com/smarttv/develop/specifications/tv-model-groups.html),
  [.NET TV multimedia guide](https://developer.samsung.com/smarttv/develop/tizen-net-tv/guides/multimedia.html),
  [JuvoPlayer](https://developer.samsung.com/smarttv/develop/tizen-net-tv/extension-libraries/juvoplayer.html),
  [Tizen .NET TV FAQ](https://developer.samsung.com/smarttv/develop/faq/tizen-net-tv.html),
  [multimedia FAQ](https://developer.samsung.com/smarttv/develop/faq/multimedia.html),
  [TizenFX module support](https://developer.samsung.com/smarttv/develop/api-references/tizenfx-api-references.html),
  [Tizen.TV.Multimedia Player](https://developer.samsung.com/smarttv/develop/api-references/tizenfx-tv-api-references/tizen.tv.multimedia/player-class.html),
  [ESPlayer](https://developer.samsung.com/smarttv/develop/api-references/tizenfx-tv-api-references/tizen.tv.multimedia/esplayer-class.html),
  [AVPlay](https://developer.samsung.com/smarttv/develop/api-references/samsung-product-api-references/avplay-api.html),
  [adaptive streaming](https://developer.samsung.com/smarttv/develop/guides/multimedia/adaptive-streaming.html),
  [subtitles](https://developer.samsung.com/smarttv/develop/guides/multimedia/subtitles.html);
  the [Tizen.NET.TV](https://www.nuget.org/packages/Tizen.NET.TV) reference XML (5.5.0.4997532, 6.6.0.5599517).
- Tizen: [TizenFX API5 player sources](https://github.com/Samsung/TizenFX/tree/API5/src/Tizen.Multimedia.MediaPlayer/Player)
  (and API6/API8/API9/API10), [tizen-docs](https://github.com/Samsung/tizen-docs) (native player reference
  iot-headed/5.0 and common/10.0; the system-information key list; docs.tizen.org now redirects to samsungtizenos.com).
- Jellyfin: [browserDeviceProfile.js](https://github.com/jellyfin/jellyfin-web/blob/master/src/scripts/browserDeviceProfile.js)
  (master 8022a5dbe8; release-10.10.z/10.11.z/12.z compared), [jellyfin-tizen](https://github.com/jellyfin/jellyfin-tizen)
  (`tizen.js`: `enableMkvProgressive: false, enableSsaRender: true`), the server's `StreamBuilder.GetSubtitleProfile`.
- Local: the API 5 reference assemblies (`Tizen.Multimedia.MediaPlayer`, `Tizen.Multimedia`, `Tizen.Multimedia.MediaCodec`,
  `Tizen.System.Information`, `Tizen.NUI`), this repo's `VideoPlayer.cs`, `App.cs`, `JellyfinPlugin.cs`, and Android's
  `player/` and `plugins/jellyfin/JfPlayback.kt` at 66a65fa.
