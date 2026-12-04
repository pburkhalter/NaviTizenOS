# Port plan: NaviTizenTV becomes identical to NaviAndroidTV (2026-11-26)

Owner, 2026-11-26: „das Tizen-App soll nachher identisch zum Android-App sein“. The gap inventory is
**`docs/parity.md`** (every feature with its status and the package that closes it, „→ Pxx“). This plan is what the
orchestrator hands out: the target architecture (section 1), the work packages (2), the waves (3), the risks (4) and
the decisions the owner has to make (5). Section 6 lists the Android reference states the packages verify against.

Base: Android `66a65fa` (since 2026-11-26 evening `02038c6`: the 14 fixes from the reference run — translate from Android's current main) (≈ 49.6k lines Kotlin incl. tests: app 37k, `:core` 1.6k, plugins 9k), Tizen `c06dc8f`
(≈ 13k lines C#). The packages below add up to ≈ 65k lines of C# written or reworked including the ported checks
(≈ 45–55k of product code); ≈ 9k of today's code survive reworked.

Decisions this plan is built on (orchestrator, 2026-11-26):
1. **Mirror Android's structure.** Every Android file/class gets a C# counterpart with the same name and
   responsibility; the port is a translation. Non-UI logic goes into `src/Navi.Core` (netstandard2.0, tested on the Mac
   in `tests/CoreCheck`/`tests/ApiCheck`); UI into `src/Navi`.
2. **Units:** Android dp × 2 = Tizen px, sp × 2 = `PixelSize` (UI plane 1920 × 1080 on both).
3. **API 5:** no `CornerRadius`, no canvas; rounded shapes, rims and glows are generated 9-patch PNGs (`tools/assets`)
   or alpha masks; nothing newer than API 5 without a runtime check. Tizen's performance rules stay (`Ui.Animate`/`Keep`,
   no NUI value objects per frame, rows built in calm frames, pictures only through `ImageCache`, `Ui.DisposeTree`).
4. **Tizen-only parts stay:** the NaviBox plugin (box as service hub per capability), per-TV inputs, App Booting, the
   background service as API host (port 8770), the developer `LocalServer` (8765).
5. **Verification:** CoreCheck/ApiCheck for Core code; for UI, shots of the Mac preview (`port/preview`, de4b4b2: an
   API 5 stand-in under `tools/preview/Nui/` that runs the real `src/Navi` on .NET 8 on 127.0.0.1:8765; see 0.5) next to
   Android's reference shots with demo data in `build/android-ref/` (`manifest.json` says how each state
   is reached).
6. Platform-specific is decided per item in parity.md; possible-but-costly items are **later**.

## 0. Rules for every package

### 0.1 Translating Kotlin to C#

| Kotlin (Android) | C# (Tizen) |
|---|---|
| file `x/Foo.kt`, class `Foo` | `Foo.cs`, class `Foo` in the folder of the mapping table (1.3); one Android file → one C# file unless C# needs a split (partial class) |
| `interface MediaLibrary` | `interface IMediaLibrary`; members PascalCase; JSON, config keys, API paths and i18n keys keep their exact strings |
| interface methods with defaults | interface + abstract base class with Android's defaults (`MediaLibraryBase`): netstandard2.0 has no default interface members |
| `object X` | `static class X` (or a singleton where it holds state per process) |
| `data class` / `sealed class` / `enum class A { MOVIE }` | `sealed class` with a `With…` copy method / abstract base + subclasses / `enum A { Movie }` (wire names via an explicit map) |
| blocking call on `Bg.io` | `Task<T>` method, `async`/`ConfigureAwait(false)` in Core; the answer reaches the UI through `Bg.Main` (UI: `Ui.Post`; service: a serial dispatcher thread) |
| `Bg.onMain` (blocking, 3 s) | `Bg.OnMain` with the same timeout and drop rule |
| `JSONObject`, `optString` … | `Navi.Core.Json` (Dictionary/List) and P02's opt helpers (same semantics: missing = default, JSON null = null) |
| `t("key", a)` | `T("key", a)`; literal keys only (the key check greps literals) |
| `Handler.postDelayed`, `Choreographer` | `Ui.Later` / a NUI `Timer`; the fairy's frame loop |
| custom `onDraw` | composed NUI views (ImageView with 9-patch/mask, TextLabel, GradientVisual) built once, changed by properties; cached texts like `Fitted`/`Ellipsized` become labels whose `Text` is set only on change |
| text placed on a baseline (`y` = baseline) | label top = baseline − ascent(PixelSize) of the shipped font (formula from spike S3) |
| Android focus search, `nextFocus*` | `FocusFinder` (P04: Android's beam/nearest rules on rectangles) + explicit neighbours per item |
| JUnit test class `FooTest` | `tests/CoreCheck/FooChecks.cs` (`static class FooChecks` with `Run()`), the same case names as comments; ApiCheck likewise |

### 0.2 Where code goes

- `src/Navi.Core` (netstandard2.0, no Tizen API, no new dependencies): contracts, plugins, config, repositories, demo
  data, summaries, settings model, navigation model, design tokens, player logic, API. It runs in both processes and on
  the Mac.
- `src/Navi` (tizen50): views, pages, the fairy, the player's screen and engine, Tizen probes (codecs, apps, system
  locale), `LocalServer`.
- `src/NaviService`: hosts the API and phone page with its own `PluginRegistry` and repositories (blocking variants);
  screen work goes to the UI by AppControl (raises Navi) or MessagePort (`navi.ui`, plus a reply port from P28 on).

### 0.3 Shared files (hot spots) and who may touch them

| File(s) | Rule |
|---|---|
| `src/Navi/res/i18n/<lang>.json` | **Generated** by `tools/i18n_sync.py` from Android's bundles (P00); never edited by hand. Re-run the tool when Android adds keys |
| `src/Navi/res/i18n/<lang>.tizen.json` | Tizen-only keys (P00 moves today's 75 there); any package may add a key in sorted position, in both languages |
| `src/Navi.Core/Config/*.cs` (partial class `Config`, one file per area) | P01 writes every v6 key; later packages only read. A missing accessor goes into its area file and is named in the package report |
| `src/Navi.Core/Core/{Plugin,Capabilities,Media,Library}.cs` | P02 translates Android's contracts whole; frozen afterwards. A change goes through the orchestrator |
| `src/Navi.Core/PluginRegistry.cs` | P02; P06 fills the demo hook from its own file (`PluginRegistry.Demo = new DemoProvider()`); plugin packages never edit it |
| `src/Navi/App.cs`, `src/Navi/Host/*` | P10; afterwards only through PageHost, `Host/Commands.cs` (P28) and the `Subpages` table |
| `Ui/Pages/PageKit.cs` (the page table) | P10 writes the final table (every page key → its class) and a placeholder file per class; each page package replaces **its own file** wholesale (P18 replaces `PageKit.cs` itself) |
| `tools/assets/specs/<area>.py`, `src/Navi/res/images/<area>_*` | one spec file per area (P00 splits `gen.py`); a package runs `gen.py --only <area>` so other areas' PNGs stay untouched |
| `tests/CoreCheck/*Checks.cs`, `tests/ApiCheck/*Checks.cs` | one file per package; the runner discovers them (P00); nobody edits `Program.cs` after P00 |
| `src/Navi/LocalServer.cs` | P10 (`POST /navigate`: the API's navigate body for the preview, wave 3), P28 (`/navigate`'s full arguments, the admin-token route), P29; developer-only routes |
| `src/NaviService/Service.cs` | P02 (adapt), P13 (repositories in the service), P28 (UI requests with replies): different waves |
| `docs/parity.md` | each package updates the rows that name it; `docs/api.md` (Tizen): P13, P28; `CLAUDE.md`: the orchestrator at wave ends, P30 at the end |
| the preview's NUI stub (`tools/preview/Nui/`) | a package that uses an NUI member the stub lacks adds it in the area's file (`NUI/View.cs`, `NUI/Controls.cs` for ImageView/TextLabel, `NUI/Window.cs` for Window/Layer/Key, `NUI/Animation.cs`, `NUI/Values.cs`, `NUI/Properties.cs`, `NUI/Timer.cs`, `Applications/`, `Multimedia/`) with API 5's exact signature (SurfaceCheck fails the build otherwise; `SurfaceCheck.dll dump <ref-dir> <Type>` prints the real one) and names it in its report |
| `src/Navi/Scene.cs`, `tools/shot.py` (what a shot can draw) | shared with the TV path. P03 adds what the pages need beyond today's export (a view's `Background` map incl. `GradientVisual`, an image's `PixelArea`); later packages extend only for a visual of their own and name it |

### 0.4 Definition of done (every package)

1. `scripts/check.sh` green (P00): Release build of `src/Navi` (tpk), CoreCheck, ApiCheck, `tools/i18n_sync.py --check`.
2. The Android tests named in the package are translated case by case; the report gives the count.
3. UI packages: preview shots (0.5) of the states listed in the package (section 6; the manifest's ids win where they
   differ) next to the Android reference — same elements, texts, order and focus; positions within ±4 px at 1920 × 1080
   (texts may differ in width if the TV font is used, see decision 3); the fairy's position is ignored (she is on and
   moving in the references); a contact sheet path in the report.
4. Performance rules of Tizen's CLAUDE.md kept; anything built per key or per frame is named in the report.
5. parity.md rows of the package updated (same / partial with what is left).
6. No contact with the box or the TVs unless the owner said so for that package; device checks the package could not
   do are listed as „open device checks“.
7. Work on a branch `port/<id>` (own worktree); the orchestrator merges. No pushes.

### 0.5 The Mac preview (from `port/preview`, de4b4b2)

- `scripts/preview.sh start [--fresh] [--no-build]` builds `tools/preview/Preview.csproj` (`src/Navi` for .NET 8 with
  `PREVIEW` defined), runs SurfaceCheck (every stand-in signature = API 5) and starts the app in the background on
  127.0.0.1:8765, waiting for `/diag`; `stop | status | log`; `launch | away` = resume / pause.
- A state: `curl -X POST 127.0.0.1:8765/config -d '{"ui":{"demo":true,…}}'` (LocalServer deep-merges everything but
  `plugins` and `services`), then `scripts/preview.sh stop && scripts/preview.sh start --no-build` (pages read the
  config when they are built; the data folder stays, `--fresh` empties data and cache), then
  `scripts/preview.sh key right right ok` (DALi names or left/right/up/down/ok/back, 0.3 s apart = `POST /key/<name>`).
  Once a page follows config changes live (P10 on), the restart is not needed.
- A shot: `scripts/preview.sh shot out.png` (= `python3 -I tools/shot.py 127.0.0.1 out.png`; the port is always 8765).
  It draws what `Scene.cs` exports: geometry, pivot, scale, rotation, opacity, clip, background colour, images with
  mask (9-patch by file name), texts (size, colour, bold, alignment, multi-line). A visual it does not export is not in
  the shot (see the `Scene.cs` row in 0.3).
- Data lives in `build/preview/apps/ch.pburkhalter.navi/data`: never put tokens there. The process reaches loopback only
  (demo data, the `tools/demo_media` server on the Mac).
- Missing in the stand-in today (add with the package that first needs it): `View.Background` as a property map (P03,
  for gradients), `AnimateBetween`/`AnimatePath`/key frames, View events beyond AddedToWindow/RemovedFromWindow. The
  focus manager is not needed (`FocusFinder`, P04).

## 1. Target architecture

### 1.1 Folder layout

```
src/Navi.Core/                  netstandard2.0 (UI process, service, Mac)
  Core/                         Plugin, Capabilities (+ *Base classes), Media, Library, Bg     ← :core
  Net/                          Http, WebSocket, Tls, Auth, OAuth (+ Json helpers)              ← :core/net
  Plugins/<Id>/                 Jellyfin, Spotify, HomeAssistant, Psn, Nintendo, SamsungTv, NaviBox (Tizen-only)
  PluginRegistry.cs, AppPluginHost.cs, TvRouting.cs, TvApps.cs
  Config/                       Config (partial, one file per area), Secrets, FileSync          ← data/Config, JsonFiles
  Data/                         Sun, DiskCache                                                 ← data/
  Util/                         Idle, TimeText, Greeting                                       ← util/
  Nav/                          Nav, Routes, Navigator, FocusFinder                            ← nav/, host/Navigator
  Theme/                        Theme (the design's tokens), PageMetrics                       ← theme/
  Content/                      AsyncCache, AreaStatus, *Repo, HomeText, HomeBoard, HomeFavorites, LibraryView, Demo*
  Summary/                      Summary, Summaries, SummaryPoller                              ← summary/
  Settings/                     Settings (items, categories, ISettingsHost), SettingsModel     ← settings/
  Player/                       PlaybackSession, Engine (interfaces), Marks, Resolution, Reports, SubtitleController,
                                Subtitles, PlayerPrefs, PlayerText, PlayerRemote, DeviceCaps (data), DemoMedia
  System/                       TvControl                                                      ← system/TvControl
  Api/                          HttpServer, ApiRouter, ApiActions, ApiArgs, ApiSwitch, ApiStore (pairing, access),
                                Mcp, McpTools, LibraryJson, WebSetup, ApiTls, ApiHost, Qr, Png
  Strings.cs, I18n.cs, Json.cs, NaviVersion.cs
src/Navi/                       tizen50 (the UI app)
  Program.cs, App.cs            process start (← NaviApp), window layers (App.cs), keys (App.Keys.cs), lifecycle
                                (App.Life.cs) (← MainActivity)
  Host/                         Screen, PageHost, Prebuilder, Ticker, BackgroundController, Subpages, UserActions,
                                Pointer, Commands, SettingsHost                                ← host/
  Theme/                        ThemeArt, DesignKit (what a design provides), Designs (the registry) ← theme/
  Ui/                           Ui, Fonts, Colors, Glass, GlassCard, Glow, Buttons, Grid, Icons, BackgroundView,
                                GuideView, GuideController, SetupPanel, Toast                  ← ui/
  Ui/Subpages/                  SubpageScreen, SetupScreen (+ phone page), WizardScreen, PairScreen  ← ui/subpages/
  Ui/Kit/                       Basics, FocusItem, RoundImage, Recycling*, CoverGrid, ListSteps, HeaderTool,
                                MediaCard, MetaLine, ScrollList, Glyphs, Voice (namespace Navi.Kit) ← ui/kit/
  Ui/Stack/                     StackScreen, StackPage, Sheet (namespace Navi.Stack)             ← ui/stack/
  Ui/Start/                     StartStyles (namespace Navi.Start)                               ← ui/start/
  Ui/Pages/                     Klar: ClearKit, ClearParts … (namespace Navi.Pages)              ← ui/pages/
  Player/                       Player, PlayerScreen, TizenEngine, DeviceProbe, PlayerOverlay, PlayerViews, PlayerMenu,
                                PlayerMenuViews, Poster                                        ← player/ (UI part)
  Fairy/                        Fairy (← FairyLayer), FairyLoop                                ← fairy/
  Debug/                        DevTools, PerfOverlay                                          ← debug/
  Data/                         Apps (installed apps, icons)                                   ← data/Apps
  ImageCache.cs, Sounds.cs, Music.cs, Diag.cs, Scene.cs, LocalServer.cs (Tizen-only: diag, scene, keys, developer setup)
  res/                          i18n, images (generated), design, glass, sounds, sources, weather, fonts
src/NaviService/                the API host (Tizen-only)
tests/CoreCheck, tests/ApiCheck one *Checks.cs per area
tools/                          i18n_sync.py, design_sync.py, assets/ (gen.py + specs/), shot.py, samsung_cert.py
```

### 1.2 Processes

| | UI app (`ch.pburkhalter.navi`) | Service (`ch.pburkhalter.navi.service`) |
|---|---|---|
| Runs | pages, fairy, player, sounds | API, MCP, phone page, pairing |
| Data | its `PluginRegistry`, repositories (async, pushes while a view watches) | its own `PluginRegistry`, repositories (blocking variants, no pushes kept open) |
| Talks to the other | writes `ui.json` (page, focus, player state); answers requests on its MessagePort (P28) | AppControl (raise Navi: open, say with `front`, pair), MessagePort (`navi.ui`: say, input, keys, player, navigate) |
| Shared | `config.json`, `secrets.json` through `Config`/`Secrets` (`FileSync`: lock file, re-read, atomic replace) | same |

### 1.3 Mapping: Android → Tizen

Status: **exists** (keep, small changes) · **rework** (exists, restructured) · **new** · **platform** (not ported) ·
**later**. WP = the package that does it.

| Android | Tizen | Layer | Status | WP |
|---|---|---|---|---|
| `core/Plugin.kt` (Plugin, PhoneStep, PluginStatus, Field, PluginHost, HttpCallback, SetupUi, Tool) | `Core/Plugin.cs` | Core | rework (`Plugin.cs`) | P02 |
| `core/Plugin.kt` capabilities (MediaLibrary, HomeControl, SourceControl, TvRemote, LiveTv, MusicService, GameService, Tunnel) | `Core/Capabilities.cs` + `*Base` classes | Core | rework (`Capabilities.cs`) | P02 |
| `core/Media.kt`, `core/Library.kt` | `Core/Media.cs`, `Core/Library.cs` | Core | new | P02 |
| `core/Bg.kt` | `Core/Bg.cs` | Core | new | P02 |
| `core/I18n.kt` | `I18n.cs` (Core) + `src/Navi/I18n.cs` (locale provider only) | Core | rework (`Strings.cs`, `I18n.cs`) | P00 (second bundle), P01 |
| `core/net/{Http,WebSocket,Tls,Json,Auth,OAuth}.kt` | `Net/*.cs`, `Json.cs` | Core | rework (`Http`, `WebSocketText`) / new | P02 |
| `core/net/SocketProxy.kt` | — | Core | later | P32 |
| `plugins/jellyfin/*` | `Plugins/Jellyfin/{JellyfinPlugin,JfApi,JfItem,JfPlayback}.cs` | Core | rework | P08 |
| `plugins/homeassistant/*` | `Plugins/HomeAssistant/{HomeAssistantPlugin,HaSocket,HaStates,HaRegistry,HaServices,HaDiff}.cs` | Core | rework | P07 |
| `plugins/spotify/{SpotifyPlugin,SpotifyJson,Transport}.kt` | `Plugins/Spotify/*` | Core | rework | P09 |
| `plugins/spotify/{WebPlayer,WebPlayerService}.kt` | `src/Navi/…` (per S1) | UI | later | P31 |
| `plugins/psn`, `plugins/nintendo` | `Plugins/Psn`, `Plugins/Nintendo` | Core | exists | P09 |
| `plugins/samsungtv/*` | `Plugins/SamsungTv/*` (+ `TvRemote`) | Core | rework | P09 |
| `plugins/swisscomtv/*` | through `Plugins/NaviBox` | Core | platform (box) | — |
| `plugins/cec/*` | — | — | platform | — |
| `plugins/tailscale/*` + Go | per S2 | Core/service | later | P32 |
| — | `Plugins/NaviBox/*` | Core | exists (Tizen-only), adapted | P02 |
| `app/plugins/PluginRegistry.kt`, `AppPluginHost.kt`, `FlavorPlugins` (gone 2026-11-28: one APK) | `PluginRegistry.cs`, `AppPluginHost.cs` (from `src/Navi/Services.cs`) | Core | rework | P02 |
| `data/Config.kt`, `ConfigPatch.kt`, `JsonFiles.kt` | `Config/*.cs` (partial), `Secrets.cs`, `FileSync.cs` | Core | rework | P01 |
| `data/Sun.kt`, `util/{Idle,TimeText,Greeting}.kt` | `Data/Sun.cs` (from `src/Navi/Sun.cs`), `Util/*.cs` | Core | rework / new | P01 |
| `data/Backgrounds.kt` (the pages' baked backgrounds, cache), `ui/BackgroundView.kt` (crossfade) | `Ui/BackgroundView.cs` (from `Backdrop.cs`), `Host/BackgroundController.cs` | UI | rework | P10 |
| `data/Images.kt`, `DiskCache.kt` | `ImageCache.cs`, `Data/DiskCache.cs` (Core) | UI/Core | rework | P03 |
| `data/Apps.kt` | `Data/Apps.cs` (+ `TvApps.cs` in Core) | UI | rework | P03 |
| `nav/Nav.kt`, `nav/Routes.kt` | `Nav/Nav.cs`, `Nav/Routes.cs` | Core | new | P04 |
| `host/Navigator.kt` | `Nav/Navigator.cs` (state machine, no views) | Core | new | P04 |
| (Android's focus search) | `Nav/FocusFinder.cs` | Core | new | P04 |
| `theme/Theme.kt` | `Theme/Theme.cs` (the design's tokens: `Theme.Init`, `Theme.Current`), `Theme/PageMetrics.cs` | Core | new | P04 |
| `tools/design_sync.py`, `assets/design/*` | `tools/design_sync.py` (from Android's assets + build-time page art), `res/design/*` | tool | new | P04 |
| `theme/ThemeArt.kt` | `Theme/ThemeArt.cs` (static art baked at build time, item art as two layers) | UI | new | P18 |
| `content/{AsyncCache,AreaStatus,MediaRepo,MusicRepo,GamesRepo,HomeRepo,HomeText,HomeBoard,HomeFavorites,LiveTvRepo}.kt` | `Content/*.cs` | Core | new | P05 |
| `content/SearchRepo.kt` | `Content/SearchRepo.cs` | Core | new | P25 |
| `content/Demo{Library,LiveTv,Music,Games,Home}.kt`, `player/DemoMedia.kt` | `Content/Demo*.cs`, `Player/DemoMedia.cs` | Core | new | P06 |
| `summary/*` | `Summary/*.cs` | Core | new | P05 |
| `settings/Settings.kt`, `SettingsModel.kt` | `Settings/*.cs` | Core | new | P17 |
| `host/SettingsHost.kt` | `Host/SettingsHost.cs` | UI | new | P17 |
| `MainActivity.kt`, `NaviApp.kt` | `App.cs` (+ `App.Keys.cs`, `App.Life.cs`), `Program.cs` | UI | rework | P10 |
| `host/{Screen,PageHost,Prebuilder,Ticker,Subpages,UserActions,Pointer}.kt` | `Host/*.cs` (`Screen` replaces `Page.cs`) | UI | rework / new | P10 |
| `ui/subpages/SubpageScreen.kt` (SubHeader, PlaceholderScreen) | `Ui/Subpages/SubpageScreen.cs` | UI | new (`Page.Header` today) | P10 |
| `ui/{Ui,Glass,GlassCard,Glow,Buttons,Grid}.kt` | `Ui/*.cs` (+ `Icons.cs`; today's `Card.cs`, `Pill.cs`, `Controls.cs`, `HeroCard.cs` retire as pages move) | UI | rework | P03 |
| `ui/{GuideView,GuideController}.kt` | `Ui/GuideView.cs` (from `LiveGuide.cs`), `Ui/GuideController.cs` | UI | rework | P15 |
| `ui/subpages/{WizardScreen,SetupScreen}.kt`, `ui/SetupPanel.kt` | `Ui/Subpages/*.cs`, `Ui/SetupPanel.cs` (from `WatchPage.HeroSetupUi`) | UI | new | P26 |
| `ui/subpages/PairScreen.kt`, phone page subpage | `Ui/Subpages/PairScreen.cs` (from `PairPage`), the phone page `SetupScreen.Phone` (from `PhonePage`) | UI | exists, moved | P10 |
| `ui/Qr.kt` | `Api/Qr.cs` + `Png.cs` | Core | exists | — |
| `ui/Sounds.kt` (Sounds, Music) | `Sounds.cs`, `Music.cs` | UI | exists | P27 (rules), P26 (own music) |
| `ui/kit/{Basics,RecyclingGrid,RecyclingRow,CoverGrid,RoundImage,MediaCard,HeaderTool,MetaLine,ScrollList,Glyphs}.kt`, `ui/pages/{Components,Controls,ClearParts}.kt` | `Ui/Kit/*.cs` (+ `FocusItem.cs`, `ListSteps.cs`), `Ui/Pages/{Components,Controls,ClearParts}.cs`, `tools/assets/specs/design.py` | UI | new | P11 |
| `theme/{DesignKit,Designs}.kt`, `ui/pages/ClearKit.kt`, `ui/stack/{StackPage,StackScreen,Sheet}.kt`, `ui/start/StartStyles.kt`, `ui/pages/{SplitPage,Start,LiveCard}.kt` | `Theme/{DesignKit,Designs}.cs`, `Ui/Pages/ClearKit.cs`, `Ui/Stack/*.cs`, `Ui/Start/StartStyles.cs`, `Ui/Pages/*.cs` | UI | new | P18 |
| `ui/pages/{Watch,WatchLibrary,WatchLive,WatchGenres,WatchDetails,WatchEpisodes,SeriesDetails,ActionBar,SeasonPills,Sheets,MediaText}.kt` | `Ui/Pages/*.cs` | UI | new | P19 |
| `ui/pages/{Overview,ViewPanel,OverviewCells,LibraryView}.kt` | `Ui/Pages/*.cs`, `Content/LibraryView.cs` (model) | UI/Core | new | P24 |
| `ui/pages/{Music,MusicLibrary,MusicTracks,MusicPlayer,MusicPlayerControls}.kt` | `Ui/Pages/Music*.cs` | UI | new | P20 |
| `ui/pages/Play.kt`, `tools/consoleshot` | `Ui/Pages/Play.cs` (+ `PlayCells.cs`, `PlaySources.cs`), `res/sources/<id>_shot.png` (copied) | UI | new | P21 |
| `ui/pages/{Home,HomePage,HomeShared,HomeRooms,HomeFavorites,HomeScenes,HomeViews}.kt` | `Ui/Pages/*.cs` | UI | new | P22 |
| `ui/pages/{Settings,Search,ProfilesPage}.kt` | `Ui/Pages/*.cs` (+ `ChoicePage.cs`, `OrderPage.cs`) | UI | new | P25 |
| `player/{PlaybackSession,Engine,Marks,Resolution,SubtitleController,Subtitles,PlayerPrefs,PlayerText,PlayerRemote,DeviceCaps(data)}.kt` | `Player/*.cs` | Core | new | P12 |
| `player/{Player,PlayerActivity,PlayerOverlay,PlayerViews,PlayerMenu,PlayerMenuViews,Poster}.kt`, `MediaPlayerEngine`, DeviceCaps' probe | `src/Navi/Player/*.cs` (`PlayerScreen`, `TizenEngine`, `DeviceProbe`); `VideoPlayer.cs` retires | UI | rework / new | P23 |
| `fairy/{FairyLayer,FairySprites}.kt` | `Fairy/Fairy.cs` (from `Fairy.cs`), `Fairy/FairyLoop.cs`, `tools/assets/specs/fairy.py` | UI | exists | P10 (loop moves), P27 |
| `fairy/OverlayFairy.kt` | — | — | platform | — |
| `api/{ApiArgs,ApiSwitch,Access,LibraryJson,McpTools}.kt`, `Mcp.kt`, `HttpServer.kt` | `Api/*.cs` | Core | new / rework | P13 |
| `api/Actions.kt`, `api/Api.kt` | `Api/ApiActions.cs`, `Api/ApiRouter.cs` | Core | rework | P13 (data routes), P28 (UI-bound routes) |
| `api/Pairing.kt`, `ServerTls.kt` | `Api/ApiStore.cs`, `Api/ApiTls.cs` + `NaviService/SelfSigned.cs` | Core | exists | — |
| `api/WebSetup.kt` | `Api/WebSetup.cs` | Core | rework | P26 |
| `api/{ImageProxy,PublicFetch,ShareApk,AdminReceiver}.kt` | — (admin token: `LocalServer` developer route) | — | platform | P13 (admin) |
| `api/ApiService.kt` | `src/NaviService` | service | exists (Tizen-only host) | P13, P28 |
| `system/TvControl.kt` | `System/TvControl.cs` | Core | new | P09 |
| `system/TvRouting.kt` | `TvRouting.cs` | Core | exists (wake ✓) | — |
| `system/{BoxShell,LocalAdb,HomeApp,SystemSettings}.kt`, `keys/*` | — | — | platform | — |
| `debug/{DevTools,PerfOverlay}.kt` | `Debug/*.cs` (from `Diag`'s frame marks) | UI | new | P29 |
| `debug/{DirtyRegions,HwuiDebug}.kt` | — | — | platform | — |
| — | `LocalServer.cs`, `Scene.cs`, `Diag.cs`, `tools/shot.py`, `tools/samsung_cert.py`, `scripts/deploy.sh` | UI/tools | exists (Tizen-only) | — |

## 2. Work packages

Sizes are C# lines including checks (± 30 %). „Android“ = the sources to translate (paths under
`app/src/main/kotlin/ch/pburkhalter/navitv/` unless they start with `core/`, `plugins/`, `docs/` or `tools/`). „Owns“ =
the files only this package writes in its wave; „Touches“ = mechanical edits elsewhere that are allowed.

### Wave 0

**P00 Rails** (≈ 700 + generated files; deps: none)
- Goal: make the parallel port safe and its progress measurable.
- i18n: `tools/i18n_sync.py` imports every Android key (app, `core`, every plugin bundle) into
  `src/Navi/res/i18n/{en,de}.json` sorted, Android's wording winning (the 12 diverging status keys); excluded: the 138
  platform/later keys of parity.md (list kept in the tool); `--check` exits 1 on drift and prints what differs. Today's
  75 Tizen-only keys move to `<lang>.tizen.json`; `I18n.Load` (UI) and `TextBundle` (Core: service, WebSetup) read
  both (Tizen's after Android's).
- Checks: `tests/CoreCheck` and `tests/ApiCheck` discover `static class *Checks` (`Run()` / `RunAsync()`); the
  helpers `Eq`/`True`/`Throws` move to `Check.cs`; today's checks move into area files (`ParsingChecks`,
  `RegistryChecks`, `LiveChecks`, …) with the same count (CoreCheck 155).
- Assets: `tools/assets/gen.py` reads specs per area (`tools/assets/specs/<area>.py`; today `design`, `fairy`, `glass`,
  `icons`) and takes `--only <area>`; `icons` renders **every** Android `res/drawable/ic_*.xml` once (today's names
  kept, the new ones `icon_<name>.png`).
- `scripts/check.sh` (section 0.4).
- Owns: `tools/i18n_sync.py`, `tools/assets/**`, `src/Navi/res/i18n/**`, `src/Navi/res/images/**`, `tests/*/Program.cs`
  + `Check.cs` + the moved check files, `scripts/check.sh`. Touches: `src/Navi/I18n.cs`, `src/Navi.Core/Strings.cs`
  (second bundle only).
- Verify: `scripts/check.sh`; CoreCheck count unchanged; preview Start shot identical to before.

**S1 Spike: Spotify in Navi** (research; deps: none) → `docs/research/spotify-tizen.md`
- Can Navi be its own Spotify Connect device on a Samsung TV like Android's Web Playback SDK in a hidden WebView?
  API 5 has `Tizen.WebView` (ElmSharp + Chromium-efl: `LoadUrl`, `Eval`, `AddJavaScriptMessageHandler`) and
  `Tizen.NUI.WebView` (`LoadUrl`, `EvaluateJavaScript`). Find out: which one exists on Tizen 5.0/7.0 TV firmware for a
  .NET app; EME with Widevine (`com.widevine.alpha`) inside it; whether it can play while hidden or while another app is
  in front (a second UI app in the package? services have no window); privileges and certificate level; Spotify's
  terms for the SDK on a TV. Recommendation for P31. Code only in a scratch folder; a TV test only with the owner's go
  (the Frame first).

**S2 Spike: Tailscale on Tizen** (research; deps: none) → `docs/research/tailscale-tizen.md`
- tsnet built `c-shared` for the TVs (Q60R `armv7l`, glibc version of Tizen 5.0; the Frame's Tizen 7 ABI), loaded by
  P/Invoke from netstandard2.0 in `NaviService`; packaging a native `.so` in the tpk (Samsung's rules for native
  libraries in .NET apps; SkiaSharp ships one); memory of the Go runtime in the service; routing: .NET Core 2.1's
  `HttpClient` has **no SOCKS proxy** (only from .NET 6), so the node would offer an HTTP CONNECT proxy or the plugins
  dial through it. Cost estimate for P32 and whether any Samsung TV outside the owner's home needs it.

**S3 Spike: the design on NUI API 5** (throwaway code in the preview worktree; deps: none) →
`docs/research/design-on-nui.md`
- Build the design's hardest pieces and measure them: `FocusItem`'s rim (light 4 px + dark edge) and the „Lichtsaum“
  seam (light fill, 2 px line, soft glow, faint shadow) as 9-patches per radius token (`design.json` `radii`);
  a `MediaCard` (16:10 picture through an alpha mask, the tile shade, title + second line); a page background
  (`GradientVisual` diagonal + the art as an ImageView at 24 %); a 6 × 3 poster grid that rebinds texts on scroll;
  texts on render.py's baselines with Roboto loaded by `FontClient.AddCustomFontDirectory` vs the TV font.
- Measure in the preview and, with the owner's go, on the Q60R (`/diag`: label creation, a text change, a row rebind,
  one panel). Output: the asset list per token, the label budget per frame, the baseline formula, go/no-go and fallback
  per element.

**S4 Spike: the player on the Q60R** (research + a scratch build; deps: none; needs the owner's go and a Jellyfin
token on the TV) → `docs/research/player-tizen.md`
- `Tizen.Multimedia.Player` (API 5): `AudioTrackInfo.Selected` while playing; `SubtitleTrackInfo`; Navi-drawn text
  subtitles vs `SetSubtitle(path)` + `SubtitleUpdated` + `SetSubtitleOffset` (delay); `SetPlaybackRate` (with
  pass-through sound); `DisplaySettings.Mode` (LetterBox / CroppedFull / FullScreen = Anpassen / Füllen / Strecken);
  `AdaptiveVariants.SetMaxLimit` (HLS quality); `StreamInfo` codecs; the TV's decoders (HEVC Main 10, HDR10, E-AC3,
  DTS) from `MediaCodec` and the model's spec; an overlay panel with 12 rows and stills over the video plane without
  dropped video frames. A capability table for P12's `DeviceCaps` and P23.

### Wave 1

**P01 Config v6, data rules, util** (≈ 2k; deps: P00)
- Android: `data/Config.kt` (every accessor, `defaults()`, `ExternalSource`, `HomeTile`, `HomeScene`, `AppRef`, secret
  names), `ConfigPatch.kt`, `JsonFiles.kt`, `Sun.kt`, `util/{Idle,TimeText,Greeting}.kt`, `core/I18n.kt` (language
  from `ui.language`, resolve, languages, `nameOf`, dates, locale). The old design's background rules it also ported
  went with that design on 2026-11-28.
- Owns: `src/Navi.Core/Config/` (`Config.cs`: load, save, `FileSync`, patch, listeners, generation; area files
  `Config.Ui.cs`, `.Watch.cs`, `.Music.cs`, `.Home.cs`, `.Sources.cs`, `.Sound.cs`, `.Fairy.cs`, `.Api.cs`, `.Debug.cs`,
  `.Box.cs`, `.Services.cs` (Tizen-only), `.Plugins.cs`, `.Models.cs`), `Secrets.cs`, `FileSync.cs` (`*.bad-<ts>`),
  `Data/Sun.cs` (moved from `src/Navi/Sun.cs`), `Util/*` (+ `Util/Clock.cs`: the one source of „now“ for greeting, sun
  phase, clock and guide, with a developer override from the environment variable `NAVI_CLOCK` — `HH:mm` or an ISO
  time — so the preview matches the references' 21:00–22:00; ignored on a TV), `I18n.cs`.
- Tizen specifics: version 6; **migrates** Tizen's v1 files (language from `settings.json` → `ui.language`; `sound`,
  `box`, `sources`, `home`, `plugins`, `services` kept) instead of Android's „put aside“, because the TVs' per-TV
  inputs live there; `api.port` default 8770; `services.<capability>` kept. Every public member today's callers use
  keeps working (wrappers), so P02 and P03 can run beside it.
- Touches: callers of `Sun`/`Greeting` (`StartPage`, `Backdrop`, `App`).
- Verify: `ConfigChecks` (every key's default = Android's `defaults()`, accessors' validation, patch with `null`,
  protected keys, migration of a Q60R-like and a Frame-like v1 fixture written from CLAUDE.md/docs — never read from the
  TVs, `.bad-<ts>`), `ConfigPatchTest`, Greeting/TimeText cases; ApiCheck's three-process write still green.

**P02 Core contracts, net helpers, registry** (≈ 3k; deps: P00)
- Android: `core/{Plugin,Media,Library,Bg}.kt`, `core/net/{Http,WebSocket,Tls,Json,Auth,OAuth}.kt`,
  `plugins/PluginRegistry.kt`, `plugins/AppPluginHost.kt`, the flavor part (gone 2026-11-28); the „none“ convention (count −1, null).
- Owns: `src/Navi.Core/Core/*`, `Net/*` (`WebSocket.cs` replaces `WebSocketText.cs`), `Json.cs` helpers,
  `Plugin.cs`/`Capabilities.cs` (rewritten), `PluginRegistry.cs` (per-capability choice: Tizen's
  `services.<capability>` and automatic rule plus Android's `watch.library`/`watch.liveTv`; the demo hook
  `PluginRegistry.Demo`), `AppPluginHost.cs` (from `src/Navi/Services.cs`), adapters in every `Plugins/<Id>/` so
  Jellyfin, Spotify, HomeAssistant, Psn, Nintendo, SamsungTv and **NaviBox** implement the new interfaces at today's depth
  (the rest: base-class defaults), `src/Navi/Legacy.cs` (a temporary bridge that gives today's pages their old
  page-level views from the new contracts; each page package deletes its use, P30 the file).
- Touches: the pages' data calls, `src/NaviService/Service.cs`, `Api/ApiActions.cs` (same behaviour).
- Verify: `MediaBrowseTest`, `HttpTest`, `JsonAuthTest`, HA's `WebSocketFrameTest` ported; today's registry, routing,
  plugin parsing and ApiCheck green; preview: every page as before.

**P03 Base components, images, apps** (≈ 2.5k; deps: P00)
- Android: `ui/{Ui (Ui, Fonts, Colors), Glass, GlassCard (+ FairyAnchored), Glow, Buttons (PillButton, ChipButton),
  Grid, Icons}.kt`, `data/{Images, DiskCache, Apps}.kt`.
- Owns: new `src/Navi/Ui/{Ui (moved), Fonts, Colors, Glass, GlassCard, Glow, Buttons, Grid, Icons}.cs`,
  `src/Navi/Data/Apps.cs`, `ImageCache.cs` (Android's contract: decode at display size, two own threads newest first,
  a cancellable request per cell, 40 MB disk cap, `art:`/`asset:` names), `src/Navi.Core/Data/DiskCache.cs`,
  `res/fonts/` (only with decision 3); for the preview: `View.Background` (property map) in
  `tools/preview/Nui/NUI/View.cs`, and `Scene.cs` + `tools/shot.py` export and draw a `Background` map (colour,
  `GradientVisual`) and an image's `PixelArea`. Today's `Card`, `Pill`, `Controls`, `HeroCard` stay until their pages
  move; P30 deletes leftovers. Glass like Android: a pre-blurred 1/8 copy of the static background baked on the Mac
  (today the subpages' dark gradient, `res/glass/dark.png`), shown in the card as an `ImageView` whose `PixelArea`
  selects the card's rectangle of that copy and whose `AlphaMaskURL` gives the rounded shape, under the translucent
  tint; fall back to a translucent 9-patch only where that cannot work (say where in the report; since then one
  shader, `Ui/Glass.cs`). The old design's cards, rows and page frame it also built went with that design on
  2026-11-28.
- Verify: `DiskCacheTest`; preview shots of the subpages' buttons and glass next to `subpage/phone`.

### Wave 2

**P04 Navigation model, routes, focus, design tokens** (≈ 1.8k; deps: P01, P02)
- Android: `nav/{Nav,Routes}.kt`, `host/Navigator.kt` (the state machine without views), `theme/Theme.kt`,
  `tools/design_sync.py`, docs/navigation.md, docs/design.md (Layers, Tokens).
- Owns: `src/Navi.Core/Nav/{Nav,Routes,Navigator,FocusFinder}.cs` (FocusFinder: Android's focus search on rectangles —
  beams, major/minor axis distance, explicit overrides; the pages' explicit paths use it), `src/Navi.Core/Theme/*`,
  `tools/design_sync.py` (copies Android's `app/src/main/assets/design/` into `src/Navi/res/design/` and bakes the
  static page backgrounds and `dark` at build time on the Mac), `res/design/**`.
- Verify: `NavigatorTest`, `RoutesTest`, `ThemeTest` ported; FocusFinder cases (grid rows, beams, ties, overrides);
  `design_sync.py` reproducible (same bytes twice).

**P05 Repositories and summaries** (≈ 2.7k; deps: P01, P02)
- Android: `content/{AsyncCache, AreaStatus, MediaRepo, MusicRepo (MusicSource, MusicEntry, MusicNow, MusicGlance),
  GamesRepo (Console, ConsoleState, AccountGames), HomeRepo, HomeText, HomeBoard, HomeFavorites, LiveTvRepo}.kt`,
  `summary/{Summary, Summaries, SummaryPoller}.kt`; docs/design.md (Data, Efficiency).
- Owns: `src/Navi.Core/Content/{those}.cs`, `src/Navi.Core/Summary/*`. Threads as in 0.1; HomeRepo's blocking
  variants for the service; pushes only while a view watches.
- Verify: `AsyncCacheTest`, `HomeBoardTest`, `HomeFavoritesTest`, `HomeTextTest`; checks with fake plugins (one request
  per key, TTL and cap, stale answers dropped, optimistic toggle corrected by a push, watch open/close counts,
  `SummaryPoller` rhythms and idle with a fake clock).

**P06 Demo stand-ins** (≈ 1.4k; deps: P02)
- Android: `content/{DemoLibrary, DemoLiveTv, DemoMusic, DemoGames (+ DemoSources), DemoHome}.kt`,
  `player/DemoMedia.kt`, the registry's demo rule (only areas whose plugin is not ready).
- Owns: `src/Navi.Core/Content/Demo*.cs`, `DemoProvider.cs`, `src/Navi.Core/Player/DemoMedia.cs`. The same items,
  order, ids and art names (`art:lake`, `art:tile/3`) as Android, so the preview matches the references.
- Verify: `DemoLibraryTest`; the demo home's 23 devices / 7 on, scenes with members; registry hands demo only where
  the area's plugin is not ready.

**P07 Home Assistant** (≈ 2.2k; deps: P02)
- Android: `plugins/homeassistant/*` and its tests (`HaDiffTest`, `HaRegistryTest`, `HaRestTest`, `HaServicesTest`,
  `HaSocketTest`, `HaStatesTest`, `Fixtures.kt`); docs/plugins.md → Home Assistant.
- Owns: `src/Navi.Core/Plugins/HomeAssistant/*`. One WebSocket (`subscribe_entities`, linger/close race-free,
  frame-safe), rooms from the registry, `DeviceKind`, levels/targets, scenes with room and members, REST actions, a 401
  on an action is an action error.
- Verify: the six test classes' cases on the ported fixtures.

**P08 Jellyfin** (≈ 2.5k; deps: P02)
- Android: `plugins/jellyfin/*` and tests (`JellyfinPluginTest`, `JfApiTest`, `JfParseTest`, `JfPlaybackTest`,
  `JfPlayerMenuTest`, `LiveServerTest`), `tools/jellyfin_check.sh`; docs/plugins.md → Jellyfin.
- Owns: `src/Navi.Core/Plugins/Jellyfin/*`; `MediaQuery` items, genres, years, details, seasons, episodes, next up,
  favourites, title search, playback with the device profile (`PlaybackDevice`; Tizen's values come from P12/S4) and
  fallback, reports with track indices, chapters, segments, status wording.
- Verify: the test classes' cases; `CoreCheck live jellyfin` against the real server with the Mac's token file
  (`~/.config/navi/jellyfin_token`, never printed).

### Wave 3

**P09 Spotify, consoles, TV remote** (≈ 2.5k; deps: P02)
- Android: `plugins/spotify/{SpotifyPlugin, SpotifyJson, Transport}.kt` and `SpotifyPluginTest` + `Fakes`,
  `plugins/{psn, nintendo}`, `plugins/samsungtv/*` + `TvStateTest`, `system/TvControl.kt`.
- Owns: `Plugins/{Spotify, Psn, Nintendo, SamsungTv}/*`, `src/Navi.Core/System/TvControl.cs`. Spotify: saved albums,
  followed artists, playlists, paged tracks, artist page, queue, seek, shuffle, counts, login expiry, account id,
  devices/transfer; the TV's Spotify app stays the playback device (S1/P31 later). PSN: the login lasts with the NPSSO.
  Samsung: `TvRemote` (power, volume, mute, state over IP Control and the key channel).
- Verify: the Spotify suite's cases, `TvStateTest`, login-expiry lines.

**P10 Shell** (≈ 3k; deps: P01–P05)
- Android: `MainActivity.kt`, `NaviApp.kt`, `host/{Screen (+ PageLayout), PageHost (+ PageActivity), Prebuilder,
  Ticker, BackgroundController, Subpages, UserActions, Pointer}.kt`, `ui/subpages/SubpageScreen.kt` (+ SubHeader,
  PlaceholderScreen), `ui/BackgroundView.kt` and `Backgrounds`' decoding; docs/navigation.md (Moving between pages,
  Keyboard and mouse), docs/design.md (Layers, Backgrounds).
- Owns: `App.cs` (layers, keys incl. **Escape = Back**, lifecycle: pages show from Resume, prebuild rests while paused,
  trim on pause), `Program.cs`, `Host/*` (`Screen` replaces `Page.cs`: items with rectangles + `FocusFinder` +
  explicit neighbours; `Commands.cs` from `App.Command`; `Pointer`: hover = focus, click = OK, right button = Back,
  wheel = Up/Down), `Ui/Subpages/SubpageScreen.cs`, `Ui/Pages/PageKit.cs` (stub) and a placeholder file per page
  screen class, `Ui/BackgroundView.cs` (crossfade), `Fairy/FairyLoop.cs` (the frame loop out of `App`), LocalServer's
  developer `POST /navigate` (the API's navigate body: `screen`, `category`, `home`, `back` through `Host/Commands`;
  `itemId` and `view` follow with P28), so the preview replays the references' `steps`. The old design's kit, page
  frame and backgrounds and the switch between the designs it also built went on 2026-11-28.
- Touches: today's pages, adapted to `Screen` mechanically (same look), registered in the kit; `Fairy.cs` (anchor API
  unchanged).
- Verify: `TickerTest`; preview: the pages as before; Start → Ansehen → Back and Escape in the preview.

**P11 Components** (≈ 2.8k; deps: P03, P04, S3)
- Android: `ui/pages/{Basics.kt (Fitted, Recycling, BaselineText, FixedLayer, FocusItem), Components.kt (TextButton,
  ChoicePill, BackButton, HeaderTool, HeaderClock, MediaCard), Controls.kt (PanelSurface, RoomCard, HomeDeviceCard,
  Slider, KeyButton, ListRow, SlotText, ScrollList), RecyclingGrid.kt, RecyclingRow.kt, CoverGrid.kt}`,
  `StackPage.kt`'s `StatusBlock`/`LoadingBlock`/`TabGroup`; docs/design.md (Components, Focus);
  `~/Development/Navi/Design/design-system/render.py` for geometry (read-only).
- Owns: `src/Navi/Ui/Pages/{Basics, Components, Controls, RecyclingGrid, RecyclingRow, CoverGrid, Blocks}.cs`,
  `tools/assets/specs/design.py`, `res/images/design_*`. Recycling views keep a fixed pool of cells and rebind texts
  in calm frames (S3's label budget).
- Verify: preview shots of the components next to the elements in `start/design`, `watch/movies-for_you`,
  `settings/areas`, `home/light`, `search/keyboard`; texts on their baselines within 2 px.

**P12 Player core** (≈ 3k; deps: P02, P06, P08, S4)
- Android: `player/{PlaybackSession (+ StreamProbe), Engine (Engine, Releases, Timers), Marks, Resolution (+ Reports),
  SubtitleController, Subtitles (Cues), PlayerPrefs (TrackPrefs, SubtitleStyle, Langs, TrackChoice, SeriesChoice,
  Tracks, SeriesMemory, Quality, Speeds, Fit), PlayerText (OutputFacts), PlayerRemote, DeviceCaps}.kt` (DeviceCaps:
  the data and rules; the probe is P23's) and tests `PlaybackSessionTest`, `PlayerMenuTest`, `PlayerRemoteTest`,
  `SubtitlesTest`, `Fakes`; docs/design.md → The player.
- Owns: `src/Navi.Core/Player/*` (not `DemoMedia.cs`).
- Verify: the four test classes' cases with fakes; the fallback ladder; reports' timing.

**P13 API: data routes, switches, admin** (≈ 2.5k; deps: P01, P05, P06)
- Android: `api/{ApiArgs, ApiSwitch, Access, LibraryJson, McpTools, Mcp, HttpServer}.kt`, `api/Actions.kt` and `Api.kt`
  for health (`rest`/`mcp`), the switches (403 `disabled`, MCP −32003 at 200), library routes and tools, clients (admin),
  secrets (admin), music with `service`, home/games through the repositories; tests `ApiArgsTest`, `ApiSwitchTest`,
  `AccessTest`, `LibraryJsonTest`, `McpToolsTest`, `HttpParseTest`, `HttpServerTest`, `RateWindowTest`; docs/api.md.
- Owns: `src/Navi.Core/Api/{ApiArgs, ApiSwitch, LibraryJson, McpTools, Mcp, ApiRouter, ApiActions, ApiStore,
  HttpServer}.cs`, `src/NaviService/Service.cs` (repositories in the service with a serial `Bg.Main`), the admin
  principal in `ApiStore` (ApiCheck issues one directly; the developer route that hands one out on a TV is P28's),
  `docs/api.md` (Tizen).
- Verify: the test classes' cases; ApiCheck over TLS for every new route and tool.

### Wave 4

**P14 The old design's Start** — built in this wave and removed with that design on 2026-11-28. What outlived it:
the summaries' idle rule (no live-card request 10 min after the last key, checked with a fake clock in Core) and the
fairy's anchors (P27); Start is P18's.

**P15 The programme guide** (≈ 2.5k; deps: P10, P05, P06)
- Android: `ui/{GuideView (+ GuidePalette), GuideController}.kt`.
- Owns: `Ui/GuideView.cs` (`LiveGuide.cs` goes; keeps its slot rows and calm-frame filling), `Ui/GuideController.cs`.
  The old design's Ansehen page it also built went on 2026-11-28; since then the guide is the only live TV view.
- Verify: the guide in `watch/live` (P19).

**P16 The old design's Musik, Spielen and Zuhause** — built in this wave and removed with that design on 2026-11-28;
the pages are P20–P22's.

**P17 Settings model** (≈ 2.5k; deps: P10, P04, P05, P12)
- Android: `settings/{Settings, SettingsModel}.kt`, `host/SettingsHost.kt`; docs/design.md → Einstellungen.
- Owns: `src/Navi.Core/Settings/*` (platform rows left out; Tizen-only rows in the model: Navi-Box, the
  per-capability service lines, „Dienste prüfen“, Fernseher, Lokaler Server), `Host/SettingsHost.cs`. The old design's
  settings page and rows it also built went on 2026-11-28; the pages are P25's.
- Verify: CoreCheck: every category builds with fakes, `headings()` equals the built headings, the platform rows are
  absent.

**P18 Page shell, Start, live cards, header** (≈ 2.5k; deps: P10, P11, P05, P06)
- Android: `ui/pages/{PageKit (+ HeaderTools), StackPage (StackHost, StackPage), StackScreen, SplitPage, Start
  (+ StartCard), LiveCard}.kt`, `theme/ThemeArt.kt`; docs/design.md (Stacks of views, Back goes up first, Start,
  Backgrounds: the subpages on the dark gradient). A page screen's art, full screen and header state are `Screen`'s
  own since 2026-11-28.
- Owns: those files in `Ui/Pages/` (replacing P10's stub `PageKit.cs`), `Theme/ThemeArt.cs` (static page art from
  P04's bake, item art as gradient + ImageView at 24 % — no runtime canvas in API 5).
- Verify: `start/{design, cards, cards-control}`, `subpage/phone`; Back goes up first on a test stack.

### Wave 5

**P19 Ansehen** (≈ 2.2k; deps: P18, P15) — Android `ui/pages/{Watch (WatchScreen, LibraryPage, LiveSection,
GenresPage, DetailsPage, EpisodesPage, AppCard), MediaText}.kt`. Owns those two C# files (`Watch.cs`, `MediaText.cs`).
▷ calls `PageHost.PlayMedia` (wired by P23). Verify: `watch/{movies-for_you, series-for_you, genres, details,
episodes, live, apps, empty, loading}`.

**P20 Musik** (≈ 2.6k; deps: P18, P09) — Android `ui/pages/Music.kt` (library, grids, track lists, artist, player,
queue, Audioausgabe). Owns `Ui/Pages/Music.cs` (+ `MusicPlayerPage.cs`). Verify: `music/{albums, artists, playlists,
grid, album, artist, player, queue, output}`.

**P21 Spielen** (≈ 1.9k; deps: P18) — Android `ui/pages/Play.kt` (ConsolesPage, ConsoleStage, Glyph, StateLine,
ConsolePill, GameCard, DeviceCard, SourcesPage, ConsoleDetailsPage, HdmiPage). Owns `Ui/Pages/Play.cs`,
`res/sources/<id>_shot.png` (copied from Android's generated assets; no swiftc here). Verify: `play/{consoles,
connected, sources, details, hdmi-connecting, hdmi-nosignal}`.

**P22 Zuhause** (≈ 3k; deps: P18, P07) — Android `ui/pages/{Home (HomePage, RoomPage, ControlPage, FavoriteControl,
FavoritesPage, ScenesPage, ScenePage, SceneDonePage), HomeViews (IconSet, FavoriteTile, DeviceRow, IconPill,
DeviceBoard)}.kt`. Owns those two C# files (the largest page package: if it runs long, the control pages become a
follow-up). Verify: `home/{overview, all-devices, room, light, blinds, heating, favorites-edit, scenes, scene,
scene-done}`.

**P23 Player UI** (≈ 3k; deps: P12, P10, S4) — Android `player/{Player, PlayerActivity, PlayerOverlay (+ Crumb, NextCard,
DialogBlock), PlayerViews (Style, ShadeView, ProgressRow, SubtitleView, PauseBadge, Spinner, Pill), PlayerMenu
(+ Episodes), PlayerMenuViews (ControlBar, MenuPanel, ValueRow, MenuCard, CardStrip, InfoPanel), Poster}.kt`,
`MediaPlayerEngine`, DeviceCaps' probe. Owns `src/Navi/Player/*` (`PlayerScreen`, `TizenEngine` on
`Tizen.Multimedia.Player`, `DeviceProbe`), `VideoPlayer.cs` goes; the transparent window and hidden layers through
PageHost. Verify: `player/{overlay, resume, menu-bar, panel-audio, panel-subtitles, panel-quality, panel-speed,
panel-picture, panel-chapters, panel-episodes, panel-info, next-episode}` in the preview (overlay over a black plane);
the video itself only on a TV (open device check).

### Wave 6

**P24 Overview views** (≈ 2.2k; deps: P19) — Android `ui/pages/{Overview (OverviewPage, ViewPanel), OverviewCells
(Glyphs, ToolPill, Mark, PosterCard, TitleRow, InfoLine, LetterBar, PanelTile, PanelRow, Chip), LibraryView
(+ Letters)}.kt`, `LibraryViewTest`. Owns `Ui/Pages/{Overview, OverviewCells}.cs`,
`src/Navi.Core/Content/LibraryView.cs`. Verify: `watch/{overview-poster, overview-wide, overview-list,
overview-compact, overview-panel, overview-az}`; `LibraryViewTest`.

**P25 Einstellungen, Suche, Profil** (≈ 2.1k; deps: P17, P18, P05) — Android `ui/pages/{Settings (SettingsSplitPage,
AreasPage, CategoryPage, ChoicePage), Search (SearchField, SearchPage, SearchResultsPage), Profile}.kt`,
`content/SearchRepo.kt`. Owns those C# files and `src/Navi.Core/Content/SearchRepo.cs`. Verify: `settings/{areas,
general, look, choice}`, `search/{keyboard, hits, none, results}`, `profile`; SearchRepo: 300 ms debounce and dropped
older answers (fake clock).

**P26 Wizard, setup page, phone page** (≈ 2.5k; deps: P10, P17, P05) — Android `ui/subpages/{WizardScreen,
SetupScreen}.kt`, `ui/SetupPanel.kt`, `api/WebSetup.kt` (favourites ↑ ↓, wake, own music), `setup.done`. Owns
`Ui/Subpages/{WizardScreen, SetupScreen}.cs` (the phone page: `SetupScreen.Phone`), `Ui/SetupPanel.cs`,
`Api/WebSetup.cs`. Tizen steps: welcome, Navi-Box (Tizen-only: provisioning state), Fernseher (IP Control pairing of
this TV; which input the box is on, where one hangs), Quellen (`getTVStates` while the owner switches, presets),
Mediathek (Jellyfin Quick Connect), Handy, fertig; box permission, home app and Menu key steps are platform-specific.
Verify: `subpage/wizard`, `subpage/setup`, `subpage/phone`; ApiCheck: the phone page's new sections (order saved, wake
saved, music upload stored/removed with its size cap).

**P27 Fairy and sound rules** (≈ 1k; deps: P10, P14, P18) — Android `fairy/{FairyLayer, FairySprites}.kt`
(`enabled`, `lively`, `brightBackdrop`, full rate only while she moves, anchors, her resting spot right of Start's
title, bubble → toast when off), `ui/Sounds.kt` (no fairy sounds while she is off, the call rule). Owns `Fairy/*`,
`tools/assets/specs/fairy.py`, `Sounds.cs`, `Ui/Toast.cs`. Verify: `start/fairy` (resting spot, bubble), a light
page's scene export (normal blending); `/diag` frame stats (50 fps only while moving).

**P28 API: UI-bound routes** (≈ 2k; deps: P13, P23, P19, P22, P09) — Android `api/Actions.kt`/`Api.kt`/`McpTools.kt`
for `navigate` (view, category, itemId, back, home), `keys`, `play`, `player` (`PlayerRemote`), `state` (screen,
focused, player, tv), `tv/power|volume|state`, `PUT music`. Owns `Api/{ApiActions, ApiRouter, McpTools}.cs` (those
parts), `NaviService/Service.cs` (MessagePort requests with a reply port), `Host/Commands.cs`, `ui.json`'s new fields,
LocalServer's `/navigate` with every argument and the developer route that hands out an admin token (developer Mac
only), `docs/api.md`. `navigate`'s `view` reaches the UI as a PageHost argument; the overview (P24, same wave) opens it
once merged, before that the view is only stored (`watch.views`). Verify: ApiCheck with a fake UI port for every route
and tool; preview: navigate to `series` + `view: poster`, `itemId`, `home`.

### Wave 7

**P29 Leistungsanzeige and the TV round** (≈ 0.8k + measurements; deps: P10; owner's go for the TVs) — Android
`debug/{DevTools, PerfOverlay}.kt`. Owns `src/Navi/Debug/*` (rendered fps from `Diag`'s frame marks, slow frames,
memory from `/proc/self/status`, page and view count; no GPU time in DALi API 5). Then the measurement protocol of
Tizen's CLAUDE.md on the Q60R and the Frame: cold start, frames per page, the first openings, memory, the guide, the
player.

**P30 Parity sweep** (deps: all) — `i18n_sync.py --check`; delete leftovers (`Card`, `Pill`, `Controls`, `HeroCard`,
`Legacy.cs`, `WebSocketText`, `Backdrop`, `VideoPlayer`); every reference state shot once more; parity.md, Tizen's
CLAUDE.md (architecture, layout, rules), docs/api.md, README.

**P31 Spotify in Navi** (later; only if S1 says it works and the owner wants it) — Android
`plugins/spotify/{WebPlayer, WebPlayerService}.kt` on what S1 found.

**P32 Tailscale build** (later; only if S2 says it works and the owner wants it) — `core/net/SocketProxy.kt`,
`plugins/tailscale/*` on what S2 found; a second tpk.

## 3. Waves

| Wave | Packages (parallel) | Starts when | Notes |
|---|---|---|---|
| 0 | P00 · S1 · S2 · S3 · S4 | now | P00 is short and must merge before wave 1; the spikes write research notes only (S3/S4 need the owner's go for TV time) |
| 1 | P01 · P02 · P03 | P00 merged | P01 keeps the old Config API, so P02 and P03 build beside it |
| 2 | P04 · P05 · P06 · P07 · P08 | P01, P02 merged | all Core, separate folders |
| 3 | P09 · P10 · P11 · P12 · P13 | wave 2 and P03 merged; S3 (for P11), S4 (for P12) done | P10 is the central UI change; P11 builds beside it |
| 4 | P14 · P15 · P16 · P17 · P18 | P10, P11 merged | every page package replaces its own files |
| 5 | P19 · P20 · P21 · P22 · P23 | P18 (and P15 for P19) merged | the pages and the player UI |
| 6 | P24 · P25 · P26 · P27 · P28 | wave 5 merged | |
| 7 | P29 · P30 (+ P31, P32 if decided) | wave 6 merged | the TV round needs the owner |

33 work packages (P00–P32, of which P31 and P32 are conditional) and 4 spikes in 8 waves; at most 5 at a time. After
every wave the orchestrator merges, runs `scripts/check.sh`, the preview over the states touched so far, and updates
CLAUDE.md. The pages are complete after wave 6.

## 4. Risks and how to take them down

| # | Risk | De-risk |
|---|---|---|
| 1 | **Text cost on the Q60R.** A card with its texts costs 20–30 ms there (measured 2026-11-21); the design is text-dense (overview cells with 2–6 labels, settings lists, Alle Geräte with 32 rows) and its recycling views rebind texts while scrolling. | S3 measures label creation, text change and a row rebind on the Q60R before P11; pools of labels set only on change; rebinding spread over calm frames (`Ui.Later`); whole views built ahead by the `Prebuilder`; AOT (`prefer_dotnet_aot`) for JIT time; a per-frame label budget in the plan's rules once S3 has the number |
| 1b | **DALi text layout differs** from Android's and render.py's: no baseline API (line height ≈ 1.39 × size measured on the Frame), its own word wrap and ellipsis, `NaturalSize` only after layout, another default font. | S3's baseline formula and wrap rules; Roboto shipped (decision 3); `Fitted`/`Ellipsized` ported as labels measured once per text and width and cached; multi-line titles with `MultiLine` + `LineWrapMode` word, checked against render.py's wraps in the preview |
| 2 | **The design's look under API 5** (no `CornerRadius`, no canvas, no runtime baking): rims and the seam at every radius, 16:10/2:3/round pictures, shades, gradient backgrounds with art at 24 %, item backgrounds per selection. | S3 builds exactly these; generated 9-patches per radius token and state (`specs/design.py`), `AlphaMaskURL` masks per shape (API 5 has them), `GradientVisual` (API 5) for gradients, static page art baked on the Mac (P04), item art as two layers; preview compares against the references |
| 3 | **Player over the video plane**: the menu's panels and stills over 4K video, subtitles drawn by Navi, track/speed/fit switching, the TV's decoders (Samsung dropped DTS), a transparent window with hidden layers. | S4 on the Q60R first; API 5 has `AudioTrackInfo`, `SubtitleTrackInfo`, `SetSubtitleOffset`, `SetPlaybackRate`, `DisplaySettings.Mode`, `AdaptiveVariants`; panels built only while open (Android's rule); P23's open device checks |
| 4 | **The contract and config rework breaks the deployed TVs**: per-TV inputs, the NaviBox path, tokens, two processes writing one file. | P01 migrates v1 with fixtures of both TVs' shapes and keeps the old API as wrappers; P02 keeps NaviBox behind the new contracts and a `Legacy` bridge for today's pages; ApiCheck's three-process write; no TV deploy until a wave is green in the preview |
| 5 | **NUI performance and memory** on .NET Core 2.1 (JIT, GC finalizers of NUI handles, 1.2–2 s cold start today). | The pages prebuilt one step per idle moment like Android; no NUI value objects per frame (rule); P29 measures both TVs; AOT |
| 6 | **Preview fidelity**: the NUI stub on macOS is not DALi (fonts, blending, 9-patch borders, masks). | Compare layout, texts and focus, not pixels; `tools/shot.py` uses the same images; final looks on the TVs in P29 |
| 7 | **Parallel agents on shared files.** | P00's rails (generated i18n + `.tizen.json`, discovered checks, per-area asset specs), partial `Config`, frozen contracts, the page table written once with placeholder files, the ownership table in 0.3 |
| 8 | **Spotify and Tailscale may not be possible** on a Samsung TV (Widevine in a WebView; native code and SOCKS on .NET Core 2.1). | Spikes S1/S2 first; the TV's Spotify app stays the device; both packages are conditional |
| 9 | **Focus behaviour drifts** (Android's focus search vs Tizen's rows). | `FocusFinder` ports Android's rules and is checked in CoreCheck; the pages' explicit paths are coded as explicit neighbours like Android's `nextFocus*` |

## 5. Decisions for the owner

Taken by the orchestrator as defaults on 2026-11-26 (reversible; the owner may overrule): 2 (direct plugins first, the
box for the rest; `services.<capability>` still overrides per TV), 3 (Roboto shipped), 4 (the TV's Spotify app stays
the device until S1 says otherwise), 5 (no Tailscale for now). Open: 1 (TV time) — until the owner's go, S3 and S4 run
in the preview and on paper only, and every TV check stays an „open device check“.

1. **TV time for the port.** S3 and S4 are only meaningful on the Q60R (the weakest TV), P29 needs both TVs.
   Recommendation: allow one Q60R session each for S3 and S4 now, the Frame for spot checks after waves 4 and 6, both
   TVs for P29.
2. **Who serves the data.** Today the automatic choice is „the Navi box while it is provisioned, else the direct
   plugin“. The design needs rooms, pushed states, the full library and playback info, which the box's API does not
   serve. Recommendation: direct plugins first where they are set up (Home Assistant, Jellyfin, Spotify, PSN,
   Nintendo), the box for live TV, routing, images and any area without a direct login.
3. **One font.** Ship Roboto (Apache-2.0, what Android draws) in the tpk and load it with
   `FontClient.AddCustomFontDirectory`, so texts measure like the references. Recommendation: yes (fallback: the TV
   font, if S3 finds it does not load on Tizen 5.0).
4. **Spotify playback.** Recommendation: keep the TV's Spotify app as the Connect device; build P31 only if S1 finds a
   working Widevine WebView.
5. **Tailscale on Samsung TVs.** Recommendation: not now (both TVs are at home); P32 only if a friend's Samsung TV needs
   Jellyfin.
6. **Not a choice, for information:** Tizen keeps migrating its config (the TVs' inputs live in it), the admin token
   comes from the developer server, and the „Player“ row (Moonfin) stays Android-only.

## 6. Reference states

The Android reference shots (281) are `build/android-ref/<design>/<area>/<nn>-<state>.png`, from the time Android had
two designs; `manifest.json` (`shots[]`: `file`, `page`, `state`, `config`, `navi_state`, `steps`) is the authority. A
shot's **id** is its file without the design folder and `.png` (`watch/16-movie-details`, `tools/reference_shots.py`);
the plan cites ids (`nn` counts per folder, so packages cite the whole id). Replayed are the design's 146 shots and the
old design's 19 player shots (the same player); its other 116 went with it on 2026-11-28. List them with
`python3 -I -c "import json;[print(s['file'],'|',s['page'],'|',s['state']) for s in json.load(open('manifest.json'))['shots']]"`
inside `android-ref/`.

**How the shots were taken, and what the preview must match:** `ui.demo = true` everywhere; language `de`; taken
2026-11-26 between 21:00 and 22:00, so the greeting is „Guten Abend.“ (the preview runs with `NAVI_CLOCK`, P01); the
**fairy is on** in every shot — she moves, so her position is ignored when comparing (compare the focus, not her). The
manifest's `steps` use the API (`POST /api/v1/navigate …`, `PATCH /api/v1/config`): in the preview they map to
LocalServer's `POST /navigate` (same body, P10; arguments completed by P28) and `POST /config` (0.5); key steps to
`scripts/preview.sh key …`.

The plan's state names (used in section 2) and their reference ids:

| Plan state | Android reference id(s) |
|---|---|
| `start/design` | `start/01-design-nothing-selected` … `05-design-home-selected` |
| `start/cards`, `cards-control` | `start/06-cards-nothing-selected`, `07`, `08`, `10`, `12-…-focused`; `09-cards-music-inner`, `11-cards-play-inner`, `13-cards-home-inner` |
| `start/fairy` | her resting spot: `start/01-design-nothing-selected`; bubble: `start/14-fairy-bubble`; fairy off: none |
| `subpage/phone`, `subpage/setup`, `subpage/pair` | `subpages/01-phone`; `03-setup-spotify`, `04-setup-jellyfin-unreachable`; `05-pair-prompt` (`02-share` is platform-specific) |
| `subpage/wizard` | `wizard/01-welcome`, `03-tv`, `04-tv-choose` (the wizard from Einstellungen; `02-box-permission` is platform-specific) |
| `watch/movies-for_you`, `series-for_you` | `watch/01-movies-for-you`, `02-movies-for-you-row`, `03-movies-for-you-row-scrolled`; `21-series-for-you` |
| `watch/genres` | `watch/13-movies-genres`, `14-movies-genre-results` |
| `watch/details` | `watch/16-movie-details` … `19-movie-details-similar`; Liste: `15-movies-list`, `20-movies-list-filled` |
| `watch/episodes` | `watch/22-series-episodes` … `25-series-season1` |
| `watch/live`, `apps` | `watch/27-live-guide`, `28-live-guide-moved`, `30-live-list`, `31-live-cards` (the guide in all four: it is the only live TV view); `29-apps` |
| `watch/empty`, `loading`, `overview-az` | none (no shot of the status views, loading or the A–Z bar: check against render.py's 19/43 and Android's docs/design.md) |
| `watch/overview-poster`, `-wide`, `-list`, `-compact` | `watch/04-movies-all-poster`, `05-movies-all-wide` (`26-series-all-wide`), `06-movies-all-list`, `07-movies-all-compact`; chooser: `08-movies-all-chooser-focused` |
| `watch/overview-panel` | `watch/09-movies-all-darstellung-panel` … `12-movies-all-sort-panel` |
| `music/albums`, `artists`, `playlists` | `music/01-library`, `02-library-tabs`, `15-library-row-scrolled`; `03-artists`; `04-playlists`, `05-radio` |
| `music/grid` | `music/17-albums-all`, `19-albums-all-scrolled` |
| `music/album`, `artist` | `music/08-album`, `09-album-track`, `06-playlist`, `07-playlist-track`; `10-artist`, `11-artist-albums` |
| `music/player`, `queue`, `output` | `music/12-player`, `13-player-paused`, `16-player-room-focused`; `14-player-queue`; `18-audio-output` |
| `play/consoles`, `connected` | `play/01-consoles` … `04-games-row`; `05-tab-connected` |
| `play/hdmi-connecting`, `hdmi-nosignal` | `play/06-hdmi-connecting`; `07-hdmi-no-signal` |
| `play/sources`, `details` | `play/08-sources`; `09-source-details` … `11-source-details-xbox` |
| `home/overview`, `all-devices` | `home/01-overview`, `12-overview-favorites`; `02-all-devices`, `03-all-devices-down` |
| `home/room`, `scenes`, `scene`, `scene-done` | `home/15-room`, `16-room-down`; `19-room-scenes`, `22-scenes-top`; `20-scene`, `23-scene-2`; `21-scene-confirmation` |
| `home/light`, `blinds`, `heating` (+ media, unreachable) | `home/04-light-control` … `07-light-control-favorite`; `08-blinds-control`; `09-heating-control` … `11-heating-off`; `17-media-control`, `18-unavailable-device` |
| `home/favorites-edit` | `home/13-favorites-edit`, `14-favorites-edit-down` |
| `settings/areas`, `<category>` | `settings/01-areas` … `03-areas-system`; `04…05` general, `06…07` look, `08…09` sounds, `10…12` watch, `13` music, `14…15` sources, `16…18` home, `19…21` services, `22…24` system |
| `settings/choice` (choice pages) | `settings/25-choice-language`, `26-choice-startstyle`, `27-choice-design` (the Design row, gone since 2026-11-28), `28-choice-subtitle-mode` |
| `search/keyboard`, `hits`, `results`, `none` | `search/01-keyboard`, `06-recent-searches`; `02-live-hits`, `03-hit-focused`; `04-all-results`, `05-hit-opened`; `07-no-hits` |
| `profile` | `profile/01-profile`, `02-profile-bottom` |
| `player/overlay`, `menu-bar` | `player/02-chrome-playing`; `03-paused`, `04-seek-while-paused`, `05-bar-audio-focused`, `15-episode-paused`; `01-paused` (taken in the design) |
| `player/panel-audio` … `panel-info` | `player/06-menu-audio`, `07-menu-subtitles` (`02-menu-subtitles`, taken in the design), `08-menu-quality`, `09-menu-speed`, `10-menu-picture`, `11-menu-chapters`, `16-menu-episodes`, `12-menu-info` |
| `player/resume`, `next-episode` | `player/13-resume-question`; `14-next-episode`; also `01-intro-skip` (Marks) and `17-error` (error view) |
| Leistungsanzeige (P29) | none replayed: the old design's `debug/01-perf-overlay`, `02-perf-overlay-settings` show the same plate (`03-dirty-regions` is platform-specific) |
