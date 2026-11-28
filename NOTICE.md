# Third-party notices

All of Navi's repository, code and media, is under the MIT licence ([`LICENSE`](LICENSE)). This file lists what the tpk ships of others, and what
the repository only uses while building, previewing or testing. The licence texts travel with the tpk
(`src/Navi/res/licenses/navi.txt`, `src/Navi/res/fonts/OFL.txt`) and are listed on the TV under Einstellungen →
System → Open Source.

## Shipped in the tpk

| Part | Where | Licence |
|---|---|---|
| Material Symbols (Google), the icons | `src/Navi/res/images/icon_*.png` (baked by `tools/assets/gen.py` from the Android app's vector drawables) | Apache-2.0 |
| Roboto (Google), the font | `src/Navi/res/fonts/Roboto-*.ttf` | SIL Open Font License 1.1 |

The tpk's code is Navi's own (`Navi.dll`, `Navi.Core.dll`, `NaviService.dll`); TizenFX and the .NET runtime are the
TV's, not shipped.

Navi's own media — the design's art (`res/design`), the console pictures (`res/sources`, without brand logos), the
weather pictures (`res/weather`), the sounds and the song „Waldlicht“ (`res/sounds`) — come from the Android app
(NaviAndroidTV; `tools/design_sync.py` brings the pictures), were made for Navi and are MIT like the code. The
weather pictures were generated with an image model; their provenance (C2PA) is embedded in the originals
(NaviAndroidTV, `art/weather/*.png`).

## Not shipped

- **Build tools:** the .NET SDK 8 (Microsoft), `Tizen.NET.Sdk` 1.2.1 and the TizenFX API 5 reference assemblies
  (`Tizen.NET` 5.0.0.14629) from NuGet, Samsung's `sdb` — each under its own licence, fetched by `scripts/setup.sh`
  into the git-ignored `.tools/`, never part of the repo or the tpk.
- **Mac preview** (`tools/preview`): a stand-in for TizenFX API 5 written for this repo, checked against the API 5
  reference assemblies; Google Chrome draws `tools/shot.py`'s pictures (not part of the repo).
- **Spotify Web Playback SDK:** not used on Tizen; Spotify plays through the TV's own Spotify app (Connect).

## Trademarks

Samsung, Tizen, PlayStation, PS5 (Sony Interactive Entertainment), Nintendo Switch (Nintendo), Xbox (Microsoft),
Swisscom, Wingo, blue TV, Spotify, Jellyfin, Home Assistant, Android and Google are trademarks of their owners. Navi
is not affiliated with or endorsed by any of them; the names only say what Navi works with. The PlayStation and
Nintendo plugins are unofficial (README).
