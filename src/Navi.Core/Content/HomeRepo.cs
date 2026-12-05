using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Net;
using Navi.Core.Util;
using static Navi.Core.Strings;

namespace Navi.Core.Content
{
    /// <summary>
    /// The home for the pages (Android's content/HomeRepo.kt; docs/design.md → layers): rooms, states and actions of the
    /// configured <see cref="IHomeControl"/> (<see cref="PluginRegistry.Home"/>; with config ui.demo the demo home while no
    /// real home is ready). UI-free; the pages and Start's Zuhause card read it, nothing in them talks to the plugin.
    /// Requests run on worker threads (<see cref="Bg.Io"/>) and answer on the main thread; rooms and scenes are cached
    /// (<see cref="AsyncCache"/>).
    ///
    /// States are pushed, never polled: a page opens <see cref="Watch"/> for the entities it shows while it is visible and
    /// disposes it when it is hidden (Home Assistant: one subscription on its shared WebSocket each). Pushes land in one
    /// cache that every page reads (<see cref="State"/>). Only a plugin without push (<see cref="IHomeControl.Watch"/> =
    /// null) is polled, every 10 s while a page shows it and a key was pressed in the last 10 minutes.
    ///
    /// Actions are optimistic: the cache takes the new value at once (the pages show it), the call runs on a worker thread,
    /// and the pushed state corrects it. Pushes for an entity whose level or target was just set here wait
    /// <see cref="HoldMs"/> (a slider held must not jump back to an intermediate value); then the newest one applies. A
    /// failed call reports its message and asks the real state again.
    ///
    /// The API (remote frontends, agents) uses the same cache and actions through the "blocking" variants at the end
    /// (<see cref="StatesBlocking"/>, <see cref="ToggleBlocking"/>, <see cref="RunBlocking"/>: awaited off the main
    /// thread; the service opens no watches) and the phone page's picker its lists (<see cref="EntitiesBlocking"/>).
    ///
    /// The owner's scenes for Zuhause and the API are this TV's config home.scenes (<see cref="Choice()"/>); Start's
    /// weather is config home.weather, else the home's first weather entity (<see cref="Weather()"/>; the tiles are gone,
    /// owner 2026-11-28).
    /// </summary>
    public static partial class HomeRepo
    {
        const string Tag = "NaviHome";
        /// <summary>Rooms and scenes change rarely (Home Assistant's registries; the plugin caches them as long).</summary>
        const long RoomsTtlMs = 10 * 60_000L;
        /// <summary>How long pushes for an entity changed here wait before they apply.</summary>
        const long HoldMs = 1500L;
        /// <summary>States a push did not bring this long after a watch opened are asked once.</summary>
        const long MissingMs = 1500L;
        const long PollMs = 10_000L;

        /// <summary>
        /// A scene or script to offer as "Szene": run through <see cref="IHomeControl.RunScene"/> with [Action] (the plugin's
        /// own word, "" = its natural action) on [Target] ("" when the action needs none; [Id] is then the action). [RoomId]
        /// its room (null = home-wide or unknown), [Members] the entities it sets (empty = unknown).
        /// </summary>
        public sealed class Scene
        {
            public string Id { get; }
            public string Name { get; }
            public string Action { get; }
            public bool Confirm { get; }
            public string RoomId { get; }
            public IReadOnlyList<string> Members { get; }
            public string Target { get; }

            public Scene(string id, string name, string action = "", bool confirm = false, string roomId = null,
                IReadOnlyList<string> members = null, string target = null)
            {
                Id = id; Name = name ?? ""; Action = action ?? ""; Confirm = confirm; RoomId = roomId; Members = members ?? new string[0];
                Target = target ?? id;
            }

            /// <summary>A chosen scene (config home.scenes).</summary>
            public Scene(HomeScene s) : this(s.Id, s.Label, s.Action, s.Confirm, target: s.Entity) { }
        }

        /// <summary>
        /// The owner's scenes as Zuhause and the API show them: this TV's config home.scenes. [Ready] false and
        /// [Message]: not set up (none today).
        /// </summary>
        public sealed class HomeChoice
        {
            public bool Ready { get; }
            public string Message { get; }
            public IReadOnlyList<HomeScene> Scenes { get; }
            public HomeChoice(bool ready, string message, IReadOnlyList<HomeScene> scenes)
            { Ready = ready; Message = message ?? ""; Scenes = scenes ?? new HomeScene[0]; }
        }

        /// <summary>
        /// A room's own scenes among [list] (what <see cref="Scenes"/> gives for the room: its own, then the home-wide ones),
        /// when the home tells the scenes' rooms; else all of them.
        /// </summary>
        public static IReadOnlyList<Scene> RoomScenes(IReadOnlyList<Scene> list, string roomId) =>
            list.Any(s => s.RoomId != null) ? list.Where(s => s.RoomId == roomId).ToList() : list;

        sealed class Sub : IDisposable
        {
            public readonly HashSet<string> Ids;
            public readonly Action<EntityState> OnChange;
            public IDisposable Handle;
            public bool Closed;
            public IDisposable Poll;

            public Sub(IEnumerable<string> ids, Action<EntityState> onChange) { Ids = new HashSet<string>(ids); OnChange = onChange; }

            public void Dispose()
            {
                if (Closed) return;
                Closed = true;
                subs.Remove(this);
                Poll?.Dispose();
                Poll = null;
                CloseLater(Handle);
                Handle = null;
            }
        }

        static readonly Dictionary<string, EntityState> states = new Dictionary<string, EntityState>();
        static readonly List<Sub> subs = new List<Sub>();
        static readonly Dictionary<string, long> holdUntil = new Dictionary<string, long>();
        static readonly Dictionary<string, EntityState> held = new Dictionary<string, EntityState>();
        static IDisposable releaseTimer;
        /// <summary>The home the cached states, rooms and scenes belong to (main thread).</summary>
        static IHomeControl source;
        static readonly AsyncCache cache = new AsyncCache(Tag, RoomsTtlMs, 32);

        /// <summary>The home in use (<see cref="PluginRegistry.Home"/>: the demo one with ui.demo while no real home is ready), or null. Cheap, any thread.</summary>
        static IHomeControl Control() => PluginRegistry.Home();

        /// <summary>How the home stands (its name, set up or not, what to do), or null when there is no home plugin at all. Cheap.</summary>
        public static AreaStatus Status() => Control() is IHomeControl h ? AreaStatus.Of(h) : null;

        /// <summary>Why the last read of rooms or scenes failed (UI language; the status views say it), null after one that answered. Main thread.</summary>
        public static string LastError => cache.LastError;

        /// <summary>Whether OK can switch [id] (a tile, a mini tile on Start). Cheap, any thread.</summary>
        public static bool CanActivate(string id) => Control()?.CanActivate(id) == true;

        /// <summary>The home in use, after checking it is the one the caches belong to (another home: they are dropped). Main thread.</summary>
        static IHomeControl Current()
        {
            var h = Control();
            if (!ReferenceEquals(h, source)) { source = h; states.Clear(); cache.Drop(); held.Clear(); holdUntil.Clear(); weathers = new EntityInfo[0]; firstWeather = null; weatherHome = null; }
            return h;
        }

        /// <summary>Set up (no network, any thread).</summary>
        public static bool Ready() => Control()?.Status().Ready == true;

        /// <summary>The last known state of [id] (cached or pushed), or null.</summary>
        public static EntityState State(string id) => states.TryGetValue(id, out var s) ? s : null;

        /// <summary>A readable name for [id]: its state's name, else the home's <see cref="IHomeControl.FallbackName"/> (no network).</summary>
        public static string Name(string id) =>
            State(id)?.Name is string n && !string.IsNullOrWhiteSpace(n) ? n : Control()?.FallbackName(id) ?? id;

        // ---- the owner's scenes (config home.scenes) and Start's weather (config home.weather) -------------------------

        /// <summary>
        /// The owner's scenes now (no network; none on a fresh install since 2026-11-27). None chosen while the
        /// <see cref="DemoHome"/> stands in: its scenes (<see cref="DemoHome.SampleScenes"/>), so the demo looks as before
        /// (Android's HomeRepo.chosenScenes).
        /// </summary>
        public static HomeChoice Choice()
        {
            var cfg = PluginRegistry.Config;
            var demo = ReferenceEquals(Control(), DemoHome.Instance);
            IReadOnlyList<HomeScene> scenes = cfg?.HomeScenes();
            if (demo && (scenes == null || scenes.Count == 0)) scenes = DemoHome.SampleScenes;
            return new HomeChoice(true, "", scenes);
        }

        /// <summary>The owner's scenes, at once on [cb].</summary>
        public static void Choice(Action<HomeChoice> cb) => cb(Choice());

        /// <summary>
        /// The chosen scene [id] names (a favourite: its label and how it runs, whatever state its entity has, e.g. a switch
        /// used as „Gute Nacht“), or null (Android's chosenScene). Any thread.
        /// </summary>
        public static Scene ChosenScene(string id)
        {
            var s = Choice().Scenes.FirstOrDefault(c => c.Id == id);
            return s == null ? null : new Scene(s);
        }

        static volatile IReadOnlyList<EntityInfo> weathers = new EntityInfo[0];
        static volatile string firstWeather;
        /// <summary>The home <see cref="firstWeather"/> came from (another home in use: not known any more).</summary>
        static volatile IHomeControl weatherHome;

        /// <summary>The home's weather entities as they were asked last (<see cref="Weathers"/>; Einstellungen offers them). Any thread.</summary>
        public static IReadOnlyList<EntityInfo> KnownWeathers => weathers;

        /// <summary>
        /// Start's weather (config home.weather, chosen on the phone page or in Einstellungen → Zuhause), else the home's
        /// first weather entity once <see cref="Weather(Action{string})"/> has asked for it; null = none known (yet). Any
        /// thread (Android's HomeRepo.weather).
        /// </summary>
        public static string Weather()
        {
            var chosen = PluginRegistry.Config?.HomeWeather ?? "";
            if (chosen.Length > 0) return chosen;
            var first = firstWeather;
            return first != null && ReferenceEquals(weatherHome, Control()) ? first : null;
        }

        /// <summary>
        /// <see cref="Weather()"/>, asking the home for its weather entities when none is chosen nor known (cached like the
        /// rooms); [cb] on the main thread with the entity, or null when the home has none or could not be asked. Main thread.
        /// </summary>
        public static void Weather(Action<string> cb)
        {
            var w = Weather();
            if (w != null) { cb(w); return; }
            Weathers(_ => cb(Weather()));
        }

        /// <summary>Asks the home's weather entities into <see cref="KnownWeathers"/> (cached like the rooms); [cb] on the main thread. Main thread.</summary>
        public static void Weathers(Action<IReadOnlyList<EntityInfo>> cb)
        {
            var h = Current();
            if (h == null) { cb(new EntityInfo[0]); return; }
            cache.Get<IReadOnlyList<EntityInfo>>("weathers", list =>
            {
                if (list != null && ReferenceEquals(h, source)) { weathers = list; firstWeather = list.FirstOrDefault()?.Id; weatherHome = h; }
                cb(weathers);
            }, async () => (await h.Entities().ConfigureAwait(false)).Where(e => e.Kind == DeviceKind.Weather).ToList());
        }

        // ---- favourites (Zuhause, config home.favorites; main thread) ------------------------------------------

        /// <summary>The favourites in their order (at most <see cref="HomeFavorites.Max"/>).</summary>
        public static IReadOnlyList<string> Favorites() => HomeFavorites.Normalize(PluginRegistry.Config?.HomeFavorites ?? new List<string>());

        public static bool IsFavorite(string id) => Favorites().Contains(id);

        /// <summary>Adds [id] at the end; <see cref="HomeFavorites.Added.Full"/> when there are <see cref="HomeFavorites.Max"/> already.</summary>
        public static HomeFavorites.Added AddFavorite(string id)
        {
            var (list, r) = HomeFavorites.Add(Favorites(), id);
            if (r == HomeFavorites.Added.Added) PluginRegistry.Config.HomeFavorites = list.ToList();
            return r;
        }

        public static void RemoveFavorite(string id)
        {
            var cur = Favorites();
            if (cur.Contains(id)) PluginRegistry.Config.HomeFavorites = HomeFavorites.Remove(cur, id).ToList();
        }

        /// <summary>Stores [list] as the favourites (the edit page's new order).</summary>
        public static void SetFavorites(IEnumerable<string> list)
        {
            var l = HomeFavorites.Normalize(list);
            if (!l.SequenceEqual(Favorites())) PluginRegistry.Config.HomeFavorites = l.ToList();
        }

        /// <summary>The scene last run from Navi (Zuhause's Szenen card: "Filmabend zuletzt"); this process only.</summary>
        public static string LastScene { get; private set; }

        /// <summary>The rooms in the home's order (cached <see cref="RoomsTtlMs"/>); null when they could not be read (unreachable).</summary>
        public static void Rooms(Action<IReadOnlyList<Room>> cb, bool force = false)
        {
            var h = Current();
            if (h == null) { cb(null); return; }
            // A refresh that failed keeps the rooms there are.
            cache.Get<IReadOnlyList<Room>>("rooms", r => cb(r ?? (force ? null : cache.Last<IReadOnlyList<Room>>("rooms"))), () => h.Rooms(), force);
        }

        /// <summary>
        /// Scenes: of [roomId] (the home's own order, the room's first), else the owner's chosen ones (config home.scenes,
        /// the phone page, those this home can run) and, without those, every scene of the home. Null when they could not
        /// be read.
        /// </summary>
        public static void Scenes(string roomId, Action<IReadOnlyList<Scene>> cb)
        {
            var h = Current();
            if (h == null) { cb(null); return; }
            var chosen = roomId == null ? Choice().Scenes.Where(s => s.Entity.Length == 0 || h.CanActivate(s.Entity)).ToList() : new List<HomeScene>();
            if (chosen.Count > 0) { cb(chosen.Select(s => new Scene(s)).ToList()); return; }
            cache.Get<IReadOnlyList<Scene>>("scenes:" + (roomId ?? ""), cb, async () =>
                (await h.Scenes(roomId).ConfigureAwait(false)).Select(e => new Scene(e.Id, e.Name, roomId: e.RoomId, members: e.Members)).ToList());
        }

        /// <summary>
        /// The scene [id] (a favourite, a search hit; Android's scene()): among the chosen ones (with how they run), else
        /// among every scene of the home; null when it is none (a device) or the home could not be asked.
        /// </summary>
        public static void SceneOf(string id, Action<Scene> cb)
        {
            var h = Current();
            if (h == null) { cb(null); return; }
            var chosen = ChosenScene(id);
            if (chosen != null) { cb(chosen); return; }
            cache.Get<IReadOnlyList<Scene>>("scenes:", all => cb(all?.FirstOrDefault(s => s.Id == id)), async () =>
                (await h.Scenes(null).ConfigureAwait(false)).Select(e => new Scene(e.Id, e.Name, roomId: e.RoomId, members: e.Members)).ToList());
        }

        /// <summary>
        /// What a scene sets, as lines: its members' names ("Deckenlicht"; their states are asked once when they are not
        /// known yet, then [cb] comes again; until then the home's <see cref="IHomeControl.FallbackName"/>). Empty when the
        /// home does not tell (a script). [cb] on the main thread, at once with what is known.
        /// </summary>
        public static void SceneDevices(Scene scene, Action<IReadOnlyList<string>> cb)
        {
            var ids = scene.Members;
            var h = Current();
            IReadOnlyList<string> Names() => ids.Select(id => State(id)?.Name ?? h?.FallbackName(id) ?? id).ToList();
            cb(Names());
            var missing = ids.Where(id => !states.ContainsKey(id)).ToList();
            if (missing.Count > 0) Fetch(missing, (r, _) => { if (r != null) cb(Names()); });
        }

        /// <summary>
        /// Asks [ids] once (no watch), e.g. for the search; [cb] gets what arrived (also cached), or null and the error's
        /// message (<see cref="Errors.Text"/>) when the home could not be asked.
        /// </summary>
        public static void Fetch(IReadOnlyList<string> ids, Action<IReadOnlyDictionary<string, EntityState>, string> cb)
        {
            var h = Current();
            if (h == null) { cb(null, T("home.no_plugin")); return; }
            if (ids.Count == 0) { cb(new Dictionary<string, EntityState>(), null); return; }
            Bg.Io.StartNew(async () =>
            {
                string err = null;
                IReadOnlyDictionary<string, EntityState> r;
                try { r = await h.States(ids).ConfigureAwait(false); }
                catch (Exception e) { err = Errors.Text(e); r = null; }
                Bg.Post(() =>
                {
                    // Only what changed reaches the pages (the TV's /diag of 2026-12-05: 68 ms for a poll that rebound
                    // every tile with the states it already showed).
                    if (r != null && ReferenceEquals(h, source))
                        foreach (var s in r.Values)
                            if (!states.TryGetValue(s.Id, out var had) || !s.Equals(had)) Apply(s);
                    cb(r, err);
                });
            });
        }

        static readonly Action<IReadOnlyDictionary<string, EntityState>, string> Ignore = (_, __) => { };

        /// <summary>
        /// Pushes every change of [ids] to [onChange] (main thread, after the cache took it) until the handle is disposed.
        /// Pages open it when they are shown and dispose it when they are hidden.
        /// </summary>
        public static IDisposable Watch(IEnumerable<string> ids, Action<EntityState> onChange)
        {
            var list = ids.ToList();
            var sub = new Sub(list, onChange);
            var h = Current();
            if (h == null || list.Count == 0 || !h.Status().Ready) { sub.Closed = true; return sub; }
            subs.Add(sub);
            Bg.Io.StartNew(() =>
            {
                IDisposable handle;
                try { handle = h.Watch(list, st => Bg.Post(() => Pushed(h, st))); }
                catch (Exception e) { PluginRegistry.Log(Tag + ": watch: " + e.Message); handle = null; }
                Bg.Post(() =>
                {
                    if (sub.Closed) { CloseLater(handle); return; }
                    sub.Handle = handle;
                    if (handle == null) Poll(sub, list);
                    else MainTimer.After(MissingMs, () =>
                    {
                        if (sub.Closed) return;
                        var missing = list.Where(id => !states.ContainsKey(id)).ToList();
                        if (missing.Count > 0) Fetch(missing, Ignore);
                    });
                });
            });
            return sub;
        }

        static void CloseLater(IDisposable handle)
        {
            if (handle == null) return;
            Bg.Io.StartNew(() =>
            {
                try { handle.Dispose(); }
                catch (Exception e) { PluginRegistry.Log(Tag + ": close: " + e.Message); }
            });
        }

        /// <summary>No push from this home: ask while the page shows it (and a key was pressed lately).</summary>
        static void Poll(Sub sub, IReadOnlyList<string> ids)
        {
            void Tick()
            {
                if (sub.Closed) return;
                if (!Idle.IsIdle()) Fetch(ids, Ignore);
                sub.Poll = MainTimer.After(PollMs, Tick);
            }
            Tick();
        }

        static void Pushed(IHomeControl h, EntityState st)
        {
            if (!ReferenceEquals(h, source)) return;
            if (holdUntil.TryGetValue(st.Id, out var until) && Idle.Clock() < until) { held[st.Id] = st; return; }
            Apply(st);
        }

        /// <summary>Takes [st] into the cache and tells the watches that show it.</summary>
        static void Apply(EntityState st)
        {
            states[st.Id] = st;
            foreach (var s in subs.ToList()) if (s.Ids.Contains(st.Id) && !s.Closed) s.OnChange(st);
        }

        /// <summary>
        /// An optimistic change of [id]: shown at once. With [hold] (a level or target that is being adjusted) pushes for it
        /// wait <see cref="HoldMs"/>, then the newest applies; without (on/off) the next push applies at once.
        /// </summary>
        static void Local(string id, bool hold, Func<EntityState, EntityState> change)
        {
            if (!states.TryGetValue(id, out var cur)) return;
            if (!hold) { holdUntil.Remove(id); held.Remove(id); Apply(change(cur)); return; }
            holdUntil[id] = Idle.Clock() + HoldMs;
            Apply(change(cur));
            releaseTimer?.Dispose();
            releaseTimer = MainTimer.After(HoldMs + 50, Release);
        }

        static void Release()
        {
            releaseTimer = null;
            long now = Idle.Clock();
            long next = long.MaxValue;
            foreach (var kv in holdUntil.ToList())
            {
                if (now >= kv.Value)
                {
                    holdUntil.Remove(kv.Key);
                    if (held.TryGetValue(kv.Key, out var s)) { held.Remove(kv.Key); Apply(s); }
                }
                else next = Math.Min(next, kv.Value);
            }
            if (next != long.MaxValue) releaseTimer = MainTimer.After(next - now + 20, Release);
        }

        // ---- actions ----------------------------------------------------------------------------------------------------

        public static void Turn(string id, bool on, Action<string> onError)
        {
            Local(id, false, s =>
            {
                // A dimmable light switched on shows its last level again when the push comes; until then "An".
                int? lvl = s.Kind == DeviceKind.Cover ? (on ? 100 : 0) : !on && s.Level != null ? 0 : s.Level;
                return s.With(active: on, level: lvl);
            });
            Run(id, onError, h => h.Turn(id, on));
        }

        /// <summary>The natural OK of a tile (toggle a light, run a script): <see cref="IHomeControl.Activate"/>.</summary>
        public static void Toggle(string id, Action<string> onError)
        {
            var h = Current();
            if (h == null || !h.CanActivate(id)) return;
            Local(id, false, s => s.With(active: !s.Active));
            Run(id, onError, x => x.Activate(id));
        }

        public static void SetLevel(string id, int percent, Action<string> onError)
        {
            Local(id, true, s => s.With(active: s.Kind == DeviceKind.Media ? s.Active : percent > 0, level: percent));
            Run(id, onError, h => h.SetLevel(id, percent));
        }

        public static void SetTarget(string id, double value, Action<string> onError)
        {
            Local(id, true, s => s.With(target: value));
            Run(id, onError, h => h.SetTarget(id, value));
        }

        /// <summary>Runs a scene; [done] on the main thread with null, or the error's message.</summary>
        public static void Activate(Scene scene, Action<string> done)
        {
            var h = Current();
            if (h == null) { done(T("home.no_plugin")); return; }
            Bg.Io.StartNew(async () =>
            {
                string err = null;
                try { await h.RunScene(scene.Action, scene.Target).ConfigureAwait(false); }
                catch (Exception e) { err = Errors.Text(e); }
                Bg.Post(() =>
                {
                    if (err == null) LastScene = scene.Name;
                    done(err);
                });
            });
        }

        static void Run(string id, Action<string> onError, Func<IHomeControl, Task> block)
        {
            var h = Current();
            if (h == null) return;
            Bg.Io.StartNew(async () =>
            {
                string err = null;
                try { await block(h).ConfigureAwait(false); }
                catch (Exception e) { PluginRegistry.Log(Tag + ": " + id + ": " + e.Message); err = Errors.Text(e); }
                if (err != null) Bg.Post(() =>
                {
                    onError(err);
                    Failed(id);
                });
            });
        }

        /// <summary>A change of [id] failed: the real state again (the optimistic one was wrong). Main thread.</summary>
        static void Failed(string id)
        {
            holdUntil.Remove(id);
            held.Remove(id);
            Fetch(new[] { id }, Ignore);
        }

        // ---- the API and the phone page ("blocking": awaited on their own threads, never the main thread) ----------------

        /// <summary>
        /// The states of [ids] as the pages know them where a watch keeps them current (pushed), the rest asked once and
        /// taken into the cache (the pages see them too). An id that is missing is unknown, or the home could not be asked.
        /// </summary>
        public static async Task<IReadOnlyDictionary<string, EntityState>> StatesBlocking(IReadOnlyList<string> ids)
        {
            IHomeControl h;
            List<EntityState> live;
            // A main thread that does not answer in time (a cold start): every state from the home.
            try
            {
                (h, live) = Bg.OnMain(() => (Current(), ids.Select(id => states.TryGetValue(id, out var s) && Watched(id) ? s : null).Where(s => s != null).ToList()));
            }
            catch (TimeoutException) { h = Control(); live = new List<EntityState>(); }
            var result = new Dictionary<string, EntityState>();
            if (h == null) return result;
            var missing = ids.Where(id => live.All(s => s.Id != id)).ToList();
            IReadOnlyDictionary<string, EntityState> asked = new Dictionary<string, EntityState>();
            if (missing.Count > 0)
            {
                try { asked = await h.States(missing).ConfigureAwait(false); }
                catch (Exception) { asked = new Dictionary<string, EntityState>(); }
            }
            if (asked.Count > 0)
            {
                var pushed = asked.Values.ToList();
                Bg.Post(() => { foreach (var st in pushed) Pushed(h, st); });
            }
            foreach (var s in live) result[s.Id] = s;
            foreach (var kv in asked) result[kv.Key] = kv.Value;
            return result;
        }

        /// <summary>Whether a push keeps [id] current (an open watch with a push handle shows it). Main thread.</summary>
        static bool Watched(string id) => subs.Any(s => !s.Closed && s.Handle != null && s.Ids.Contains(id));

        /// <summary>
        /// <see cref="Toggle"/> for the API: the pages show the change at once, the call is awaited and throws what the home
        /// threw (the real state is asked again then). False when there is no home or [id] cannot be switched.
        /// </summary>
        public static async Task<bool> ToggleBlocking(string id)
        {
            var h = Bg.OnMain(() =>
            {
                var c = Current();
                if (c == null || !c.CanActivate(id)) return null;
                Local(id, false, s => s.With(active: !s.Active));
                return c;
            });
            if (h == null) return false;
            try { await h.Activate(id).ConfigureAwait(false); }
            catch (Exception)
            {
                Bg.Post(() => Failed(id));
                throw;
            }
            return true;
        }

        /// <summary>
        /// The natural action of a source's wake device [id] (config sources[].wake), before Navi puts the source on the TV.
        /// Never throws: a wake that fails must not keep the TV from switching (logged). False when there is no ready home,
        /// [id] cannot be activated or the call failed.
        /// </summary>
        public static async Task<bool> WakeBlocking(string id)
        {
            var h = Control();
            if (h == null || !h.Status().Ready || !h.CanActivate(id)) { PluginRegistry.Log(Tag + ": wake " + id + ": no ready home for it"); return false; }
            try { await h.Activate(id).ConfigureAwait(false); return true; }
            catch (Exception e) { PluginRegistry.Log(Tag + ": wake " + id + ": " + e.Message); return false; }
        }

        /// <summary>Runs a chosen scene (<see cref="Choice()"/>'s, the API's); throws what the home threw. False without a home.</summary>
        public static async Task<bool> RunBlocking(HomeScene scene)
        {
            var h = Control();
            if (h == null) return false;
            var s = new Scene(scene);
            await h.RunScene(s.Action, s.Target).ConfigureAwait(false);
            return true;
        }

        /// <summary>
        /// Every entity the phone page offers for Start's weather, the scenes and the favourites (<see cref="IHomeControl.Entities"/>). Not cached (asked
        /// once per page view or save). Throws when the home cannot be asked; null without a home.
        /// </summary>
        public static Task<IReadOnlyList<EntityInfo>> EntitiesBlocking() => Control()?.Entities() ?? Task.FromResult<IReadOnlyList<EntityInfo>>(null);

        /// <summary>The home's own scenes for the phone page's picker (all rooms, not cached). Throws like <see cref="EntitiesBlocking"/>.</summary>
        public static Task<IReadOnlyList<EntityInfo>> OfferedScenesBlocking() => Control()?.Scenes() ?? Task.FromResult<IReadOnlyList<EntityInfo>>(null);
    }
}
