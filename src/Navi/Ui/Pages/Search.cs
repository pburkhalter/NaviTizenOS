using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Api;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// Suche in the design (Android's ui/pages/Search.kt; design 16 search, 42 no hits, 54 results; the header's
    /// search tool opens it): the query field, the on-screen keyboard (A–Z, 0–9, Leerzeichen, Löschen, Sprechen; a keyboard
    /// on the TV, and the remote's digits, type too), and on the right the recent searches — while a query is typed, its hits from
    /// media, music and the home instead (live: <see cref="SearchRepo"/> asks 300 ms after the last key, older answers are
    /// dropped). OK on a hit opens it in this page's stack (a movie's details, a series' episodes, an album, a room, a
    /// device); "Alle Treffer" shows them as cards (54).
    /// </summary>
    sealed class SearchScreen : StackScreen
    {
        public SearchScreen(IPageHost host, Theme th) : base(host, th)
        {
            Begin(new SearchPage(this));
            Likely(() => new SearchResultsPage(this), near: false);
            // „Nicht in der Bibliothek“ (H2): a hit opens its page at the request service.
            Likely(() => new RequestTitlePage(this), near: false, when: RequestsRepo.Ready);
            LikelyForm(() => new RequestSheet(this), RequestsRepo.Ready);
        }

        public override string Key => "search";

        /// <summary>A media hit's options (a long OK, owner 2026-11-29: d1 on search hits too) are built ahead with the views.</summary>
        protected override bool HasOptions => true;

        /// <summary>
        /// Tizen: a key with a letter or digit types into the field (Android's dispatchKeyEvent of the search view); while
        /// the TV listens, OK ends and nothing else moves.
        /// </summary>
        public override bool OnKey(string key) => Top is SearchPage p && (p.ListenKey(key) || p.TypeKey(key));
    }

    /// <summary>
    /// The query field (render.py `search`: 920 × 82, '#ffffff99', radius 18): ⌕, the query or the hint, a caret. Tizen:
    /// views instead of Android's drawing (the header's magnifier at three quarters of its size, two labels, a bar).
    /// Listening (H1, draft h1-sprachsuche): the microphone, „Ich höre zu …“ over the words so far, nine bars of the
    /// loudness at the right.
    /// </summary>
    sealed class SearchField : View, ISized
    {
        const int Bars = 9;
        readonly Theme th;
        readonly PanelSurface bg, caret;
        readonly ImageView glyph, mic;
        readonly BaselineText text, hint, listenLabel;
        readonly PanelSurface[] bars = new PanelSurface[Bars];
        readonly float[] levels = new float[Bars];
        readonly float x, baseline;
        string query = "";
        bool typing, listening;
        int w, h;

        public SearchField(Theme th)
        {
            this.th = th;
            Ui.TopLeftPlaced(this);
            bg = new PanelSurface(th.FocusFill, th.FieldRadius);
            Add(bg);
            // render.py: "⌕   …" at x + 30, baseline + 53. Android draws the header's magnifier smaller (a 6 px circle around
            // (37.5, 42.5)); design_tool_search.png's circle (8 px around (21.5, 23.5) of 48) at 36 px matches it.
            glyph = Basics.Picture("design_tool_search.png", 36, 36);
            Basics.Tint(glyph, th.Muted);
            glyph.Position2D = new Position2D((int)Math.Round(th.Px(37.5f) - 16.125f), (int)Math.Round(th.Px(42.5f) - 17.625f));
            Add(glyph);
            baseline = th.Px(53f);
            x = th.Px(30f) + Basics.DesignWidth("⌕   ", th.BodyLarge);
            hint = new BaselineText(th.BodyLarge, th.Muted, 400);
            hint.Set(T("search.hint"));
            Add(hint);
            text = new BaselineText(th.BodyLarge, th.Ink, 600);
            Add(text);
            caret = new PanelSurface(th.Ink, 0f);
            Add(caret);
            caret.Hide();
            mic = LineIcons.Picture("mic", LineIcons.Sheet, th.Ink);
            Add(mic);
            mic.Hide();
            listenLabel = new BaselineText(th.Caption, th.Ink, 600);
            listenLabel.Set(T("search.listening"));
            Add(listenLabel);
            listenLabel.Hide();
            for (int i = 0; i < Bars; i++)
            {
                bars[i] = new PanelSurface(th.Ink, th.Px(3f));
                Add(bars[i]);
                bars[i].Hide();
            }
        }

        public void SetSize(int w, int h)
        {
            this.w = w;
            this.h = h;
            Size2D = new Size2D(w, h);
            bg.SetSize(w, h);
            hint.Place(x, baseline, w - x - th.Px(40f));
            LineIcons.Centre(mic, LineIcons.Sheet, th.Px(39f), h / 2f);
            listenLabel.Place(ListenX, th.Px(31f), w - ListenX - th.Px(200f));
            PlaceText();
            PlaceBars();
            Arrange();
        }

        /// <summary>Where the words start while listening (Android: 76).</summary>
        float ListenX => th.Px(76f);

        /// <summary>The query's line: under „Ich höre zu …“ while listening, else after ⌕.</summary>
        void PlaceText()
        {
            if (w == 0) return;
            if (listening) text.Place(ListenX, th.Px(64f), w - ListenX - th.Px(200f));
            else text.Place(x, baseline, w - x - th.Px(40f));
        }

        /// <summary>Listening: the microphone, „Ich höre zu …“, the words so far and the bars instead of ⌕ and the hint.</summary>
        public bool Listening
        {
            get => listening;
            set
            {
                if (value == listening) return;
                listening = value;
                Array.Clear(levels, 0, Bars);
                if (value) { glyph.Hide(); hint.Hide(); mic.Show(); listenLabel.Show(); foreach (var b in bars) b.Show(); }
                else
                {
                    glyph.Show(); mic.Hide(); listenLabel.Hide(); foreach (var b in bars) b.Hide();
                    if (query.Length == 0) hint.Show();
                }
                PlaceText();
                PlaceBars();
                Arrange();
            }
        }

        /// <summary>The loudness now (0..1): the bars move one step on.</summary>
        public void Level(float v)
        {
            Array.Copy(levels, 1, levels, 0, Bars - 1);
            levels[Bars - 1] = v;
            PlaceBars();
        }

        /// <summary>Nine bars at the right, 6 wide and 16 apart, as loud as the last moments (8 to 36 high).</summary>
        void PlaceBars()
        {
            if (!listening || w == 0) return;
            float bw = th.Px(6f), cy = h / 2f, bx = w - th.Px(42f) - Bars * th.Px(16f);
            for (int i = 0; i < Bars; i++)
            {
                float bh = th.Px(8f) + levels[i] * th.Px(28f);
                bars[i].Position2D = new Position2D((int)Math.Round(bx), (int)Math.Round(cy - bh / 2));
                bars[i].SetSize((int)Math.Round(bw), (int)Math.Round(bh));
                bx += th.Px(16f);
            }
        }

        public string Query
        {
            get => query;
            set
            {
                value = value ?? "";
                if (value == query) return;
                query = value;
                text.Set(value);
                if (value.Length == 0 && !listening) hint.Show(); else hint.Hide();
                Arrange();
            }
        }

        /// <summary>The keyboard has the focus: the caret shows where the next letter goes.</summary>
        public bool Typing
        {
            get => typing;
            set { if (value == typing) return; typing = value; Arrange(); }
        }

        /// <summary>The caret after the query; before the hint while there is none; listening, after the words so far.</summary>
        void Arrange()
        {
            if (!typing && !listening || w == 0) { caret.Hide(); return; }
            float x0 = listening ? ListenX : x, line = listening ? th.Px(64f) : baseline;
            float limit = listening ? w - ListenX - th.Px(200f) : w - x - th.Px(40f);
            float cx = query.Length == 0 ? (listening ? x0 + th.Px(3f) : x0 - th.Px(8f)) : x0 + Math.Min(Basics.Measure(query, th.BodyLarge, 600), limit) + th.Px(3f);
            float top = line - th.BodyLarge * 0.8f;
            caret.Position2D = new Position2D((int)Math.Round(cx), (int)Math.Round(top));
            caret.SetSize(Math.Max(1, (int)Math.Round(th.Px(2.5f))), (int)Math.Round(line + th.Px(4f) - top));
            caret.Show();
        }
    }

    /// <summary>The search view (16 / 42): field, keyboard, recent searches or the query's hits.</summary>
    sealed class SearchPage : StackPage, VoiceInput.IListener
    {
        /// <summary>Hits listed beside the keyboard; "Alle Treffer" shows every one as a card.</summary>
        const int MaxRows = 12;
        /// <summary>The keys while listening (h1: faded behind the field).</summary>
        const float Dim = 0.4f;

        readonly SearchField field;
        readonly List<KeyButton> letterKeys = new List<KeyButton>();
        readonly KeyButton space, delete, speak;
        readonly VoiceInput voice;
        readonly float rightX;
        readonly BaselineText listTitle, emptyHero, emptyText;
        readonly int pad;
        readonly ScrollList list = new ScrollList();
        readonly ListSteps steps;
        readonly List<ListRow> recentRows = new List<ListRow>(), hitRows = new List<ListRow>();
        readonly ListRow allRow;
        string query = "";
        SearchRepo.Results results;
        readonly SearchRepo.Session session;
        /// <summary>What the list shows now (recent searches or hits), so it is rebuilt only when that changes.</summary>
        string shownKey = "";
        /// <summary>Anfragen's search (H2, s2): the request service's titles only; Back hands the query to Entdecken.</summary>
        Action<string> forRequests;
        /// <summary>„Nicht in der Bibliothek“ above the titles the library lacks (H2).</summary>
        readonly SlotText missingHead;
        readonly (BaselineText title, BaselineText subtitle) head;
        /// <summary>Titles the library lacks, after its own (H2); Anfragen's own search lists this many.</summary>
        const int MaxRequestRows = 12;

        public SearchPage(IStackHost host) : base(host)
        {
            this.Back();
            head = Heading(T("search.title"), T("search.subtitle"));
            field = Put(new SearchField(Th), M, Px(275f), Px(920f), Px(82f));
            const string letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
            void Letters(int from, int to)
            {
                for (int i = from; i < to; i++)
                {
                    var k = letters[i].ToString();
                    var key = Item(new KeyButton(Th, k, Th.Calm, Th.FocusFill, Th.BodyLarge, Th.KeyRadius), M + (i % 9) * Px(102f), Px(390f) + (i / 9) * Px(94f), Px(86f), Px(76f));
                    key.Ok = () => Type(k);
                    letterKeys.Add(key);
                }
            }
            // The first row now (the first focus), the other three and the keys' wiring in a step of their own when built
            // ahead (Basics.Ahead: Suche's build was ≈ 160 views, ≈ 100 ms of DALi work on the Q60R by the preview's counts).
            Letters(0, 9);
            // The bottom row (h1): Leerzeichen · Löschen · Sprechen.
            space = Item(new KeyButton(Th, T("search.space"), Th.Calm, Th.FocusFill, Th.Body, Th.KeyRadius), M, Px(780f), Px(392f), Px(76f));
            delete = Item(new KeyButton(Th, T("search.delete"), Th.Calm, Th.FocusFill, Th.Body, Th.KeyRadius, backspace: true),
                M + Px(408f), Px(780f), Px(290f), Px(76f));
            speak = Item(new KeyButton(Th, T("search.speak"), Th.Calm, Th.FocusFill, Th.Body, Th.KeyRadius, mic: true),
                M + Px(714f), Px(780f), Px(188f), Px(76f));
            voice = new VoiceInput(this);
            rightX = Right - Px(648f);
            listTitle = Text(Th.Section, Th.Ink, 700, rightX, Px(300f), Px(648f));
            pad = Basics.RimPad(Th);
            emptyHero = Text(Th.DisplaySmall, Th.Ink, 700, rightX, Px(380f), Px(648f));
            emptyText = Text(Th.Body, Th.Muted, 400, rightX, Px(430f), Px(648f), maxLines: 2);
            allRow = new ListRow(Th, Th.Calm, Th.Body) { Link = true };
            allRow.Ok = ShowAll;
            session = new SearchRepo.Session(Show) { WithRequests = true };
            missingHead = new SlotText(Th.Body, Th.Muted, 600, Px(62f), Basics.RimPad(Th));
            missingHead.Text = T("search.not_in_library");
            Put(list, rightX - pad, Px(335f) - pad, Px(648f) + 2 * pad, Px(Basics.ContentBottom - 335f) + 2 * pad);
            steps = new ListSteps(list);
            space.Ok = () => Type(" ");
            delete.Ok = Erase;
            speak.Ok = Speak;
            Basics.Ahead(() =>
            {
                Letters(9, letters.Length);
                // The caret shows while the keyboard has the focus.
                var keyboard = letterKeys.Concat(new[] { space, delete, speak }).ToList();
                foreach (var k in keyboard) k.FocusChanged += (v, has) => Ui.Post(() => { if (HasBody()) field.Typing = keyboard.Any(x => x.Focused); });
                // Right from the keyboard's last column goes to the list (its first row), never geometrically into the middle.
                for (int i = 0; i < keyboard.Count; i++)
                {
                    if (i % 9 != 8 && i < letterKeys.Count) continue;
                    var k = keyboard[i];
                    // While the TV listens the focus stays on „Sprechen“.
                    k.Keys = key => voice.Active || key == "Right" && k != space && k != delete && RequestFocus(list.First());
                }
            });
            ListRecent();
        }

        /// <summary>Tizen: Android keeps the recent searches in the app's preferences, here in its data folder.</summary>
        static string DataDir => Tizen.Applications.Application.Current.DirectoryInfo.Data;

        public override string Art => Th.Pages.TryGetValue("search", out var a) || Th.Pages.TryGetValue("settings", out a) ? a : null;

        public override IFocusItem DefaultFocus() => letterKeys[0];

        public override void OnShown()
        {
            // Back from a hit: the recent searches may have a new first entry; an unfinished query asks again.
            if (query.Length == 0) ListRecent();
            else if (results?.Done != true) session.Query(query);
        }

        public override void OnHidden()
        {
            session.Cancel();
            voice.Cancel();
            forRequests?.Invoke(query);
        }

        /// <summary>
        /// This keyboard for Anfragen (H2, s2): only the request service is asked (every title it finds, with its state);
        /// [done] gets the query when the page goes (Entdecken shows its hits).
        /// </summary>
        public void ForRequests(string q, Action<string> done)
        {
            forRequests = done;
            session.RequestsOnly = true;
            head.title.Set(T("requests.search.title"));
            head.subtitle.Set(T("requests.search.subtitle"));
            query = q ?? "";
            if (query.Length == 0) { field.Query = ""; ListRecent(); } else Changed();
        }

        /// <summary>Back while listening: nothing is searched, the query before comes back.</summary>
        public override bool Dismiss()
        {
            if (!voice.Active) return false;
            voice.Cancel();
            return true;
        }

        /// <summary>A key while the TV listens: OK ends (the words are the search), every other key is swallowed.</summary>
        internal bool ListenKey(string k)
        {
            if (!voice.Active) return false;
            if (k == "Return" || k == "KP_Enter") voice.Finish();
            return true;
        }

        /// <summary>
        /// A keyboard (or the remote's digits) types into the field too (DALi's key names: a letter or digit, "space",
        /// "BackSpace"); false for every other key.
        /// </summary>
        internal bool TypeKey(string k)
        {
            if (k == "BackSpace") { Erase(); return true; }
            if (k == "space") { Type(" "); return true; }
            if (k.Length == 1 && char.IsLetterOrDigit(k[0])) { Type(k); return true; }
            return false;
        }

        /// <summary>A key: letters are written as a name would be (capital at the start of a word).</summary>
        void Type(string k)
        {
            if (k == " " && (query.Length == 0 || query.EndsWith(" ", StringComparison.Ordinal))) return;
            bool start = query.Length == 0 || query.EndsWith(" ", StringComparison.Ordinal);
            query += start ? k.ToUpperInvariant() : k.ToLowerInvariant();
            Changed();
        }

        /// <summary>„Sprechen“: the TV listens, or the phone page's field takes the words (no recognizer or no microphone).</summary>
        void Speak() => voice.Listen(() =>
        {
            PhoneDictation.Await(text =>
            {
                PhoneDictation.Stop();
                if (!(Act.Current is SearchScreen)) Act.Back();
                Heard(text);
            });
            Act.Open(Routes.PhoneAt(WebSetup.AnchorSearch));
        });

        void VoiceInput.IListener.Listening(bool on)
        {
            field.Listening = on;
            float a = on ? Dim : 1f;
            foreach (var k in letterKeys.Concat(new[] { space, delete })) k.Opacity = a;
            if (on) { field.Query = ""; RequestFocus(speak); }
        }

        void VoiceInput.IListener.Partial(string text) => field.Query = text;

        void VoiceInput.IListener.Level(float v) => field.Level(v);

        void VoiceInput.IListener.Done(string text, bool cancelled)
        {
            if (text == null && !cancelled) Act.Say(T("search.voice.none"), 4);
            Heard(text);
        }

        /// <summary>The words heard (null: nothing; the query stays as it was): they are the query, as if typed.</summary>
        void Heard(string text)
        {
            if (text == null) { field.Query = query; return; }
            query = string.Join(" ", text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1)));
            Changed();
        }

        void Erase()
        {
            if (query.Length == 0) return;
            query = query.Substring(0, query.Length - 1);
            Changed();
        }

        void Changed()
        {
            field.Query = query;
            if (string.IsNullOrWhiteSpace(query))
            {
                query = "";
                field.Query = "";
                session.Query("");
                return;
            }
            // Until the hits come, the list keeps what it shows; the title says the search runs.
            if (results == null || results.Query.Length == 0) { listTitle.Set(T("search.searching")); HideEmpty(); }
            session.Query(query);
        }

        void HideEmpty()
        {
            emptyHero.Set("");
            emptyText.Set("");
        }

        /// <summary>The recent searches ("Zuletzt gesucht"), or a line when there are none yet.</summary>
        void ListRecent()
        {
            results = null;
            var recent = SearchRepo.Recent(DataDir);
            listTitle.Set(T("search.recent"));
            HideEmpty();
            if (recent.Count == 0) emptyText.Set(T("search.no_recent"));
            var key = "recent:" + string.Join("\u0000", recent);
            if (key == shownKey) return;
            shownKey = key;
            // The hits the focus was on go away: it moves to the first recent search, else to the keyboard.
            var f = Act.Focused;
            if (f != null && list.Owns(f)) Ui.Post(() => { if (IsShown) RequestFocus((IFocusItem)list.First() ?? letterKeys[0]); });
            steps.Set(recent.Select((q, i) => (Func<(View view, int slot)>)(() =>
            {
                while (recentRows.Count <= i) recentRows.Add(Row(0f));
                var r = recentRows[i];
                r.Title = q;
                r.Value = "";
                r.Payload = q;
                r.LoadPicture(null, 0, 0, file => r.Image = file);
                return (r, (int)Px(105f));
            })).ToList());
        }

        ListRow Row(float thumb, bool chip = false)
        {
            var r = new ListRow(Th, Th.Calm, Th.Body, thumb, chip: chip) { Link = true };
            r.SetSize((int)Px(648f) + 2 * pad, (int)Px(84f) + 2 * pad);
            r.Ok = () => Picked(r);
            return r;
        }

        void Show(SearchRepo.Results res)
        {
            if (!HasBody()) return;
            if (res.Query.Length == 0) { ListRecent(); return; }
            // A partial answer with nothing yet keeps the old hits on screen (no flicker while typing).
            if (res.Hits.Count == 0 && !res.Done) return;
            results = res;
            var f = Act.Focused;
            bool listFocused = f != null && list.Owns(f);
            if (res.Hits.Count == 0)
            {
                listTitle.Set("");
                // Nothing found because a source could not be asked (the library down): why, not „Prüfe die Schreibweise“.
                emptyHero.Set(res.Failures.Count == 0 ? T("search.no_hits") : T("error.hero"));
                emptyText.Set(res.Failures.Count == 0 ? T("search.no_hits_text") : string.Join(" ", res.Failures));
                shownKey = "none";
                steps.Set(null);
                if (listFocused) RequestFocus(letterKeys[0]);
                return;
            }
            HideEmpty();
            listTitle.Set(res.Hits.Count == 1 ? T("search.one_hit") : T("search.n_hits", res.Hits.Count));
            // The library's own hits first; the titles it lacks after „Nicht in der Bibliothek“ (H2).
            var own = res.Hits.Where(h => h.Request == null).Take(MaxRows).ToList();
            var missing = res.Hits.Where(h => h.Request != null).Take(MaxRequestRows).ToList();
            var shown = own.Concat(missing).ToList();
            var key = res.Query + ":" + string.Join("\u0000", shown.Select(h => h.Title + h.What + (h.Request?.Status.ToString() ?? "")));
            if (key == shownKey) return;
            shownKey = key;
            var entries = new List<Func<(View view, int slot)>>();
            for (int k = 0; k < shown.Count; k++)
            {
                int i = k;
                var h = shown[i];
                if (h.Request != null && i == own.Count && forRequests == null)
                    entries.Add(() => { missingHead.SetSize((int)Px(648f) + 2 * pad, (int)Px(80f)); return (missingHead, (int)Px(80f)); });
                entries.Add(() =>
                {
                    while (hitRows.Count <= i) hitRows.Add(Row(Px(134f), chip: true));
                    var r = hitRows[i];
                    r.Title = h.Title;
                    r.Value = h.What;
                    r.Payload = h;
                    r.ChipOf = h.Request != null ? RequestText.ChipOf(h.Request) : null;
                    // A request's chip says where OK leads („Anfragen ›“); the row's own › would say it twice.
                    r.Link = h.Request == null;
                    r.LongOk = h.Media == null ? (Action)null : () => SearchPages.Options(Host, r);
                    r.LoadPicture(h.Image, (int)Px(134f), (int)Px(76f), file => r.Image = file);
                    return (r, (int)Px(105f));
                });
            }
            if (own.Count > 0 && forRequests == null) entries.Add(() =>
            {
                allRow.Title = T("search.show_all");
                allRow.SetSize((int)Px(648f) + 2 * pad, (int)Px(84f) + 2 * pad);
                return (allRow, (int)Px(105f));
            });
            steps.Set(entries);
            // A focused row that stays keeps the focus (the list keeps it in place); one that went hands it to the first hit.
            if (listFocused && !list.Owns(f)) RequestFocus(list.First());
        }

        /// <summary>The hits' pictures come back (the list is no recycling view).</summary>
        protected override void ReloadPictures()
        {
            foreach (var r in hitRows)
                if (r.Payload is SearchRepo.Hit h) r.LoadPicture(h.Image, (int)Px(134f), (int)Px(76f), file => r.Image = file);
        }

        void Picked(ListRow r)
        {
            switch (r.Payload)
            {
                case string p: query = p; Changed(); break;
                case SearchRepo.Hit h: SearchRepo.Remember(DataDir, query); SearchPages.OpenHit(Host, h); break;
            }
        }

        /// <summary>The hits as cards (54).</summary>
        void ShowAll()
        {
            var res = results;
            if (res == null) return;
            SearchRepo.Remember(DataDir, query);
            var page = Host.Page(() => new SearchResultsPage(Host));
            page.Bind(res);
            Host.Push(page);
        }
    }

    /// <summary>Android's top-level helpers of Search.kt.</summary>
    static class SearchPages
    {
        /// <summary>A media hit's options on a long OK (d1; its marks are not shown in the hits, so nothing is asked again).</summary>
        internal static void Options(IStackHost host, FocusItem from)
        {
            if (from.Payload is SearchRepo.Hit h && h.Media != null) WatchPages.Options(host, from, h.Media, WatchPages.Context.None, null);
        }

        /// <summary>A hit opens where it lives: a movie's or a series' details, an album or artist, a room or a device.</summary>
        internal static void OpenHit(IStackHost host, SearchRepo.Hit h)
        {
            if (h.Request != null) { RequestPages.OpenRequestTitle(host, h.Request); return; }
            if (h.Media != null) { WatchPages.OpenItem(host, h.Media); return; }
            if (h.Music != null) { MusicPages.OpenMusic(host, h.Music); return; }
            var room = h.Room;
            if (room == null) return;
            var device = h.Device ?? (room.EntityIds.Count == 1 ? room.EntityIds[0] : null);
            if (device != null)
            {
                var page = host.Page(() => new ControlPage(host));
                page.Bind(room, device);
                host.Push(page);
            }
            else
            {
                var page = host.Page(() => new RoomPage(host));
                page.Bind(room);
                host.Push(page);
            }
        }
    }

    /// <summary>
    /// The hits as cards (54, render.py `grid`): "Suchergebnisse", "Suche · Echo", "1 Treffer", 16:10 cards five a row like
    /// the design (<see cref="CoverGrid{C}"/>).
    /// </summary>
    sealed class SearchResultsPage : StackPage
    {
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly BaselineText rowTitle;
        readonly CoverGrid<MediaCard> covers;
        readonly RecyclingGrid<MediaCard> grid;
        IReadOnlyList<SearchRepo.Hit> hits = new SearchRepo.Hit[0];

        public SearchResultsPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            head = Heading(T("search.results"), "");
            rowTitle = Text(Th.Section, Th.Ink, 700, M, Px(310f), ContentW);
            // render.py "grid": 200 px tall cards from y 350, rows 270 apart.
            covers = new CoverGrid<MediaCard>(this, Th, Px(350f), Px(200f), Px(70f), () =>
            {
                var c = new MediaCard(Th);
                c.Ok = () => { if (c.Payload is SearchRepo.Hit h) SearchPages.OpenHit(Host, h); };
                c.LongOk = () => SearchPages.Options(Host, c);
                return c;
            }, BindCell);
            grid = covers.Grid;
        }

        public override string Art => Th.Pages.TryGetValue("search", out var a) || Th.Pages.TryGetValue("settings", out a) ? a : null;

        protected override IRecycling Content => grid;

        public override IFocusItem DefaultFocus() => (grid.Ready() ? grid.CellFor(grid.FocusIndex) : null) ?? (IFocusItem)backItem;

        public void Bind(SearchRepo.Results r)
        {
            hits = r.Hits;
            head.subtitle.Set(T("path", T("search.title"), r.Query));
            rowTitle.Set(hits.Count == 1 ? T("search.one_hit") : T("search.n_hits", hits.Count));
            grid.SetCount(hits.Count, keepFocus: false);
            grid.Rebind();
        }

        void BindCell(MediaCard c, int i)
        {
            var h = i < hits.Count ? hits[i] : null;
            c.Payload = h;
            c.Title = h != null ? h.Title + " · " + h.What : "";
            c.Progress = -1f;
            c.LoadPicture(h?.Image ?? Th.TileArtUrl(i), (int)covers.CellW, (int)covers.CellH, file => c.Image = file);
        }
    }
}
