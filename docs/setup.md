# Setting Navi up on a Samsung TV

The details behind the README's „Install on your Samsung TV“: what each step does, what only a person can do, every
service, and what to do when something does not work. Agents follow `CLAUDE.md` → „Setting up for a new household“,
which runs these steps in order. The UI texts are quoted as the TV shows them in German.

| Step | Who | How |
|---|---|---|
| 1. Tools on the Mac | the Mac | `scripts/setup.sh` |
| 2. Developer mode on the TV | **a person at the TV** | Apps → 1 2 3 4 5 |
| 3. Name the TV, check | the Mac | `~/.config/navi-tizen/tv.env`, `scripts/doctor.sh` |
| 4. Samsung certificate | the Mac + **the person's Samsung login** | `scripts/cert.sh` |
| 5. Install and update | the Mac | `scripts/deploy.sh` |
| 6. Wizard, pairing, logins | **a person at the TV and on the phone** | the wizard, the phone page |
| (6.) Values from the Mac | the Mac, values from files or the clipboard | `tools/plugin_setup.py` |

## 0. What is needed

- **TV:** a Samsung TV from 2019 or newer (Tizen 5.0 or later; Navi is built for TizenFX API 5, which 2018 and older
  TVs do not have). `scripts/doctor.sh` tells the model year; in the model name it is the letter after the series
  number: R = 2019 (QE65Q60**R**, UE55**R**U7100), T = 2020, A = 2021, B = 2022, C = 2023, D = 2024; N/NU and M/MU are
  2018 and 2017. So far Navi ran on a 2019 Q60R only (`docs/device-checks.md` lists what is still to be checked on a TV).
- **Mac:** Apple Silicon or Intel, in the same network as the TV, ≈ 1 GB free. Apple's Command Line Tools
  (`xcode-select --install`: git, python3, openssl) and on Apple Silicon Rosetta 2 (`softwareupdate --install-rosetta
  --agree-to-license`; Samsung ships `sdb` for macOS as x86_64 only). Google Chrome only for the Mac preview's
  screenshots and the asset tools, not for installing.
- **Accounts:** a free Samsung account (account.samsung.com) for the certificate; the services' own accounts, each
  optional (below).
- **Network:** give the Mac and the TV fixed addresses in the router (a DHCP reservation). The TV trusts exactly one
  Mac address in developer mode, and the scripts and the phone page find the TV by its address.

## 1. Tools on the Mac

```
git clone https://github.com/pburkhalter/NaviTizenOS.git && cd NaviTizenOS
scripts/setup.sh
```

Puts every tool into the repo's `.tools/` folder (git-ignored): the .NET SDK 8, the NuGet packages, Samsung's `sdb`
2.2.91 and the font Roboto, all pinned and checked by SHA-256. Nothing goes into the system or the home folder;
deleting `.tools/` removes it all. The first build later also downloads Samsung's Tizen.NET SDK from NuGet into
`.tools/`. Details: README → „Develop on a Mac“. The Android app's checkout (`NaviAndroidTV`) is not needed.

## 2. Developer mode on the TV (a person)

1. Switch the TV on and open **Apps** (Smart Hub).
2. Press **1 2 3 4 5** on the remote. A Smart Remote without number keys: its **123** key shows them on screen.
3. Switch **Developer mode** to **On** and enter the Mac's address as **Host PC IP** (`scripts/doctor.sh` prints it
   as „this Mac's address“; or `ipconfig getifaddr en0`). OK.
4. Restart the TV: hold the power key until it switches off and on again (or unplug it for 30 seconds). Apps then
   shows „Developer mode“ at the top.

The Mac then reaches the TV over `sdb` (port 26101), and Navi's developer server (port 8765) answers this Mac — with
its developer token (step 5). When
the Mac's address changes, enter the new one the same way (`scripts/doctor.sh` notices). Switching developer mode off
removes every app installed this way, Navi included. Never turn developer mode on by sending remote keys: it is a
security switch for the person at the TV.

## 3. Name the TV and check

```
mkdir -p -m 700 ~/.config/navi-tizen
# the TV's address: Settings → General → Network → Network Status → IP Settings
echo TV=192.168.1.50 > ~/.config/navi-tizen/tv.env
scripts/doctor.sh
```

Every script takes the TV from its argument, else from `$NAVI_TV`, else from `tv.env` (`$NAVI_TIZEN_CERT` moves the
whole folder). `scripts/doctor.sh` changes nothing and prints one line per check — `ok`, `todo` with what to do, or
`note`: the tools, python3 and openssl, the certificate files (present, mode 600, passwords set, not expired), the TV
(answers, model year, developer mode on, this Mac as its host), `sdb`, whether the certificate holds this TV's device
ID, and once Navi is installed its developer server and its API. Run it until only the certificate (step 4) or nothing
is left.

## 4. The Samsung certificate

A Samsung TV installs only packages signed with an **author** certificate and a **distributor** certificate that
holds the TV's device ID (DUID); both come from Samsung's certificate service for a Samsung account. (The 2019 Q60R in
developer mode also took the SDK's test signature, which `scripts/deploy.sh` uses when no certificate is there; newer
TVs may refuse it. Make the certificate before the first install anyway: changing the author later means uninstalling
Navi first.)

```
scripts/cert.sh
```

1. It reads the TV's DUID over `sdb` (`sdb shell 0 getduid`) into `~/.config/navi-tizen/duids.txt`.
2. `tools/samsung_cert.py` makes the keys on this Mac (they never leave it) and opens Samsung's login page in the
   browser. **The person logs in with their Samsung account** in that browser, on this Mac: Samsung's page hands the
   login back to `http://localhost:4794`, where the tool waits (up to 15 minutes). No Tizen Studio is needed.
3. Samsung issues both certificates; the tool writes `author.p12`, `distributor.p12` and `signing.env` (random
   passwords) with mode 600, plus the certificates' public parts (`author.crt`, `distributor.crt`).

**Back up** `~/.config/navi-tizen` (a password manager or an encrypted backup): every update of Navi must be signed
with the same author certificate, and these files exist only there. A new Mac: put the files back into
`~/.config/navi-tizen/` (mode 600).

- **Another TV:** `scripts/cert.sh <its ip>`. The author stays; the distributor certificate is made again with every
  TV the current one holds plus the new one (the person logs in once more).
- **Expired:** the distributor certificate is valid for about a year (`scripts/doctor.sh` shows until when);
  `scripts/cert.sh` makes a new one for the same TVs.
- By hand: `python3 -I tools/samsung_cert.py --duids-file <file> --out ~/.config/navi-tizen --open`
  (`--distributor-only` keeps the author). It works with macOS's own python3 and openssl.

## 5. Install and update

```
scripts/deploy.sh
```

Builds the Release package, signs it with the certificate from `~/.config/navi-tizen`, pushes it to the TV and
installs it with the TV's own installer (Samsung TVs refuse `sdb install`), starts Navi and prints its diagnostics
(`/diag` on port 8765) and the API's health (port 8770). The first run also makes this Mac's developer token
(`~/.config/navi-tizen/dev_token`, secret, mode 600) and builds its SHA-256 into Navi: Navi's developer server (port
8765: diagnostics, screenshots, `tools/plugin_setup.py`) answers only requests that carry that token, from this Mac or
the TV itself. A Navi installed from another Mac answers 401 here (deploy again from this Mac); a Navi built without a
token (e.g. a release someone hands on) has no developer server at all. An update is the same command; Navi's settings and logins
stay on the TV. Navi then sits in the TV's Apps; move it to the home row with the remote. It is an app, not the TV's
home screen: the Home key stays Samsung's.

**Navi at power-on:** Samsung's „Autorun Last App“ (Settings → General → Smart Features; „Autorun Smart Hub“ off)
brings Navi back after standby when Navi was in front at power-off. Standby ends every app; nothing else can start
Navi again.

## 6. First start: the wizard and the phone page

On its first start Navi opens the wizard („Willkommen bei Navi“) and again under Einstellungen → Allgemein →
„Assistent starten“ (Einstellungen is the gear at the top). A rail at the top names every step (✓ done, a dashed ring
skipped); each step has its words at the left and its panel at the right, and one bar at the bottom: „‹ Zurück“ ·
„Überspringen“ · „Weiter ›“. Every step but the media library can be skipped; a skipped one is caught up under
Einstellungen or with „Übersprungenes einrichten“ on „Fertig“. A step that needs typing shows its own QR code to its
part of **the phone page**; the TV follows the phone and goes on by itself when the service is ready. The steps:

1. **Willkommen** — the language (Deutsch, English, Automatisch). Another language restarts Navi, which comes back at
   the next step.
2. **„Fernseher“** — „Dieser Fernseher · Koppeln“: pairing for inputs and volume (below). „Nicht koppeln“ works too:
   then Navi switches no inputs.
3. **„Quellen“** — consoles, players and a TV box as a list (below); passed over without a paired TV.
4. **„Mediathek“** (needed) — the Jellyfin servers Navi finds at home, the address entered before, or „Andere
   Adresse“ on the phone; then Quick Connect on the TV (below) or „Stattdessen mit Passwort am Handy“. „Weiter“ stays
   dimmed until the library is connected („Ohne Mediathek geht es nicht weiter“).
5. **Spotify** — its QR code and four steps on the phone (below).
6. **„Zuhause“** — Home Assistant: Navi looks for it at home and takes its address; the token goes in on the phone.
7. **„Anfragen“** — Seerr's address on the phone; each profile then signs in by itself.
8. **„Konsolen“** — PlayStation and Nintendo, each its own login on the phone.
9. **„Profile“** — the library's accounts on this TV and whether Navi asks who watches; more accounts and PINs on the
   phone.
10. **„Fertig“** — every step with ✓, „später“ (and where to catch up) or „–“; „Zu Navi“.

Navi finds Jellyfin (its UDP question on port 7359) and Home Assistant (mDNS) on the home network itself; a server on
another network or one that does not answer is typed on the phone page.

**The phone page** (`https://<TV>:8770/setup`; later Einstellungen → Allgemein → „Am Handy einrichten“): scan the QR
code — the PIN is in it — or type the address and the PIN the TV shows. The phone warns about the TV's certificate
(Navi makes its own, self-signed): accept it once (Safari: „Details einblenden“ → „diese Website besuchen“; Chrome:
„Erweitert“ → „Weiter zu …“). The page works in the Mac's browser too. It has one section per service with the
buttons to the providers' pages, values to copy and fields; each field is saved on its own (the TV says
„Gespeichert“). **Enter a service's address before its token**: a new address removes the service's tokens. Further
sections: „Zuhause“ (which Home Assistant devices and scenes Navi shows), „Quellen aufwecken“ and
„Hintergrundmusik“. The session lasts 30 minutes.

**From the Mac instead (agents):** `tools/plugin_setup.py` sets the same fields through Navi's developer server, which
answers only the Mac the TV's developer mode trusts, with the developer token `scripts/deploy.sh` built in (the tool
reads it from `~/.config/navi-tizen/dev_token`). Secret values come from a file or the clipboard, never from the
command line:

```
python3 -I tools/plugin_setup.py status                          # every service: ready, or what it still needs
python3 -I tools/plugin_setup.py show spotify                    # its steps: links, values to copy, fields
python3 -I tools/plugin_setup.py set jellyfin url http://192.168.1.5:8096
python3 -I tools/plugin_setup.py set homeassistant token --clipboard   # copied in the browser just before
python3 -I tools/plugin_setup.py check homeassistant             # read-only: reachable, token accepted
```

Einstellungen → Dienste & Zugänge lists every service with its state; OK on one opens its setup (Quick Connect,
pairing) or its section of the phone page.

## Services

Each is optional; a service that is not set up says so where it would appear. Jellyfin and Home Assistant have no
address until you enter yours: until then they say „Nicht eingerichtet“.

### Samsung TV: inputs, volume, power

The wizard's „Fernseher“ (or Einstellungen → Dienste & Zugänge → Samsung-Fernseher): „1/2 Eingänge: am Fernseher
„Zulassen“ wählen …“ — choose **„Zulassen“** on the TV with the Samsung remote within 30 seconds — then „2/2 Tasten:
nochmals „Zulassen“ wählen …“ for volume and keys, then „Gekoppelt.“. Navi talks to the TV it runs on, locally
(Samsung IP Control on port 1516 or 1515, the remote API on 8002); no cloud. Input switching needs **IP Remote** on:
Settings → All Settings → Connection → Network → Expert Settings → IP Remote on 2022 and newer TVs, Settings →
General → Network → Expert Settings → IP Remote on older ones (Samsung's IP Control worksheet). Where IP Control does
not answer at all (IP Remote off, or a model without it), the step pairs the remote alone — one „Zulassen“ — and ends
with „Gekoppelt.“ and that menu path: volume and keys work, the inputs do not until IP Remote is on and the step runs
again. A refused or missed prompt: run the step again.

### Consoles, players and Live-TV (external sources)

The wizard's „Quellen“ → „Neue Quelle“ → the kind („Konsole“, „Abspielgerät“, „Andere“, „Live-TV“) → the device
(PlayStation 5, Nintendo Switch, Xbox, Apple TV, Blu-ray-Player, …); Navi then waits („schalte jetzt am Fernseher
darauf“): switch the TV to that device's input with the remote's Source key; Navi notices the input (it needs the
pairing above) and comes back. OK on a source in the list: „Eingang erkennen“ again, its category, hide or show it. Consoles appear on Spielen, players on
Ansehen. **Live-TV** is a TV receiver box on an HDMI input, set up as a source of the kind „Live-TV“: Ansehen then has
„Live-TV“, and OK switches the TV to that input (HDMI-CEC, Samsung's Anynet+, wakes the box). „Quellen aufwecken“ on
the phone page picks a Home Assistant button or scene that wakes a device before the switch (e.g. a console that the
network does not wake).

### Wingo TV or blue TV (Live-TV with the programme guide)

With Swisscom's TV app installed on the TV (Wingo TV or Swisscom blue TV, from Samsung's app store, signed in there),
Ansehen's Live-TV shows the programme guide: 20 channels by default, logos and what is on from Swisscom's public guide.
OK on a channel opens it in the app: the running broadcast's page, where the person presses play; when the app runs
already, it comes up as it was. A TV box set up as a „Live-TV“ source shows as the guide's first row. Nothing to sign
in in Navi. The phone page's „Swisscom TV“ section adds or removes channels („29 VOX“), switches between Wingo TV and
blue TV (Navi takes the installed one, Wingo first) and turns the guide off. The guide comes only while Ansehen shows.

### Jellyfin (Ansehen)

1. Quick Connect must be on in Jellyfin (Dashboard → General → „Enable Quick Connect“).
2. The address: the wizard's „Mediathek“ lists the servers it finds at home („Verbinden“); else the phone page →
   Jellyfin → „Jellyfin-Adresse“: `http://<server>:8096`.
3. On the TV: the wizard's „Mediathek“ (Quick Connect follows the address), or Einstellungen → Dienste & Zugänge →
   Jellyfin: the TV shows a code („Warte auf Bestätigung …“).
4. In Jellyfin on the phone or in a browser, logged in as the person who watches: the profile → **Quick Connect** →
   enter the code. The TV says „Verbunden als …“. The code is valid for five minutes.

Navi plays with its own player and reports the progress to Jellyfin.

### Home Assistant (Zuhause)

Best with a user of its own that is no administrator:

1. In Home Assistant as an administrator: Settings → People → „Add person“: name „Navi TV“, „Allow person to login“
   on, a user name and password, „Can only log in from the local network“ on, „Administrator“ off.
2. Log in as that user (a private browser window): the profile (bottom left) → **Security** → „Long-lived access
   tokens“ → „Create token“, name it after the TV, copy the token (Home Assistant shows it once).
3. The phone page → Home Assistant: first „Home-Assistant-Adresse“ (`http://<home-assistant>:8123`), then
   „Langzeit-Token“. Or from the Mac: `tools/plugin_setup.py set homeassistant url …`, then
   `tools/plugin_setup.py set homeassistant token --clipboard` right after copying it.
4. The phone page → „Zuhause“: which weather Start's Zuhause card shows (Automatisch = the home's first weather
   entity), which scripts or scenes are scene buttons, and the favourites (at most six; the card shows the first two).
   A fresh Navi has none; Zuhause shows Home Assistant's rooms and scenes.

A token for each TV is best (revocable one by one in Home Assistant). Navi reads the states over one WebSocket and
switches through Home Assistant's services; everything it uses works for a non-admin user.

### Spotify (Musik)

Spotify needs a developer app of your own (free; the account needs Premium) — one made for Home Assistant works too.
The phone page's Spotify section guides through it:

1. „Spotify-Entwicklerportal öffnen“ (developer.spotify.com/dashboard) → „Create app“ (or your app → „Edit“). Under
   **Redirect URIs** register exactly **`http://127.0.0.1:8770/callback/spotify`** (the phone page shows it with a
   copy button). Spotify accepts only HTTPS addresses or this loopback form, not a TV's address in the home network,
   so the same URI fits every TV. Tick **„Web API“**, save, and copy the app's **Client ID**.
2. Paste the Client ID on the phone page (it is not secret; Navi needs no client secret).
3. „Mit Spotify anmelden“ and log in.
4. The browser then ends on **„Seite nicht erreichbar“**: that is expected. Its address
   (`http://127.0.0.1:8770/callback/spotify?code=…`) points at the phone itself and carries the login: copy the whole
   address from the address bar and paste it on the phone page. From the Mac (the login opened from
   `tools/plugin_setup.py show spotify`): copy the address, then `tools/plugin_setup.py set spotify callback --clipboard`.
5. The TV's own Spotify app must be installed and signed in with the same account („Spotify auf dem Fernseher
   öffnen“, then scan its QR code with the phone): Navi plays through it as a Spotify Connect device.

The login lasts six months (Spotify's limit), then the phone page asks again. In Spotify's Development Mode only the
app's owner and the accounts added under the app's „User Management“ can log in.

### PlayStation (Spielen: recently played, playing now)

Unofficial (as the TV and the phone page say): it uses the PlayStation App's own sign-in, not a public interface, and
may stop working at any time; Navi is not affiliated with Sony.

1. The phone page → PlayStation → „1. Bei PlayStation anmelden“ (playstation.com), best in a private browser window.
2. „2. NPSSO anzeigen“ (`https://ca.account.sony.com/api/v1/ssocookie`): the page shows `{"npsso":"…"}`.
3. Copy all of it into „3. Den Wert von „npsso“ (64 Zeichen) einfügen“ (Navi takes the value out). From the Mac:
   `tools/plugin_setup.py set psn npsso --clipboard`.
4. Close the private window **without logging out**: logging out makes the NPSSO invalid.

The NPSSO lasts about 60 days; Navi renews its own login with it until then, then the phone page asks for a new one.
The recently played games belong to the source with the id `ps5` (the wizard's „PlayStation 5“).

### Nintendo (Spielen: recently played)

Unofficial (as the TV and the phone page say): it uses the Nintendo Store app's own sign-in, not a public interface,
and may stop working at any time; Navi is not affiliated with Nintendo.

1. The phone page → Nintendo → „1. Bei Nintendo anmelden“ and log in.
2. Nintendo then shows „Diese Person auswählen“: long-press the button (on a Mac: right-click) and „Link kopieren“.
3. Paste it into „3. Kopierten Link einfügen“ (it starts with `npf5c38e31cd085304b://auth`). From the Mac:
   `tools/plugin_setup.py set nintendo link --clipboard`.

The login lasts about two years. The play history belongs to the source with the id `switch` (the wizard's „Nintendo
Switch“); Nintendo updates it up to a day late.

## Control from outside (optional)

Navi's API and MCP (`https://<TV>:8770`, `docs/api.md`) let Home Assistant or an agent control it: a client asks with
`POST /api/v1/pair`, the TV shows „… möchte Navi steuern.“ with a code, and the person chooses „Zulassen“. Clients are
listed and revoked under Einstellungen → Dienste & Zugänge; „Steuerung von aussen“ switches REST and MCP off.

## When something does not work

- **First:** `scripts/doctor.sh` — it names the missing piece.
- **„sdb cannot connect“ / deploy hangs:** developer mode off, or the TV trusts another Mac address (doctor says
  which): step 2 again, restart the TV. The TV must be on, not in standby.
- **The install fails with a signature or certificate error:** no certificate, or one without this TV
  (`scripts/cert.sh`); after changing the author certificate, delete Navi on the TV once (in Apps' settings), then
  deploy again.
- **„deploy: which TV?“:** `tv.env` is missing (step 3).
- **The developer server answers 401 (doctor, `tools/plugin_setup.py`, `tools/shot.py`):** this Navi was built on
  another Mac or before this Mac's token existed: `scripts/deploy.sh` again from this Mac. No answer at all on 8765: a
  Navi built without a token (not by `deploy.sh`) has no developer server; the phone page still works.
- **The phone page says „Der Hintergrunddienst von Navi antwortet noch nicht“:** close Navi and open it again (the
  service starts with Navi; standby ends it).
- **A service says „Token fehlt“ or its login expired:** Einstellungen → Dienste & Zugänge shows which; the phone
  page renews it.
- **Navi answers nothing after standby:** open it once from Apps (or turn on „Autorun Last App“, step 5).
