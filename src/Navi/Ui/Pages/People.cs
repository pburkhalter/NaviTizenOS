using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /*
     * Ansehen's cast and people (owner 2026-11-29, E2, drafts e2-besetzung and e2-person; Android's People.kt): the round
     * portraits of a title's cast, a person's page with the titles of the library they are in, the whole cast of a title.
     */

    /// <summary>
    /// One person of a cast (e2): the round portrait (160 px; the rim goes around it), the name and „als &lt;Rolle&gt;“ under it;
    /// or, with <see cref="More"/> &gt; 0, a calm circle with „+12“ and „Alle ansehen ›“.
    /// </summary>
    sealed class PersonCell : FocusItem, IHasPictures
    {
        public const float CircleR = 80f;
        /// <summary>The cell's height: the portrait and two lines.</summary>
        public const float Height = 240f;
        readonly RoundImage picture;
        readonly ImageView calm;
        readonly BaselineText name, role, count;
        string nameS = "", roleS = "", image;
        int more;

        public PersonCell(Theme th) : base(th)
        {
            FairyX = 0.85f; FairyY = 0.1f; FairyScale = 0.45f;
            picture = AddUnder(new RoundImage());
            calm = AddOver(Basics.NinePatch(Basics.Fill(th.Px(CircleR))));
            Basics.Tint(calm, Colors.Alpha(th.Light, 0x66));
            calm.Hide();
            count = AddOver(new BaselineText(th.Symbol, th.Ink, 700, HorizontalAlignment.Center));
            count.Hide();
            name = AddOver(new BaselineText(th.Px(21f), th.Ink, 600, HorizontalAlignment.Center));
            role = AddOver(new BaselineText(th.Caption, th.Muted, 400, HorizontalAlignment.Center));
        }

        public string PersonName { get => nameS; set { nameS = value ?? ""; Name = nameS; ShowTexts(); } }
        public string Role { get => roleS; set { roleS = value ?? ""; ShowTexts(); } }

        /// <summary>The rest of the cast (&gt; 0: the „+n“ cell).</summary>
        public int More
        {
            get => more;
            set
            {
                if (value == more) return;
                more = value;
                if (more > 0) { calm.Show(); count.Show(); picture.Hide(); } else { calm.Hide(); count.Hide(); picture.Show(); }
                count.Set("+" + more);
                ShowTexts();
            }
        }

        /// <summary>The portrait (a local file from ImageCache), null: the placeholder.</summary>
        public string Image { get => image; set { image = value; picture.Set(value); } }

        public void DropPictures() => Image = null;

        float R => Th.Px(CircleR);

        protected override (float x, float y, float w, float h, float r) RimShape => (BoxX + BoxW / 2 - R, BoxY, 2 * R, 2 * R, R);

        protected override void Sized()
        {
            Radius = R;
            float x = BoxX + BoxW / 2 - R;
            Basics.Frame(picture, x, BoxY, 2 * R, 2 * R);
            picture.Shape((int)(2 * R), (int)(2 * R), R, Th.PlaceholderTop, Th.PlaceholderBottom);
            Basics.Frame(calm, x, BoxY, 2 * R, 2 * R);
            count.Place(BoxX + BoxW / 2, BoxY + R + Th.Symbol * 0.36f, 2 * R);
            ShowTexts();
        }

        /// <summary>The name 40 and the role 68 under the circle, both cut to the cell's width.</summary>
        void ShowTexts()
        {
            if (BoxW <= 0) return;
            float cx = BoxX + BoxW / 2, w = BoxW - Th.Px(8f), bottom = BoxY + 2 * R;
            name.Place(cx, bottom + Th.Px(40f), w);
            role.Place(cx, bottom + Th.Px(68f), w);
            name.Set(Basics.Fit(more > 0 ? T("see_all") + "  ›" : nameS, Th.Px(21f), 600, w));
            role.Set(more > 0 ? "" : Basics.Fit(roleS, Th.Caption, 400, w));
        }
    }

    /// <summary>The cast's rows and pages (Android's top-level helpers of People.kt).</summary>
    static class People
    {
        const int Columns = 7;

        /// <summary>„als Mara Venn“ for an actor, the job for the crew („Regie“), "" when unknown.</summary>
        public static string RoleLine(Person p) =>
            p.Kind == PersonKind.Actor || p.Kind == PersonKind.GuestStar
                ? (string.IsNullOrWhiteSpace(p.Role) ? "" : T("cast.as", p.Role))
                : KindWord(p.Kind);

        /// <summary>What a person does on a title: „Schauspiel“, „Regie“ … ("" for other jobs).</summary>
        public static string KindWord(PersonKind k)
        {
            switch (k)
            {
                case PersonKind.Actor: return T("cast.kind.actor");
                case PersonKind.Director: return T("cast.kind.director");
                case PersonKind.Writer: return T("cast.kind.writer");
                case PersonKind.Producer: return T("cast.kind.producer");
                case PersonKind.GuestStar: return T("cast.kind.guest");
                default: return "";
            }
        }

        /// <summary>
        /// A row of a title's cast on [layer] from [y] (e2: seven columns; more than seven: the first six and „+n Alle
        /// ansehen ›“). OK on a person opens their page ([open]), on „+n“ the whole cast ([all]).
        /// </summary>
        public static RecyclingRow<PersonCell> CastRow(StackPage page, FixedLayer layer, Func<IReadOnlyList<Person>> people, float y,
            Action<PersonCell> setup, Action<Person> open, Action all)
        {
            var th = page.Host.Th;
            float m = th.Margin, contentW = th.CanvasW * th.Scale - 2 * m;
            float w = (contentW - (Columns - 1) * th.CardGap) / Columns, h = th.Px(PersonCell.Height);
            int pad = Basics.RimPad(th), d = (int)th.Px(PersonCell.CircleR * 2);
            var row = new RecyclingRow<PersonCell>(w, h, th.CardGap, () =>
            {
                var c = new PersonCell(th);
                c.Ok = () => { if (c.Payload is Person p) open(p); else if (c.More > 0) all(); };
                setup?.Invoke(c);
                return c;
            }, (c, i) => Bind(c, people(), i, d, cut: true));
            layer.Put(row, m - pad, th.Px(y) - pad, contentW + 2 * pad, h + 2 * pad);
            return row;
        }

        /// <summary>How many cells [people] take in a cast row: all up to seven, else six and „+n“.</summary>
        public static int CastCount(IReadOnlyList<Person> people) => people.Count > Columns ? Columns : people.Count;

        /// <summary>Binds person [i] of [people] to [c], its portrait [d] px ([cut]: a row's seventh cell of a longer cast is „+n“).</summary>
        public static void Bind(PersonCell c, IReadOnlyList<Person> people, int i, int d, bool cut)
        {
            int more = cut && people.Count > Columns && i == Columns - 1 ? people.Count - (Columns - 1) : 0;
            var p = more > 0 || i >= people.Count ? null : people[i];
            c.Payload = p;
            c.More = more;
            c.PersonName = p?.Name ?? "";
            c.Role = p == null ? "" : RoleLine(p);
            c.LoadPicture(p?.Image, d, d, f => c.Image = f);
        }

        /// <summary>A person's page (e2-person); [from] the title's name for the subtitle („Aurora · Besetzung“).</summary>
        public static void OpenPerson(IStackHost host, Person p, string from)
        {
            var page = host.Page(() => new PersonPage(host));
            page.Bind(p, from);
            host.Push(page);
        }

        /// <summary>A title's whole cast (e2's „Alle ansehen“).</summary>
        public static void OpenCast(IStackHost host, IReadOnlyList<Person> people, string from)
        {
            var page = host.Page(() => new CastPage(host));
            page.Bind(people, from);
            host.Push(page);
        }
    }

    /// <summary>
    /// A person (e2-person): „Besetzung“, „Aurora · Besetzung“, the round portrait (350 px), the name, „Schauspiel · geboren
    /// 1988 · Bern“, three lines of their biography with „Mehr lesen“ (the whole text in a sheet), then „Bekannt aus · 4
    /// Titel in deiner Bibliothek“: their movies and series, „Serie · als Mara Venn“, with progress and ✓.
    /// </summary>
    sealed class PersonPage : StackPage
    {
        const float PortraitD = 350f;
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly RoundImage portrait;
        readonly BaselineText name, meta, bio, rowTitle;
        readonly TextButton more;
        readonly RecyclingRow<MediaCard> cards;
        PersonDetails details;
        IReadOnlyList<MediaItem> titles = new MediaItem[0];
        Person person;
        int req;
        ImageCache.Request portraitRequest;

        public PersonPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            head = Heading(T("cast.title"), "", subBase: 215f);
            int d = (int)Px(PortraitD);
            portrait = Put(new RoundImage(), M, Px(270f), d, d);
            portrait.Shape(d, d, d / 2f, Th.PlaceholderTop, Th.PlaceholderBottom);
            float hx = M + Px(400f);
            name = Text(Th.Title, Th.Ink, 700, hx, Px(364f), Right - hx);
            meta = Text(Th.BodyLarge, Th.Muted, 400, hx, Px(410f), Right - hx);
            bio = Text(Th.Body, Th.Ink, 400, hx, Px(458f), Px(1120f), maxLines: 3);
            more = new TextButton(Th, T("cast.read_more"), primary: false);
            Item(more, hx, Px(556f), more.WidthFor(), Th.ButtonHeight);
            more.Hide();
            more.Ok = () => { var dd = details; if (dd != null) Host.TextSheet(more, dd.Person.Name, dd.Overview ?? ""); };
            rowTitle = Text(Th.Section, Th.Ink, 700, M, Px(707f), ContentW);
            cards = WatchPages.MediaRow(this, this, () => titles, c => { if (c.Payload is MediaItem it) WatchPages.OpenItem(Host, it); },
                barRoom: true, line: TitleLine,
                options: c => { if (c.Payload is MediaItem it) WatchPages.Options(Host, c, it, WatchPages.Context.None, () => { if (person != null) Load(person); }); },
                keys: k => k == "Up" && more.Visibility && RequestFocus(more));
            more.Keys = k => k == "Down" && cards.Count > 0 && cards.FocusCurrent();
        }

        protected override IRecycling Content => cards;

        public override IFocusItem DefaultFocus() =>
            cards.Count > 0 && cards.Ready() ? cards.CellFor(cards.FocusIndex) : more.Visibility ? more : (IFocusItem)backItem;

        public void Bind(Person p, string from)
        {
            person = p;
            details = null;
            head.subtitle.Set(T("path", from ?? "", T("cast.title")));
            name.Set(p.Name);
            meta.Set(People.KindWord(p.Kind));
            bio.Set("");
            more.Hide();
            rowTitle.Set("");
            titles = new MediaItem[0];
            cards.SetCount(0, keepFocus: false);
            LoadPortrait(p.Image);
            Load(p);
        }

        void Load(Person p)
        {
            req++;
            int r = req;
            MediaRepo.Person(p.Id, d =>
            {
                if (r != req || d == null || !HasBody()) return;
                details = d;
                if (d.Person.Image != null && d.Person.Image != p.Image) LoadPortrait(d.Person.Image);
                meta.Set(MediaText.Join(People.KindWord(p.Kind),
                    d.Born > 0 ? T("cast.born", DateTimeOffset.FromUnixTimeMilliseconds(d.Born).ToLocalTime().Year) : "", d.BirthPlace ?? ""));
                var o = d.Overview ?? "";
                bio.Set(o);
                // „Mehr lesen“ only when the biography is longer than its three lines.
                bool long_ = o.Length > 0 && PageMetrics.Lines(o, s => Basics.Measure(s, Th.Body), Px(1120f), 4).Count > 3;
                if (long_) more.Show(); else more.Hide();
                bool same = titles.Select(i => i.Id).SequenceEqual(d.Titles.Select(i => i.Id));
                titles = d.Titles;
                rowTitle.Set(d.Titles.Count == 0 ? "" : MediaText.Join(T("cast.known_from"),
                    d.Titles.Count == 1 ? T("cast.titles_one") : T("cast.titles", d.Titles.Count)));
                cards.SetCount(titles.Count, keepFocus: same);
                cards.Rebind();
            });
        }

        /// <summary>„Serie · als Mara Venn“, „Film · als Lt. Sera Ivo“.</summary>
        string TitleLine(MediaItem i) => MediaText.Join(i.Kind == MediaKind.Series ? T("media.kind_series") : T("media.kind_movie"),
            details != null && details.Roles.TryGetValue(i.Id, out var role) ? T("cast.as", role) : "");

        void LoadPortrait(string url)
        {
            portraitRequest?.Cancel();
            portraitRequest = null;
            portrait.Set(null);
            if (url == null) return;
            int d = (int)Px(PortraitD);
            portraitRequest = ImageCache.Load(url, d, d, false, f => { if (HasBody()) { portraitRequest = null; portrait.Set(f); } });
        }

        protected override void ReloadPictures()
        {
            base.ReloadPictures();
            LoadPortrait(details?.Person.Image ?? person?.Image);
        }
    }

    /// <summary>A title's whole cast (e2's „Alle ansehen“): the portraits seven a row, OK opens a person.</summary>
    sealed class CastPage : StackPage
    {
        readonly BackButton backItem;
        readonly (BaselineText title, BaselineText subtitle) head;
        readonly RecyclingGrid<PersonCell> grid;
        IReadOnlyList<Person> people = new Person[0];
        string from = "";

        public CastPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            head = Heading(T("cast.title"), "", subBase: 215f);
            float w = (ContentW - 6 * Th.CardGap) / 7, h = Px(PersonCell.Height), pitch = Px(PersonCell.Height + 40f);
            int pad = Basics.RimPad(Th), d = (int)Px(PersonCell.CircleR * 2);
            grid = new RecyclingGrid<PersonCell>(7, w, h, Th.CardGap, pitch, () =>
            {
                var c = new PersonCell(Th);
                c.Ok = () => { if (c.Payload is Person p) People.OpenPerson(Host, p, from); };
                return c;
            }, (c, i) => People.Bind(c, people, i, d, cut: false));
            Put(grid, M - pad, Px(270f) - pad, ContentW + 2 * pad, Basics.RowsHeight(Th, Px(270f), h, pitch));
        }

        protected override IRecycling Content => grid;

        public override IFocusItem DefaultFocus() => grid.Count > 0 && grid.Ready() ? grid.CellFor(grid.FocusIndex) : (IFocusItem)backItem;

        public void Bind(IReadOnlyList<Person> list, string title)
        {
            people = list;
            from = title ?? "";
            head.subtitle.Set(T("path", from, T("cast.title")));
            grid.SetCount(list.Count, keepFocus: false);
            grid.Rebind();
        }
    }
}
