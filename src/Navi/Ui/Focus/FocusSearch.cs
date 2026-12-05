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

namespace Navi.Focus
{
    /// <summary>Fokus's Suche (Android's FocusSearch.kt; docs/designs/fokus/suche.png): one view, <see cref="FocusSearchPage"/>.</summary>
    sealed class FocusSearchScreen : StackScreen
    {
        public FocusSearchScreen(IPageHost host, Theme th) : base(host, th)
        {
            Begin(new FocusSearchPage(this));
            // A home hit opens Zuhause's views in this stack (built only while Suche shows).
            Likely(() => new FocusRoomPage(this), near: false);
            Likely(() => new FocusControlPage(this), near: false);
            // A title hit opens Fokus's details (the kit's OpenItem) in this stack.
            Likely(() => new FocusDetailsPage(this), near: false, again: true);
            // A series' episodes, a music hit (an album, an artist, a track: the player through Fokus's MusicViews) and a title
            // only the request service knows open these (built only while Suche shows, so the hit's OK makes no page).
            Likely(() => new FocusEpisodesPage(this), near: false);
            Likely(() => new FocusAlbumPage(this), near: false);
            Likely(() => new FocusArtistPage(this), near: false);
            Likely(() => new FocusPlayerPage(this), near: false);
            Likely(() => new FocusRequestTitlePage(this), near: false, when: RequestsRepo.Ready);
        }

        public override string Key => "search";

        /// <summary>A title's options (a long OK on a poster) are built ahead with the views.</summary>
        protected override bool HasOptions => true;

        /// <summary>A key with a letter or digit types into the query; while the TV listens, OK ends and nothing else moves.</summary>
        public override bool OnKey(string key) => Top is FocusSearchPage p && (p.ListenKey(key) || p.TypeKey(key));
    }

    /// <summary>
    /// Suche in Fokus: at the left the query as big text over a hairline, a quiet keyboard (a–z, ä ö ü, 0–9, Leerzeichen,
    /// Löschen, Sprechen) and the recent searches as pills; at the right the hits as pictures, grouped — titles as posters,
    /// music as squares, the home's rooms and devices as pills. Data and timing are Klar's (<see cref="SearchRepo.Session"/>:
    /// asked after the last key, older answers dropped); OK on a hit opens it in this page's stack, a long OK on a title
    /// its options. Tizen: every key, pill and cell is made with the page (built ahead); a query only sets texts, pictures
    /// and places.
    /// </summary>
    sealed class FocusSearchPage : StackPage, VoiceInput.IListener
    {
        const int Cols = 7, PerGroup = 5, MaxRecent = 6;
        const float KeysTop = 262f, RightXAt = 724f, GroupsTop = 150f, PosterW = 168f, PosterH = 252f, Square = 168f, Gap = 28f, PillH = 52f;
        const float Dim = 0.4f;
        const string Letters = "abcdefghijklmnopqrstuvwxyzäöü0123456789";

        readonly float keyW, keyH, gap, bottomY, recentTop, rightX, rightW;
        readonly BaselineText field, hint, recentTitle;
        readonly View caret;
        readonly List<FKey> letterKeys = new List<FKey>();
        readonly FKey space, delete, speak;
        readonly List<FButton> recentPills = new List<FButton>();
        readonly Group[] groups;
        readonly VoiceInput voice;
        readonly SearchRepo.Session session;
        string query = "";
        SearchRepo.Results results;
        string shownKey = "";
        /// <summary>The colour field of the hit in focus (none while the keyboard has it).</summary>
        string focusedArt;

        public FocusSearchPage(IStackHost host) : base(host)
        {
            keyW = Px(80f);
            keyH = Px(70f);
            gap = Px(10f);
            field = Text(Px(52f), Th.Ink, 400, M, Px(205f), Px(620f));
            caret = Put(Basics.Box(1, 1), M, Px(160f), Px(3f), Px(56f));
            caret.BackgroundColor = Colors.C(Th.Ink);
            caret.Hide();
            var line = Put(Basics.Box(1, 1), M, Px(226f), Px(620f), Px(2f));
            line.BackgroundColor = Colors.C(Colors.Alpha(Th.Ink, 0x40));
            void Keys(int from, int to)
            {
                for (int i = from; i < to; i++)
                {
                    var k = Letters[i].ToString();
                    var key = Item(new FKey(Th, k), M + (i % Cols) * (keyW + gap), Px(KeysTop) + (i / Cols) * (keyH + gap), keyW, keyH);
                    key.Ok = () => Type(k);
                    letterKeys.Add(key);
                }
            }
            // The first row now (the first focus), the other rows and the keys' wiring in a step of their own when built
            // ahead (Basics.Ahead: Suche's build was ≈ 160 ms of DALi work on the Q60R by the preview's counts).
            Keys(0, Cols);
            bottomY = Px(KeysTop) + ((Letters.Length + Cols - 1) / Cols) * (keyH + gap);
            space = Item(new FKey(Th, T("search.space")), M, bottomY, 3 * keyW + 2 * gap, keyH);
            delete = Item(new FKey(Th, T("search.delete")), M + 3 * (keyW + gap), bottomY, 2 * keyW + gap, keyH);
            speak = Item(new FKey(Th, T("search.speak")), M + 5 * (keyW + gap), bottomY, 2 * keyW + gap, keyH);
            recentTitle = Text(Px(21f), Th.Muted, 500, M, bottomY + keyH + Px(56f), Px(620f), text: T("search.recent"));
            recentTop = bottomY + keyH + Px(76f);
            for (int i = 0; i < MaxRecent; i++)
            {
                var b = Item(new FButton(Th, ""), M, recentTop, Px(10f), Px(PillH));
                b.Ok = () => { if (b.Payload is string q) { query = q; Changed(); } };
                b.Hide();
                recentPills.Add(b);
            }
            rightX = M + Px(RightXAt);
            rightW = Right - rightX;
            hint = Text(Px(24f), Th.Muted, 300, rightX, Px(190f), rightW, maxLines: 2);
            groups = new[]
            {
                new Group(this, T("search.group.titles"), PosterW, PosterH, true),
                new Group(this, T("search.group.music"), Square, Square, true),
                new Group(this, T("search.group.home"), 0f, 0f, false),
            };
            voice = new VoiceInput(this);
            session = new SearchRepo.Session(Show);
            space.Ok = () => Type(" ");
            delete.Ok = Erase;
            speak.Ok = Speak;
            Basics.Ahead(() =>
            {
                Keys(Cols, Letters.Length);
                var keyboard = letterKeys.Concat(new[] { space, delete, speak }).ToList();
                foreach (var k in keyboard) k.FocusChanged += (v, has) => Ui.Post(() =>
                {
                    if (!HasBody()) return;
                    if (keyboard.Any(x => x.Focused)) caret.Show(); else caret.Hide();
                });
                // Right from the keyboard's last column goes to the first hit, never geometrically into the middle of them;
                // while the TV listens the focus stays on „Sprechen“.
                for (int i = 0; i < keyboard.Count; i++)
                {
                    var k = keyboard[i];
                    bool lastColumn = i % Cols == Cols - 1 || i >= letterKeys.Count;
                    k.Keys = key => voice.Active || lastColumn && key == "Right" && k != space && k != delete && RequestFocus(FirstHit());
                }
            });
            Layout();
            ListRecent();
            UpdateField();
        }

        /// <summary>Tizen: the recent searches live in the app's data folder (Klar's).</summary>
        static string DataDir => Tizen.Applications.Application.Current.DirectoryInfo.Data;

        public override string Crumb => T("search.title");

        public override string Art => focusedArt;

        public override IFocusItem DefaultFocus() => letterKeys[0];

        public override void OnShown()
        {
            if (query.Length == 0) ListRecent();
            else if (results?.Done != true) session.Query(query);
        }

        public override void OnHidden()
        {
            session.Cancel();
            voice.Cancel();
        }

        public override bool Dismiss()
        {
            if (!voice.Active) return false;
            voice.Cancel();
            return true;
        }

        internal bool ListenKey(string k)
        {
            if (!voice.Active) return false;
            if (k == "Return" || k == "KP_Enter") voice.Finish();
            return true;
        }

        internal bool TypeKey(string k)
        {
            if (k == "BackSpace") { Erase(); return true; }
            if (k == "space") { Type(" "); return true; }
            if (k.Length == 1 && char.IsLetterOrDigit(k[0])) { Type(k); return true; }
            return false;
        }

        void Type(string k)
        {
            if (k == " " && (query.Length == 0 || query.EndsWith(" ", StringComparison.Ordinal))) return;
            bool start = query.Length == 0 || query.EndsWith(" ", StringComparison.Ordinal);
            query += start ? k.ToUpperInvariant() : k.ToLowerInvariant();
            Changed();
        }

        void Erase()
        {
            if (query.Length == 0) return;
            query = query.Substring(0, query.Length - 1);
            Changed();
        }

        void Speak() => voice.Listen(() =>
        {
            PhoneDictation.Await(text =>
            {
                PhoneDictation.Stop();
                if (!(Act.Current is FocusSearchScreen)) Act.Back();
                Heard(text);
            });
            Act.Open(Routes.PhoneAt(WebSetup.AnchorSearch));
        });

        void VoiceInput.IListener.Listening(bool on)
        {
            float a = on ? Dim : 1f;
            foreach (var k in letterKeys.Concat(new[] { space, delete })) k.Opacity = a;
            if (on) { field.Set(""); RequestFocus(speak); }
        }

        void VoiceInput.IListener.Partial(string text) => field.Set(text ?? "");

        void VoiceInput.IListener.Level(float v) { }

        void VoiceInput.IListener.Done(string text, bool cancelled)
        {
            if (text == null && !cancelled) Act.Say(T("search.voice.none"), 4);
            Heard(text);
        }

        void Heard(string text)
        {
            if (text == null) { UpdateField(); return; }
            query = string.Join(" ", text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1)));
            Changed();
        }

        void Changed()
        {
            if (string.IsNullOrWhiteSpace(query)) query = "";
            UpdateField();
            session.Query(query);
            if (query.Length > 0 && results == null) hint.Set(T("search.searching"));
        }

        /// <summary>The query, the caret right after it.</summary>
        void UpdateField()
        {
            field.Set(query);
            float w = Math.Min(Basics.Measure(query, Px(52f)), Px(620f));
            caret.Position2D = new Position2D((int)(M + w + Px(4f)), (int)Px(160f));
        }

        void ListRecent()
        {
            results = null;
            shownKey = "";
            foreach (var g in groups) g.Bind(new SearchRepo.Hit[0]);
            hint.Set(T("search.subtitle"));
            if (query.Length == 0) BindRecent(SearchRepo.Recent(DataDir));
        }

        /// <summary>The recent searches as pills under the keyboard (wrapping); OK types them.</summary>
        void BindRecent(IReadOnlyList<string> recent)
        {
            recentTitle.Show(recent.Count > 0);
            float x = M, y = recentTop, h = Px(PillH);
            int n = Math.Min(MaxRecent, recent.Count);
            for (int i = 0; i < n; i++)
            {
                var p = recentPills[i];
                p.Label = recent[i];
                p.Payload = recent[i];
                float w = p.WantedWidth(h);
                if (x + w > M + Px(620f)) { x = M; y += h + Px(12f); }
                Move(p, x, y);
                Resize(p, w);
                p.Show();
                x += w + Px(12f);
            }
            for (int i = n; i < recentPills.Count; i++) recentPills[i].Hide();
        }

        void Show(SearchRepo.Results res)
        {
            if (!HasBody()) return;
            if (res.Query.Length == 0) { ListRecent(); return; }
            if (res.Hits.Count == 0 && !res.Done) return;
            results = res;
            bool focusedHit = groups.Any(g => g.HasFocus);
            if (res.Hits.Count == 0)
            {
                shownKey = "none";
                foreach (var g in groups) g.Bind(new SearchRepo.Hit[0]);
                hint.Set(res.Failures.Count == 0 ? T("search.no_hits") + ". " + T("search.no_hits_text") : string.Join(" ", res.Failures));
                if (focusedHit) RequestFocus(letterKeys[0]);
                return;
            }
            var key = res.Query + ":" + string.Join("\u0000", res.Hits.Select(h => h.Title + h.What));
            if (key == shownKey) return;
            shownKey = key;
            hint.Set("");
            groups[0].Bind(res.Hits.Where(h => h.Media != null || h.Request != null).ToList());
            groups[1].Bind(res.Hits.Where(h => h.Music != null).ToList());
            groups[2].Bind(res.Hits.Where(h => h.Room != null).ToList());
            Layout();
            if (focusedHit && !groups.Any(g => g.HasFocus)) RequestFocus(FirstHit());
        }

        /// <summary>The groups that have hits, stacked from the top.</summary>
        void Layout()
        {
            float y = Px(GroupsTop);
            foreach (var g in groups) if (g.Count > 0) { g.Place(y); y = g.Bottom + Px(30f); }
        }

        IFocusItem FirstHit()
        {
            foreach (var g in groups) { var c = g.First(); if (c != null) return c; }
            return null;
        }

        protected override void ReloadPictures() { foreach (var g in groups) g.Reload(); }

        void Pick(SearchRepo.Hit h)
        {
            SearchRepo.Remember(DataDir, query);
            FocusPages.OpenHit(Host, h);
        }

        void Focused(SearchRepo.Hit hit)
        {
            var a = string.IsNullOrEmpty(hit?.Image) ? null : ThemeArt.Img + hit.Image;
            if (a == focusedArt) return;
            focusedArt = a;
            Host.ArtChanged(this);
        }

        /// <summary>
        /// A group of hits: its label and up to five cells in a row — pictures with a caption under each, or pills (the
        /// home's rooms and devices). Moves by its top only (no view made after the page's constructor).
        /// </summary>
        sealed class Group
        {
            readonly FocusSearchPage page;
            readonly float w, h;
            readonly bool pictures;
            readonly BaselineText label;
            readonly List<FocusItem> cells = new List<FocusItem>();
            readonly List<BaselineText> names = new List<BaselineText>(), whats = new List<BaselineText>();
            IReadOnlyList<SearchRepo.Hit> hits = new SearchRepo.Hit[0];
            float top = float.NaN;

            public int Count { get; private set; }
            public float Bottom { get; private set; }

            public Group(FocusSearchPage page, string title, float w, float h, bool pictures)
            {
                this.page = page;
                this.w = w;
                this.h = h;
                this.pictures = pictures;
                float px(float v) => page.Px(v);
                label = page.Text(px(21f), page.Th.Muted, 500, page.rightX, px(GroupsTop + 22f), page.rightW, text: title);
                label.Hide();
                for (int i = 0; i < PerGroup; i++)
                {
                    int at = i;
                    if (pictures)
                    {
                        float x = page.rightX + i * (px(w) + px(Gap));
                        var c = page.Item(new MediaCard(page.Th, MediaCard.Picture), x, px(GroupsTop + 40f), px(w), px(h));
                        c.Radius = px(8f);
                        c.Ok = () => { if (at < hits.Count) page.Pick(hits[at]); };
                        c.LongOk = () =>
                        {
                            if (at >= hits.Count) return;
                            if (!FocusPages.HitOptions(page.Host, c)) page.Pick(hits[at]);
                        };
                        c.FocusChanged += (v, has) => { if (has && at < hits.Count) page.Focused(hits[at]); };
                        c.Hide();
                        cells.Add(c);
                        names.Add(page.Text(px(21f), page.Th.Ink, 400, x, px(GroupsTop + 40f) + px(h) + px(34f), px(w)));
                        whats.Add(page.Text(px(18f), page.Th.Muted, 400, x, px(GroupsTop + 40f) + px(h) + px(60f), px(w)));
                    }
                    else
                    {
                        var b = page.Item(new FButton(page.Th, ""), page.rightX, px(GroupsTop + 40f), px(10f), px(PillH));
                        b.Ok = () => { if (at < hits.Count) page.Pick(hits[at]); };
                        b.FocusChanged += (v, has) => { if (has) page.Focused(null); };
                        b.Hide();
                        cells.Add(b);
                    }
                }
            }

            public bool HasFocus => cells.Any(c => c.Focused);

            public IFocusItem First() => cells.FirstOrDefault(c => c.Visibility);

            /// <summary>The group's top at [y] (screen px): its label, cells and captions move there.</summary>
            public void Place(float y)
            {
                float px(float v) => page.Px(v);
                bool moved = y != top;
                top = y;
                if (moved) label.Place(page.rightX, y + px(22f), page.rightW);
                float x = page.rightX;
                for (int i = 0; i < cells.Count; i++)
                {
                    var c = cells[i];
                    if (pictures)
                    {
                        if (!moved) continue;
                        float cx = page.rightX + i * (px(w) + px(Gap));
                        page.Move(c, cx, y + px(40f));
                        names[i].Place(cx, y + px(40f) + px(h) + px(34f), px(w));
                        whats[i].Place(cx, y + px(40f) + px(h) + px(60f), px(w));
                    }
                    else if (c.Visibility)
                    {
                        var b = (FButton)c;
                        float bw = b.WantedWidth(px(PillH));
                        page.Move(b, x, y + px(40f));
                        page.Resize(b, bw);
                        x += bw + px(12f);
                    }
                }
                Bottom = y + px(40f) + (pictures ? px(h) + px(70f) : px(PillH));
            }

            public void Bind(IReadOnlyList<SearchRepo.Hit> list)
            {
                hits = list.Take(PerGroup).ToList();
                Count = hits.Count;
                label.Show(Count > 0);
                for (int i = 0; i < cells.Count; i++)
                {
                    var hit = i < hits.Count ? hits[i] : null;
                    var c = cells[i];
                    c.Show(hit != null);
                    if (pictures)
                    {
                        names[i].Set(hit?.Title ?? "");
                        whats[i].Set(hit?.What ?? "");
                        var card = (MediaCard)c;
                        card.Payload = hit;
                        card.Name = hit?.Title ?? "";
                        if (hit != null) Load(card, hit);
                        else card.LoadPicture(null, 0, 0, f => card.Image = f);
                    }
                    else ((FButton)c).Label = hit == null ? "" : hit.Title + " · " + hit.What;
                }
            }

            void Load(MediaCard card, SearchRepo.Hit hit) =>
                card.LoadPicture(hit.Image, (int)page.Px(w), (int)page.Px(h), f => card.Image = f);

            public void Reload()
            {
                if (!pictures) return;
                for (int i = 0; i < Count; i++) Load((MediaCard)cells[i], hits[i]);
            }
        }
    }

    /// <summary>A key of Fokus's keyboard (Android's FKey): <see cref="FButton"/>'s fills on a rounded square, the label centred.</summary>
    sealed class FKey : FButton
    {
        public FKey(Theme th, string label) : base(th, label, centred: true) { }

        protected override float FillRadius => Th.Px(10f);
    }
}
