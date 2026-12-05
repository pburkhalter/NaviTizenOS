using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// A movie's or a series' details in Fokus (Android's FocusDetailsPage, FocusWatchDetails.kt; mockups `film_details`,
    /// `details`, `*_mehr`, `details_serie_fehlt`): the poster at the left (420 × 630) with ▶ (Weiter bei … / Weiter · S2 F4
    /// / Abspielen), ☆ and „…“ under it, together exactly as wide as the poster; „…“ opens the other ways above the buttons
    /// over the dimmed poster (the request service's actions, Von vorne, the trailer, Audio &amp; Untertitel before playing,
    /// gesehen / ungesehen). At the right the title, one line of facts (with „◐ Teilweise verfügbar“ while a season is
    /// missing), the chapters Übersicht · Folgen › (a series) · Ähnliche · Besetzung, and the chosen chapter beside them; a
    /// chapter is chosen by focusing it. The colour field is the title's backdrop. Data only through <see cref="MediaRepo"/>.
    ///
    /// Tizen: every chapter's body and its rows are made with the view (built ahead); a bind sets texts, counts and places.
    /// </summary>
    sealed class FocusDetailsPage : StackPage
    {
        const float PosterW = 420f, PosterH = 630f, Btn = 60f, Gap = 16f, Col = 720f, Body = 1000f, MenuW = 470f;
        const int Facts = 2;
        const string Off = "off";
        /// <summary>The wishes the player understands (docs/api.md → play): a language, „off“; null = Navi's defaults.</summary>
        static readonly string[] Audio = { null, "de", "en", "fr", "it" };
        static readonly string[] Subs = { null, Off, "de", "en", "fr", "it" };

        MediaItem item, next;
        MediaDetails details;
        RequestDetails request;
        int req, askedChanges = -1;
        string art;
        int audioPick, subtitlePick;

        readonly MediaCard poster;
        readonly FButton play;
        readonly FRound star, more;
        readonly BaselineText title, meta;
        readonly MetaLine chip;
        readonly List<Chapter> chapters = new List<Chapter>();
        readonly List<FixedLayer> bodies = new List<FixedLayer>();
        readonly float bodyW;

        // Übersicht: the overview, who made it and who is in it, the rating.
        readonly FixedLayer overview = new FixedLayer();
        readonly BaselineText desc, score, scoreLabel;
        readonly List<BaselineText> factKeys = new List<BaselineText>(), factValues = new List<BaselineText>();
        // Folgen: what the series has; OK opens its episodes.
        readonly FixedLayer episodes = new FixedLayer();
        readonly BaselineText seasonsLine, nextLine;
        // Ähnliche and Besetzung: recycled rows of posters and people.
        readonly FixedLayer similarBody = new FixedLayer(), castBody = new FixedLayer();
        readonly RecyclingRow<MediaCard> similarRow;
        readonly RecyclingRow<Navi.Pages.PersonCell> castRow;
        IReadOnlyList<MediaItem> similar = new MediaItem[0];
        IReadOnlyList<Person> people = new Person[0];
        /// <summary>„…“'s menu: made in a grow step after the view (<see cref="GrowAhead"/>) or when first opened.</summary>
        FocusMenu menu;
        bool series;

        public FocusDetailsPage(IStackHost host) : base(host)
        {
            bodyW = Right - Px(Body);
            poster = Item(new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Px(10f) }, Px(176f), Px(170f), Px(PosterW), Px(PosterH));
            play = Item(new FButton(Th, T("action.play"), "play_fill", centred: true), Px(176f), Px(840f), Px(PosterW - 2 * (Btn + Gap)), Px(Btn));
            star = Item(new FRound(Th, "home_star_outline", T("action.save")), Px(176f + PosterW - 2 * Btn - Gap), Px(840f), Px(Btn), Px(Btn));
            more = Item(new FRound(Th, "more_horiz", T("focus.more")), Px(176f + PosterW - Btn), Px(840f), Px(Btn), Px(Btn));
            title = Text(Px(76f), Th.Ink, 700, Px(Col), Px(228f), Right - Px(Col));
            meta = Text(Px(22f), Th.Muted, 400, Px(Col), Px(285f), Right - Px(Col));
            chip = new MetaLine(this, Th, Px(Col), Px(334f), Right - Px(Col), Px(22f), Th.Muted);
            chip.Prepare(0, 0, 1);

            desc = overview.Text(Px(23f), Th.Ink, 300, 0, Px(30f), bodyW, maxLines: 4);
            for (int i = 0; i < Facts; i++)
            {
                factKeys.Add(overview.Text(Px(22f), Th.Muted, 400, 0, 0, Px(150f)));
                factValues.Add(overview.Text(Px(22f), Th.Ink, 400, Px(150f), 0, bodyW - Px(150f), maxLines: 2));
            }
            score = overview.Text(Px(34f), Th.Ink, 500, 0, 0, bodyW);
            scoreLabel = overview.Text(Px(19f), Th.Muted, 400, 0, 0, bodyW);
            seasonsLine = episodes.Text(Px(26f), Th.Ink, 500, 0, Px(34f), bodyW);
            nextLine = episodes.Text(Px(22f), Th.Muted, 400, 0, Px(74f), bodyW, maxLines: 2);

            int pad = Basics.RimPad(Th);
            float sw = Px(180f), sh = Px(270f);
            similarRow = new RecyclingRow<MediaCard>(sw, sh, Px(32f), () =>
            {
                var c = new MediaCard(Th, MediaCard.Picture, row: true) { Radius = Px(8f) };
                c.Ok = () => { if (c.Payload is MediaItem it) Navi.Pages.WatchPages.OpenDetails(Host, it); };
                c.Keys = k => k == "Up" || k == "Down";
                return c;
            }, (c, i) =>
            {
                var it = i < similar.Count ? similar[i] : null;
                bool same = it != null && ReferenceEquals(c.Payload, it);
                c.Payload = it;
                c.Title = it?.Title ?? "";
                if (!same || c.Image == null) c.LoadPicture(it?.Image(ImageKind.Poster, (int)sw), (int)sw, (int)sh, f => c.Image = f);
            });
            similarBody.Put(similarRow, -pad, -pad, bodyW + 2 * pad, sh + 2 * pad);
            float cw = (bodyW - 3 * Px(24f)) / 4;
            int d = (int)Px(Navi.Pages.PersonCell.CircleR * 2);
            castRow = new RecyclingRow<Navi.Pages.PersonCell>(cw, Px(Navi.Pages.PersonCell.Height), Px(24f), () =>
            {
                var c = new Navi.Pages.PersonCell(Th);
                c.Ok = () => { if (c.Payload is Person p) Navi.Pages.People.OpenPerson(Host, p, item?.Title ?? ""); };
                c.Keys = k => k == "Up" || k == "Down";
                return c;
            }, (c, i) => Navi.Pages.People.Bind(c, people, i, d, cut: false));
            castBody.Put(castRow, -pad, -pad, bodyW + 2 * pad, Px(Navi.Pages.PersonCell.Height) + 2 * pad);
            foreach (var b in new[] { overview, episodes, similarBody, castBody })
            {
                Put(b, Px(Body), Px(400f), bodyW, Px(560f));
                b.Hide();
            }
            for (int i = 0; i < 4; i++)
            {
                var c = Item(new Chapter(Th), Px(Col - 22f), Px(400f + i * 64f), Px(240f), Px(56f));
                int at = i;
                c.OnSettled = () => Choose(at);
                c.Hide();
                chapters.Add(c);
            }

            play.Ok = () => { if (item != null) Start(item, Playback.PlayerScreen.Resume); };
            star.Ok = ToggleSaved;
            more.Ok = OpenMenu;
            foreach (var b in new FocusItem[] { play, star }) b.Keys = k => k == "Down";
            // Right from „…“ goes to the chosen chapter (the geometry would pick the lowest one).
            more.Keys = k => k == "Down" || k == "Right" && chapters.FirstOrDefault(c => c.Chosen && c.Visibility) is Chapter ch && RequestFocus(ch);
        }

        public override string Crumb => item?.Title;

        public override string Art => art;

        public override IFocusItem DefaultFocus() => MenuOpen ? menu.First : play;

        bool MenuOpen => menu != null && menu.IsOpen;

        FocusMenu Menu
        {
            get
            {
                if (menu != null) return menu;
                menu = new FocusMenu(Th, 10, 3);
                Add(menu);
                return menu;
            }
        }

        /// <summary>
        /// Built ahead, the menu's ten rows come a step after the view (the details' spare, made again a second after one
        /// was handed out, was 98 views and 39 labels in one step with them).
        /// </summary>
        public override bool GrowAhead()
        {
            if (menu != null) return false;
            _ = Menu;
            return true;
        }

        /// <summary>Back from playback or a mark elsewhere: the details again, in place (the resume point, the next episode, ✓).</summary>
        public override void OnShown()
        {
            if (item != null && askedChanges != MediaRepo.Changes) Refresh(item);
        }

        public override void LibraryChanged() => OnShown();

        public override void OnHidden() => CloseMenu(focus: false);

        public override bool Dismiss()
        {
            if (!MenuOpen) return false;
            CloseMenu(focus: true);
            return true;
        }

        /// <summary>Shows [it]; its details, the next episode (a series) and the poster follow from the library.</summary>
        public void Bind(MediaItem it)
        {
            CloseMenu(focus: false);
            item = it;
            details = null;
            request = null;
            next = null;
            audioPick = subtitlePick = 0;
            chip.Set(new MetaLine.Part[0]);
            similar = new MediaItem[0];
            people = new Person[0];
            similarRow.SetCount(0, keepFocus: false);
            castRow.SetCount(0, keepFocus: false);
            poster.Title = it.Title;
            poster.Image = null;
            poster.LoadPicture(it.Image(ImageKind.Poster, (int)Px(PosterW)), (int)Px(PosterW), (int)Px(PosterH), f => poster.Image = f);
            art = ThemeArt.ArtOf(Th, it.Image(ImageKind.Backdrop, 1280));
            BuildChapters(it.Kind == MediaKind.Series);
            Fill(it);
            Load(it);
            Host.ArtChanged(this);
        }

        void Load(MediaItem it)
        {
            int r = ++req;
            askedChanges = MediaRepo.Changes;
            MediaRepo.Details(it.Id, d =>
            {
                if (r != req || d == null || !HasBody()) return;
                details = d;
                item = d.Item;
                similar = d.Similar;
                people = d.People;
                similarRow.SetCount(similar.Count, keepFocus: false);
                similarRow.Rebind();
                castRow.SetCount(people.Count, keepFocus: false);
                castRow.Rebind();
                Fill(d.Item);
                // The request service's view of it (when one is ready): what is missing, the request and problem actions.
                Navi.Pages.RequestPages.Details(d.Item, rd =>
                {
                    if (r != req || rd == null || !HasBody()) return;
                    var have = new HashSet<int>(d.Seasons.Where(s => s.EpisodeCount > 0).Select(s => s.Number));
                    request = RequestsRepo.LibraryView(rd, have);
                    chip.Set(request.Title.Status == Availability.Partial
                        ? new[] { MetaLine.Part.ChipOf(T("requests.status.partial"), "half") } : new MetaLine.Part[0]);
                });
                Host.ArtChanged(this);
                if (ReferenceEquals(Act.Current, Host)) Act.Kit.OnShow(Act.Current);
            });
            if (it.Kind == MediaKind.Series) MediaRepo.NextUp(it.Id, ep =>
            {
                if (r != req || !HasBody()) return;
                next = ep;
                if (item != null) Fill(item);
            });
        }

        /// <summary>
        /// The details of [it] again in place (Android fe5a30f: the rows, the chapter and the focus stay): what played
        /// meanwhile shows on the play button, the next episode and ✓. Before the first answer came, <see cref="Load"/> once more.
        /// </summary>
        void Refresh(MediaItem it)
        {
            if (details == null) { Load(it); return; }
            int r = ++req;
            askedChanges = MediaRepo.Changes;
            MediaRepo.Details(it.Id, d =>
            {
                if (r != req || d == null || !HasBody()) return;
                details = d;
                item = d.Item;
                Fill(d.Item);
            });
            if (it.Kind == MediaKind.Series) MediaRepo.NextUp(it.Id, ep =>
            {
                if (r != req || !HasBody()) return;
                next = ep;
                if (item != null) Fill(item);
            });
        }

        /// <summary>The texts of [it] (and of its details and next episode, when they came).</summary>
        void Fill(MediaItem it)
        {
            var d = details;
            series = it.Kind == MediaKind.Series;
            title.Set(it.Title);
            var genres = string.Join(", ", (d?.Genres ?? it.Genres ?? new string[0]).Take(2));
            var parts = new[]
            {
                series ? Navi.Pages.MediaText.Years(it) : it.Year > 0 ? it.Year.ToString(CultureInfo.InvariantCulture) : "",
                genres,
                series ? Navi.Pages.MediaText.Join(Navi.Pages.MediaText.Seasons(it.SeasonCount), d != null ? EpisodesOf(d) : "")
                    : Navi.Pages.MediaText.Runtime(it.RuntimeMinutes),
                Navi.Pages.MediaText.AgeOf(it.AgeRating),
            };
            meta.Set(string.Join("   |   ", parts.Where(s => !string.IsNullOrEmpty(s))));
            desc.Set(it.Overview ?? "");
            star.Icon = it.Favorite ? "home_star" : "home_star_outline";
            star.On = it.Favorite;
            play.Label = PlayLabel(it);
            LayoutFacts(d);
            seasonsLine.Set(Navi.Pages.MediaText.Seasons(it.SeasonCount));
            nextLine.Set(next != null ? T("focus.next_episode", Navi.Pages.MediaText.EpisodeLine(next)) : T("focus.episodes_hint"));
        }

        static string EpisodesOf(MediaDetails d)
        {
            int n = d.Seasons.Sum(s => s.EpisodeCount);
            return n > 0 ? Navi.Pages.MediaText.Episodes(n) : "";
        }

        string PlayLabel(MediaItem it)
        {
            if (it.Kind == MediaKind.Series)
            {
                var n = next;
                if (n == null) return T("action.play");
                bool first = n.SeasonNumber <= 1 && n.EpisodeNumber <= 1 && n.Progress < 0.01f;
                return first ? T("action.play") : T("focus.resume_episode", n.SeasonNumber, n.EpisodeNumber);
            }
            return it.Progress >= 0.01f && it.Progress <= 0.95f && it.PositionMs > 0
                ? T("focus.resume_at", Navi.Pages.MediaText.Clock(it.PositionMs)) : T("action.play");
        }

        /// <summary>Regie / Idee and the first three actors, then the rating (the library's community rating, when it has one).</summary>
        void LayoutFacts(MediaDetails d)
        {
            var ppl = d?.People ?? (IReadOnlyList<Person>)new Person[0];
            var made = ppl.FirstOrDefault(p => p.Kind == PersonKind.Director || p.Kind == PersonKind.Writer);
            var cast = ppl.Where(p => p.Kind == PersonKind.Actor).Take(3).ToList();
            var rows = new List<(string key, string value)>();
            if (made != null) rows.Add((made.Kind == PersonKind.Director ? T("cast.kind.director") : T("cast.kind.writer"), made.Name));
            if (cast.Count > 0) rows.Add((T("focus.with"), string.Join(", ", cast.Select(p => p.Name))));
            int lines = desc.Shown.Length == 0 ? 0 : PageMetrics.Wrap(desc.Shown, s => Basics.Measure(s, Px(23f), 300), bodyW, 4).Count;
            float y = Px(30f) + Math.Max(0, lines - 1) * desc.LineHeight + Px(48f);
            float valueW = bodyW - Px(150f);
            for (int i = 0; i < Facts; i++)
            {
                var row = i < rows.Count ? rows[i] : ((string)null, (string)null);
                factKeys[i].Set(row.Item1 ?? "");
                factValues[i].Set(row.Item2 ?? "");
                factKeys[i].Place(0, y, Px(150f));
                factValues[i].Place(Px(150f), y, valueW);
                if (row.Item1 != null) y += Px(34f) * (Basics.Measure(row.Item2, Px(22f)) > valueW ? 2 : 1) + Px(10f);
            }
            float rating = item?.Rating ?? 0f;
            score.Set(rating > 0f ? Navi.Pages.MediaText.Rating(rating) + "/10" : "");
            scoreLabel.Set(rating > 0f ? T("focus.community") : "");
            y += Px(40f);
            score.Place(0, y, bodyW);
            scoreLabel.Place(0, y + Px(30f), bodyW);
        }

        /// <summary>The chapters for a movie (Übersicht · Ähnliche · Besetzung) or a series (with Folgen ›).</summary>
        void BuildChapters(bool isSeries)
        {
            var list = new List<(string label, FixedLayer body)> { (T("focus.chapter.overview"), overview) };
            if (isSeries) list.Add((T("action.episodes"), episodes));
            list.Add((T("focus.chapter.similar"), similarBody));
            list.Add((T("cast.title"), castBody));
            bodies.Clear();
            for (int i = 0; i < chapters.Count; i++)
            {
                var c = chapters[i];
                if (i >= list.Count) { c.Hide(); continue; }
                var (label, body) = list[i];
                bool arrow = body == episodes;
                c.Bind(arrow ? label + "  ›" : label);
                c.Ok = arrow ? (Action)OpenEpisodes : null;
                c.Show();
                bodies.Add(body);
            }
            Choose(0);
        }

        void Choose(int i)
        {
            for (int j = 0; j < chapters.Count; j++) chapters[j].Chosen = j == i;
            for (int j = 0; j < bodies.Count; j++) bodies[j].Show(j == i);
            foreach (var b in new[] { overview, episodes, similarBody, castBody }) if (!bodies.Contains(b)) b.Hide();
        }

        void OpenEpisodes()
        {
            var it = item;
            if (it == null) return;
            var p = Host.Page(() => new FocusEpisodesPage(Host));
            p.Bind(it.Id, it.Title, next);
            Host.Push(p);
        }

        /// <summary>A movie plays itself, a series its next episode (the first when none is next).</summary>
        void Start(MediaItem it, long startMs)
        {
            if (it.Kind != MediaKind.Series) { Act.PlayMedia(it.Id, play, startMs); return; }
            var n = next;
            if (n != null) { Act.PlayMedia(n.Id, play, startMs); return; }
            MediaRepo.Episodes(it.Id, null, all => { var f = all?.FirstOrDefault(); if (f != null && IsShown) Act.PlayMedia(f.Id, play, 0); });
        }

        void ToggleSaved()
        {
            var it = item;
            if (it == null) return;
            bool to = !it.Favorite;
            MediaRepo.SetFavorite(it.Id, to, ok =>
            {
                if (!ok) { Act.Say(T("action.failed"), 4); return; }
                if (!HasBody()) return;
                star.Icon = to ? "home_star" : "home_star_outline";
                star.On = to;
                Load(it);
            });
        }

        // ---- „…“: the other ways, above the buttons -------------------------------------------------------------------

        void OpenMenu()
        {
            var it = item;
            if (it == null || MenuOpen) return;
            var entries = new List<FocusMenu.Entry>();
            // The request service's actions first (the owner's mockup `details_serie_fehlt`), then the other ways.
            var asks = Navi.Pages.RequestPages.Actions(Host, it, request, () => more, () => { if (item != null) Load(item); },
                current: () => next);
            foreach (var a in asks) entries.Add(new FocusMenu.Entry(a.Label, run: a.Run));
            if (asks.Count > 0) entries.Add(FocusMenu.Entry.Line());
            entries.Add(new FocusMenu.Entry(T("action.from_start_long"), run: () =>
            {
                if (it.Kind != MediaKind.Series) Act.PlayMedia(it.Id, more, 0);
                else MediaRepo.Episodes(it.Id, null, all => { var f = all?.FirstOrDefault(); if (f != null && IsShown) Act.PlayMedia(f.Id, more, 0); });
            }));
            var trailer = Trailer();
            if (trailer != null) entries.Add(new FocusMenu.Entry(T("action.trailer"), run: trailer));
            entries.Add(new FocusMenu.Entry(T("focus.tracks"), TrackHint(), run: () => Ui.Post(() => { if (IsShown) OpenTracks(); })));
            entries.Add(FocusMenu.Entry.Line());
            entries.Add(new FocusMenu.Entry(T(it.Played ? "action.mark_unplayed" : it.Kind == MediaKind.Series ? "focus.mark_series_played" : "action.mark_played"),
                // The library's change brings the details again (LibraryChanged).
                run: () => MediaRepo.SetPlayed(it.Id, !it.Played, ok => { if (!ok) Act.Say(T("action.failed"), 4); })));
            ShowMenu(entries);
        }

        /// <summary>The library's own trailer plays in Navi's player; else a YouTube one in the TV's YouTube app (E4); none: null.</summary>
        Action Trailer()
        {
            var local = details?.Trailers?.FirstOrDefault();
            if (local != null) return () => Act.PlayMedia(local.Id, more, 0);
            if (YouTubeApp.Ready && WebTrailers.FirstYouTube(details?.TrailerUrls ?? new string[0]) is string video) return () => YouTubeApp.Play(video);
            return null;
        }

        // ---- Audio & Untertitel: chosen before playing, passed to the player as wishes (languages, „aus“) ---------------

        string TrackHint() => audioPick == 0 && subtitlePick == 0 ? T("focus.tracks.default")
            : LangName(Audio[audioPick]) + " · " + LangName(Subs[subtitlePick]);

        static string LangName(string code) =>
            code == null ? T("focus.tracks.default") : code == Off ? T("focus.tracks.off")
                : Navi.Core.Player.Langs.Name(code, Navi.Core.I18n.Language) ?? code;

        void OpenTracks()
        {
            var it = item;
            if (it == null || MenuOpen) return;
            ShowMenu(new List<FocusMenu.Entry>
            {
                new FocusMenu.Entry(T("focus.tracks.audio"), LangName(Audio[audioPick]), d => { audioPick = (audioPick + d + Audio.Length) % Audio.Length; return LangName(Audio[audioPick]); }),
                new FocusMenu.Entry(T("focus.tracks.subtitles"), LangName(Subs[subtitlePick]), d => { subtitlePick = (subtitlePick + d + Subs.Length) % Subs.Length; return LangName(Subs[subtitlePick]); }),
                FocusMenu.Entry.Line(),
                new FocusMenu.Entry(T("focus.tracks.play"), run: () => StartWith(it)),
            });
        }

        /// <summary>Plays [it] (a series: its next episode) with the chosen languages.</summary>
        void StartWith(MediaItem it)
        {
            var a = Audio[audioPick];
            var s = Subs[subtitlePick];
            if (it.Kind != MediaKind.Series) { Act.PlayMedia(it.Id, more, Playback.PlayerScreen.Resume, a, s); return; }
            var ep = next;
            if (ep == null) { Start(it, Playback.PlayerScreen.Resume); return; }
            Act.PlayMedia(ep.Id, more, Playback.PlayerScreen.Resume, a, s);
        }

        void ShowMenu(IReadOnlyList<FocusMenu.Entry> entries)
        {
            float h = Menu.Bind(entries, MenuW, () => CloseMenu(focus: true));
            Ui.TopLeftPlaced(menu);
            menu.Position2D = new Tizen.NUI.Position2D((int)Px(176f), (int)(Px(840f - 16f) - h));
            menu.RaiseToTop();
            menu.Show();
            poster.Opacity = 0.45f;
            RequestFocus(menu.First);
        }

        void CloseMenu(bool focus)
        {
            if (!MenuOpen) return;
            menu.Close();
            poster.Opacity = 1f;
            if (focus && IsShown) RequestFocus(more);
        }

        /// <summary>
        /// A chapter of the list (Android's Chapter): idle muted, the chosen one in ink with a line at its left, focused a
        /// solid pill with dark text; it is chosen once the focus stayed on it 120 ms.
        /// </summary>
        sealed class Chapter : FocusItem
        {
            const float TextPx = 26f;
            const int SettleMs = 120;
            readonly Tizen.NUI.BaseComponents.ImageView fill;
            readonly Tizen.NUI.BaseComponents.View bar;
            readonly BaselineText text;
            bool chosen;
            IDisposable settle;
            public Action OnSettled;

            public Chapter(Theme th) : base(th, bare: true)
            {
                FairyX = 0.9f;
                FairyY = 0f;
                FairyScale = 0.4f;
                fill = AddOver(Basics.NinePatch(Basics.Fill(th.Px(28f))));
                Basics.Tint(fill, th.FocusSolid ?? th.Ink);
                fill.Hide();
                bar = AddOver(Basics.Box(1, 1));
                bar.BackgroundColor = Colors.C(th.Ink);
                bar.Hide();
                text = AddOver(new BaselineText(th.Px(TextPx), th.Muted, 400));
            }

            public void Bind(string label)
            {
                Name = label;
                text.Set(label);
            }

            public bool Chosen
            {
                get => chosen;
                set { if (value == chosen) return; chosen = value; Restyle(); }
            }

            protected override void Sized()
            {
                Radius = BoxH / 2;
                Basics.SetNinePatch(fill, Basics.Fill(Radius));
                Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
                Basics.Frame(bar, BoxX, BoxY, Th.Px(3f), BoxH);
                text.Place(BoxX + Th.Px(22f), BoxY + BoxH / 2 + Th.Px(TextPx) * 0.36f, Math.Max(1f, BoxW - Th.Px(22f)));
                Restyle();
            }

            protected override void OnFocus(bool on)
            {
                Restyle();
                settle?.Dispose();
                settle = null;
                if (on) settle = MainTimer.After(SettleMs, () => Ui.Safe("chapter", () => { settle = null; if (Focused && HasBody()) OnSettled?.Invoke(); }));
            }

            void Restyle()
            {
                if (Focused) fill.Show(); else fill.Hide();
                if (chosen && !Focused) bar.Show(); else bar.Hide();
                text.Color = Focused ? (Th.FocusSolid.HasValue ? Th.FocusInk : Th.Light) : chosen ? Th.Ink : Th.Muted;
            }
        }
    }
}
