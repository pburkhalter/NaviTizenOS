using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;
using FocusDir = Navi.Core.Navigation.FocusDirection;

namespace Navi.Pages
{
    /// <summary>
    /// A row of the request and problem sheets (s1, s4; Android's CheckRow): a box (<see cref="Check"/>: ☐/☑), a radio
    /// (<see cref="Radio"/>: ○/◉) or a season the library has (<see cref="Have"/>: the muted ✓ disc, not focusable), its label
    /// (bold when on), a muted hint at the right; <see cref="Link"/> a row that opens something („Notiz hinzufügen … ›“, its
    /// icon before it). Focused: the sheet's light fill with the rim. Its parts are made once; the mode can change (a pooled
    /// season row).
    /// </summary>
    sealed class CheckRow : FocusItem
    {
        public const int Check = 0, Radio = 1, Have = 2, Link = 3;
        readonly ImageView fill, outline, solid, mark, dot, chevron;
        readonly BaselineText regular, bold, hint;
        int mode = -1;
        bool on;
        string label = "", hintText = "", linkIcon = "phone";

        public CheckRow(Theme th, int mode = Check) : base(th)
        {
            FairyX = 0.97f; FairyY = 0.1f; FairyScale = 0.4f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(th.Px(32f))));
            Basics.Tint(fill, th.Primary);
            fill.Hide();
            outline = AddOver(LineIcons.Picture("box", LineIcons.Sheet, th.Ink));
            solid = AddOver(Basics.NinePatch(Basics.Fill(th.Px(5f))));
            Basics.Tint(solid, th.Ink);
            dot = AddOver(Basics.NinePatch(Basics.Fill(th.Px(6f))));
            Basics.Tint(dot, th.Ink);
            mark = AddOver(LineIcons.Picture("check", 18, th.Light));
            chevron = AddOver(LineIcons.Picture("chevron", LineIcons.Pill, th.Ink));
            regular = AddOver(new BaselineText(th.BodyLarge, th.Ink, 400));
            bold = AddOver(new BaselineText(th.BodyLarge, th.Ink, 700));
            hint = AddOver(new BaselineText(th.Px(20f), th.Ink, 400, HorizontalAlignment.End));
            Mode = mode;
        }

        public int Mode
        {
            get => mode;
            set { if (value == mode) return; mode = value; CanFocus = value != Have; Arrange(); }
        }

        /// <summary>A link row's icon (Ansehen's line icons at 24 px: the phone of „Notiz hinzufügen“).</summary>
        public string LinkIcon
        {
            get => linkIcon;
            set { if (value == linkIcon) return; linkIcon = value; Arrange(); }
        }

        public bool On
        {
            get => on;
            set { if (value == on) return; on = value; Arrange(); }
        }

        public string Label
        {
            get => label;
            set { value = value ?? ""; if (value == label) return; label = value; Name = value; regular.Set(value); bold.Set(value); Arrange(); }
        }

        public string Hint
        {
            get => hintText;
            set { value = value ?? ""; if (value == hintText) return; hintText = value; hint.Set(value); Arrange(); }
        }

        protected override void Sized()
        {
            Radius = BoxH / 2;
            Basics.SetNinePatch(fill, Basics.Fill(Radius));
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Arrange();
        }

        void Arrange()
        {
            if (BoxW <= 0 || mode < 0) return;
            float s = Th.Px(24f), x = BoxX + Th.Px(26f), cy = BoxY + BoxH / 2, cx = x + s / 2;
            // The mark: a box or a radio's outline, a filled box with the light ✓, the muted disc of a season the library has.
            bool box = mode == Check, radio = mode == Radio, have = mode == Have;
            if (mode == Link) { LineIcons.Set(outline, linkIcon, LineIcons.Sheet); }
            else if (box || radio) LineIcons.Set(outline, box ? "box" : "radio", LineIcons.Sheet);
            outline.Show(!have && !(box && on));
            LineIcons.Centre(outline, LineIcons.Sheet, cx, cy);
            solid.Show(box && on || have);
            if (have) { Basics.SetNinePatch(solid, Basics.Fill(s / 2)); Basics.Tint(solid, (Th.Ink & 0xFFFFFFu) | 0x40000000u); }
            else { Basics.SetNinePatch(solid, Basics.Fill(Th.Px(5f))); Basics.Tint(solid, Th.Ink); }
            Basics.Frame(solid, x, cy - s / 2, s, s);
            mark.Show(box && on || have);
            LineIcons.Centre(mark, 18, cx, cy);
            dot.Show(radio && on);
            Basics.Frame(dot, cx - s / 4, cy - s / 4, s / 2, s / 2);
            chevron.Show(mode == Link);
            LineIcons.Centre(chevron, LineIcons.Pill, BoxX + BoxW - Th.Px(34f), cy);
            float base_ = cy + Th.BodyLarge * 0.36f, end = BoxX + BoxW - Th.Px(mode == Link ? 60f : 26f);
            if (hintText.Length > 0)
            {
                float hw = Basics.Measure(hintText, Th.Px(20f));
                hint.Place(end, base_, hw + Th.Px(4f));
                hint.Show();
                end -= hw + Th.Px(20f);
            }
            else hint.Hide();
            float lx = x + s + Th.Px(18f);
            regular.Place(lx, base_, Math.Max(1f, end - lx));
            bold.Place(lx, base_, Math.Max(1f, end - lx));
            bold.Show(on || mode == Link);
            regular.Show(!(on || mode == Link));
        }

        protected override void OnFocus(bool focused) => fill.Show(focused);
    }

    /// <summary>„Betrifft    ‹ Staffel 2, Folge 4 ›“ (s4; Android's AboutRow): the label, the value at the right with arrows when there is a choice.</summary>
    sealed class AboutRow : FocusItem
    {
        readonly ImageView fill;
        readonly BaselineText label, value, left, rightArrow;
        string valueS = "";
        bool arrows;

        public AboutRow(Theme th, string label) : base(th)
        {
            FairyX = 0.97f; FairyY = 0.1f; FairyScale = 0.4f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(th.Px(32f))));
            Basics.Tint(fill, th.Primary);
            fill.Hide();
            this.label = AddOver(new BaselineText(th.BodyLarge, th.Ink, 600));
            this.label.Set(label);
            value = AddOver(new BaselineText(th.BodyLarge, th.Ink, 400, HorizontalAlignment.End));
            left = AddOver(new BaselineText(th.BodyLarge, th.Ink, 400, HorizontalAlignment.End));
            left.Set("‹");
            rightArrow = AddOver(new BaselineText(th.BodyLarge, th.Ink, 400, HorizontalAlignment.End));
            rightArrow.Set("›");
            Name = label;
        }

        public string Value
        {
            get => valueS;
            set { value = value ?? ""; if (value == valueS) return; valueS = value; Name = label.Shown + " " + value; this.value.Set(value); Arrange(); }
        }

        public bool Arrows
        {
            get => arrows;
            set { if (value == arrows) return; arrows = value; Arrange(); }
        }

        protected override void Sized()
        {
            Radius = BoxH / 2;
            Basics.SetNinePatch(fill, Basics.Fill(Radius));
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Arrange();
        }

        void Arrange()
        {
            if (BoxW <= 0) return;
            float base_ = BoxY + BoxH / 2 + Th.BodyLarge * 0.36f, end = BoxX + BoxW - Th.Px(26f);
            label.Place(BoxX + Th.Px(26f), base_, BoxW / 2);
            float vw = Basics.Measure(valueS, Th.BodyLarge);
            if (!arrows) { value.Place(end, base_, vw + Th.Px(4f)); left.Hide(); rightArrow.Hide(); return; }
            rightArrow.Place(end, base_, Th.Px(20f));
            float vEnd = end - Th.Px(30f);
            value.Place(vEnd, base_, vw + Th.Px(4f));
            left.Place(vEnd - vw - Th.Px(16f), base_, Th.Px(20f));
            left.Show();
            rightArrow.Show();
        }

        protected override void OnFocus(bool focused) => fill.Show(focused);
    }

    /// <summary>
    /// „Aurora anfragen“ (owner 2026-11-29, H2, draft s1; Android's RequestSheet): „Alle Staffeln“, every season (those the
    /// library has with ✓ and „vorhanden“, asked ones „angefragt“, the others to tick: „5 Folgen“ or „ab 14. Jan.“; up to
    /// seven, more scroll), HD · 4K only when the server offers 4K, a line where to follow it, „Abbrechen“ · „Anfrage
    /// senden“. [preset] ticks only those seasons (a season card's OK); without it the first missing one (a server without
    /// season choice: all). Tizen: one per stack, built ahead (its season rows a step), bound by <see cref="Open"/>.
    /// </summary>
    sealed class RequestSheet : FormSheet
    {
        const int MaxRows = 7, RowsAhead = 1 + MaxRows + 1;
        const float Pad = 34f, W = 720f, RowH = 64f;
        readonly BaselineText title, sub, note;
        readonly View line;
        readonly List<ChoicePill> quality = new List<ChoicePill>();
        /// <summary>The seasons' list: a clip with its rows on a track (the first is „Alle Staffeln“).</summary>
        readonly View clip, track;
        readonly List<CheckRow> pool = new List<CheckRow>();
        readonly TextButton send, cancel;
        RequestDetails d;
        List<RequestSeason> open = new List<RequestSeason>();
        readonly List<(RequestSeason season, CheckRow row)> seasonRows = new List<(RequestSeason, CheckRow)>();
        CheckRow all;
        bool is4k, showQuality, series;
        int scroll, visibleRows;
        Action done;

        public RequestSheet(IStackHost host) : base(host)
        {
            title = Box.Text(Px(32f), Th.Ink, 700, 0, 0, 1);
            sub = Box.Text(Th.Caption, Th.Muted, 400, 0, 0, 1);
            line = Box.Put(Basics.Box(1, 1), 0, 0, 1, 1);
            line.BackgroundColor = Colors.C(Th.Divider);
            foreach (var label in new[] { "HD", "4K" })
            {
                int at = quality.Count;
                var p = Box.Item(new ChoicePill(Th, label, Th.Primary, Th.Calm), 0, 0, Px(80f), Px(48f));
                p.Ok = () => { is4k = at == 1; for (int j = 0; j < quality.Count; j++) quality[j].Chosen = j == at; };
                quality.Add(p);
            }
            clip = Box.Put(Basics.Placed(new View { ClippingMode = ClippingModeType.ClipToBoundingBox }), 0, 0, 1, 1);
            track = Basics.Placed(new View());
            clip.Add(track);
            note = Box.Text(Th.Caption, Th.Ink, 400, 0, 0, 1, text: T("requests.dialog.note"));
            send = Box.Item(new TextButton(Th, T("requests.send"), primary: true), 0, 0, Px(160f), Th.ButtonHeight);
            cancel = Box.Item(new TextButton(Th, T("action.cancel"), primary: false), 0, 0, Px(160f), Th.ButtonHeight);
            send.Ok = Submit;
            cancel.Ok = () => Close(focus: true);
        }

        /// <summary>A season row (or „Alle Staffeln“) made ahead; false when the pool has a screen's worth.</summary>
        public override bool Grow()
        {
            if (pool.Count >= RowsAhead) return false;
            Row(pool.Count);
            return true;
        }

        int RowW => (int)(Px(W - 2 * Pad + 28f) + 2 * Basics.RimPad(Th));

        CheckRow Row(int i)
        {
            while (pool.Count <= i)
            {
                var r = new CheckRow(Th);
                r.SetSize(RowW, (int)Px(RowH));
                r.Hide();
                track.Add(r);
                int at = pool.Count;
                r.Ok = () => Toggle(at);
                r.FocusChanged += (_, has) => { if (has) Reveal(at); };
                pool.Add(r);
            }
            return pool[i];
        }

        /// <summary>
        /// Opens it for [details] beside [from]; [preset] ticks only those seasons, [only4k] asks a film the library has in 4K
        /// („4K anfragen“), [onDone] runs after a request went through.
        /// </summary>
        public void Open(FocusItem from, RequestDetails details, ISet<int> preset = null, bool only4k = false, Action onDone = null)
        {
            d = details;
            done = onDone;
            is4k = only4k;
            series = details.Title.Kind == MediaKind.Series;
            open = details.Seasons.Where(s => s.Status == Availability.Unknown).ToList();
            showQuality = details.Can4k && !only4k;
            visibleRows = series ? Math.Min(details.Seasons.Count, MaxRows) : 0;
            float pad = Px(Pad), w = Px(W), rowH = Px(RowH), listH = series ? rowH * (visibleRows + 1) : 0f;
            float h = pad + Px(78f) + Px(18f) + listH + (showQuality ? rowH : 0f) + Px(70f) + Th.ButtonHeight + pad;
            Place(from, w, h);
            float x = pad, iw = w - 2 * pad;
            title.Set(T(only4k ? "requests.title_ask_4k" : "requests.title_ask", details.Title.Title));
            title.Place(x, pad + Px(30f), iw);
            sub.Set(T(series ? "requests.choose_season" : "search.kind.movie"));
            sub.Place(x, pad + Px(66f), iw);
            float y = pad + Px(78f);
            Basics.Frame(line, x, y, iw, 1);
            y += Px(18f);
            for (int i = 0; i < quality.Count; i++)
            {
                quality[i].Chosen = i == 0;
                quality[i].Show(showQuality);
                Box.Move(quality[i], x + i * Px(94f), y);
            }
            if (showQuality) y += rowH;
            seasonRows.Clear();
            int rp = Basics.RimPad(Th);
            if (series)
            {
                Basics.Frame(clip, x - Px(14f) - rp, y, RowW, listH);
                clip.Show();
                all = Row(0);
                all.Mode = CheckRow.Check;
                all.Label = T("requests.all_seasons");
                all.Hint = "";
                all.Position2D = new Position2D(0, 0);
                all.Show();
                this.preset = preset;
                // The rows made ahead are bound now, and every row up to the last ticked one (the focus starts on the first);
                // a longer series' further rows lie below the list's window: made one per tick (S3: a key's frame makes
                // none), or at once when the person acts on the sheet before they are there.
                int now = Math.Min(details.Seasons.Count, Math.Max(pool.Count - 1, LastTicked(details) + 1));
                while (seasonRows.Count < now) BindSeason();
                for (int i = details.Seasons.Count + 1; i < pool.Count; i++) pool[i].Hide();
                StartRows();
                scroll = 0;
                track.PositionY = 0;
                y += listH;
            }
            else
            {
                all = null;
                clip.Hide();
            }
            note.Place(x, y + Px(44f), iw);
            SyncSelection();
            Opened(from);
        }

        ISet<int> preset;
        /// <summary>Makes the season rows past those bound at the opening, one per tick (Kept in a field: a collected NUI timer never fires).</summary>
        Timer rowsTimer;

        /// <summary>Whether [s], when missing, starts ticked: [preset]'s seasons, else the first missing one (a server without season choice: all).</summary>
        bool Ticked(RequestSeason s) => preset != null ? preset.Contains(s.Number) : !d.Partial || s == open.FirstOrDefault();

        /// <summary>The index of the last season that starts ticked when the person may choose (−1: none to show at once).</summary>
        int LastTicked(RequestDetails details)
        {
            if (!details.Partial) return -1;
            int last = -1;
            for (int i = 0; i < details.Seasons.Count; i++) if (!Taken(details.Seasons[i]) && Ticked(details.Seasons[i])) last = i;
            return last;
        }

        /// <summary>The library has [s] or it is asked for already (its row shows the muted ✓).</summary>
        static bool Taken(RequestSeason s) => s.Status == Availability.Available || s.Status == Availability.Requested ||
            s.Status == Availability.Processing || s.Status == Availability.Partial;

        /// <summary>The next season's row: made (or taken from the pool), bound and placed.</summary>
        void BindSeason()
        {
            int i = seasonRows.Count;
            var s = d.Seasons[i];
            var r = Row(i + 1);
            bool have = s.Status == Availability.Available, asked = Taken(s) && !have;
            r.Mode = have || asked ? CheckRow.Have : CheckRow.Check;
            r.Label = T("media.season", s.Number);
            r.Hint = have ? T("requests.season_have") : asked ? T("requests.season_asked")
                : s.AirDate > Clock.NowMs ? T("requests.season_from", MediaText.Day(s.AirDate))
                : s.Episodes > 0 ? s.Episodes == 1 ? T("requests.one_episode") : T("requests.episodes", s.Episodes) : "";
            r.On = !have && !asked && Ticked(s);
            // Only a season to choose takes the focus (a server without season choice takes the series whole: the boxes
            // follow „Alle Staffeln“); set every time, a pool row may come from another title.
            r.CanFocus = !have && !asked && d.Partial;
            r.Position2D = new Position2D(0, (int)((i + 1) * Px(RowH)));
            r.Show();
            seasonRows.Add((s, r));
        }

        bool RowsPending => series && d != null && seasonRows.Count < d.Seasons.Count;

        void StartRows()
        {
            if (!RowsPending) { rowsTimer?.Stop(); return; }
            if (rowsTimer == null)
            {
                rowsTimer = new Timer(40);
                rowsTimer.Tick += Ui.Tick("request sheet rows", () =>
                {
                    if (!HasBody() || !RowsPending) return false;
                    BindSeason();
                    return RowsPending;
                });
            }
            if (!rowsTimer.IsRunning()) rowsTimer.Start();
        }

        /// <summary>The person acts on the sheet: every season's row now (the choice and the request need them all).</summary>
        void FinishRows()
        {
            if (!RowsPending) return;
            while (RowsPending) BindSeason();
            rowsTimer?.Stop();
            SyncSelection();
        }

        void Toggle(int at)
        {
            FinishRows();
            if (at == 0) { ToggleAll(); return; }
            var (s, r) = seasonRows[at - 1];
            if (s.Status != Availability.Unknown || !d.Partial) return;
            r.On = !r.On;
            SyncSelection();
        }

        void ToggleAll()
        {
            bool on = !(all?.On ?? false);
            foreach (var (s, r) in seasonRows) if (s.Status == Availability.Unknown) r.On = on;
            SyncSelection();
        }

        void SyncSelection()
        {
            var selected = seasonRows.Where(x => x.season.Status == Availability.Unknown && x.row.On).Select(x => x.season).ToList();
            // Seasons whose rows are still to come (a long series, one a tick) count as they will start.
            if (series && d != null)
                for (int i = seasonRows.Count; i < d.Seasons.Count; i++)
                    if (d.Seasons[i].Status == Availability.Unknown && Ticked(d.Seasons[i])) selected.Add(d.Seasons[i]);
            if (all != null) all.On = open.Count > 0 && selected.Count == open.Count;
            send.Label = selected.Count == 1 && d.Partial ? T("requests.ask_one_season", selected[0].Number) : T("requests.send");
            float sw = send.WidthFor(), cw = cancel.WidthFor(), pad = Px(Pad), w = Px(W);
            float by = PanelH - pad - Th.ButtonHeight;
            Box.Resize(send, sw);
            Box.Resize(cancel, cw);
            Box.Move(send, w - pad - sw, by);
            Box.Move(cancel, w - pad - sw - Px(16f) - cw, by);
        }

        float PanelH
        {
            get
            {
                float pad = Px(Pad), rowH = Px(RowH), listH = series ? rowH * (visibleRows + 1) : 0f;
                return pad + Px(78f) + Px(18f) + listH + (showQuality ? rowH : 0f) + Px(70f) + Th.ButtonHeight + pad;
            }
        }

        /// <summary>The list scrolls so row [at] shows whole (eight rows at once: „Alle Staffeln“ and seven seasons).</summary>
        void Reveal(int at)
        {
            int shown = visibleRows + 1;
            if (at < scroll) scroll = at;
            else if (at >= scroll + shown) scroll = at - shown + 1;
            track.PositionY = -(int)(scroll * Px(RowH));
        }

        protected override IFocusItem First() =>
            seasonRows.FirstOrDefault(x => x.row.On && x.row.CanFocus).row ?? (all != null ? all : (IFocusItem)send);

        /// <summary>The focusable rows in order (Up/Down walk them).</summary>
        List<CheckRow> Stops()
        {
            var outp = new List<CheckRow>();
            if (all != null) outp.Add(all);
            foreach (var (_, r) in seasonRows) if (r.CanFocus) outp.Add(r);
            return outp;
        }

        IFocusItem QualityFocus() => showQuality ? quality[is4k ? 1 : 0] : null;

        public override IFocusItem Move(IFocusItem focused, FocusDir dir)
        {
            if (!Owns(focused)) return null;
            // Past the rows made so far (Down from the last one, Up from the buttons): the rest now (they come one per tick
            // after the opening).
            if (RowsPending && (dir == FocusDir.Down && Stops().LastOrDefault() == focused || dir == FocusDir.Up && (focused == send || focused == cancel)))
                FinishRows();
            var stops = Stops();
            if (focused is ChoicePill p && quality.Contains(p))
            {
                int i = quality.IndexOf(p);
                if (dir == FocusDir.Left) return i > 0 ? quality[i - 1] : focused;
                if (dir == FocusDir.Right) return i + 1 < quality.Count ? quality[i + 1] : focused;
                if (dir == FocusDir.Down) return stops.FirstOrDefault() ?? (IFocusItem)send;
                return focused;
            }
            if (focused == send || focused == cancel)
            {
                if (dir == FocusDir.Left) return cancel;
                if (dir == FocusDir.Right) return send;
                if (dir == FocusDir.Up) return (IFocusItem)stops.LastOrDefault() ?? QualityFocus() ?? focused;
                return focused;
            }
            int k = stops.IndexOf(focused as CheckRow);
            if (dir == FocusDir.Up) return k > 0 ? stops[k - 1] : QualityFocus() ?? focused;
            if (dir == FocusDir.Down) return k + 1 < stops.Count ? stops[k + 1] : (IFocusItem)send;
            return focused;
        }

        public override bool Owns(IFocusItem item) =>
            item != null && (item == send || item == cancel || item is ChoicePill p && quality.Contains(p) || item is CheckRow r && pool.Contains(r));

        void Submit()
        {
            FinishRows();
            var chosen = seasonRows.Where(x => x.season.Status == Availability.Unknown && x.row.On).Select(x => x.season.Number).ToList();
            var act = Host.Main;
            if (series && chosen.Count == 0) { act.Say(T("requests.choose_season"), 4); return; }
            IReadOnlyList<int> seasons = series && d.Partial ? chosen : null;
            var t = d.Title;
            bool k4 = is4k;
            var after = done;
            Close(focus: true);
            RequestsRepo.Request(t.Kind, t.TmdbId, seasons, k4, err =>
            {
                act.Say(err ?? T("requests.sent", t.Title), err == null ? 4 : 6);
                if (err == null) after?.Invoke();
            });
        }
    }

    /// <summary>
    /// „Problem melden“ (owner 2026-11-29, H2, draft s4; Android's IssueSheet): „Betrifft“ (‹ the whole title / an episode ›,
    /// Left/Right), Bild · Ton · Untertitel · Anderes with what each means, „Notiz hinzufügen · optional, am Handy ›“ (the
    /// phone page's field; the words come back here while the sheet waits behind it), „Abbrechen“ · „Melden“. Tizen: one per
    /// stack, built ahead, bound by <see cref="Open"/>.
    /// </summary>
    sealed class IssueSheet : FormSheet
    {
        const float Pad = 34f, W = 720f, RowH = 64f;
        readonly BaselineText title, sub;
        readonly View lineA, lineB, lineC;
        readonly AboutRow about;
        readonly List<(IssueKind kind, CheckRow row)> kinds = new List<(IssueKind, CheckRow)>();
        readonly CheckRow note;
        readonly TextButton send, cancel;
        RequestTitle subject;
        List<(int season, int episode, string label)> abouts = new List<(int, int, string)>();
        int at;
        string noteText = "";
        /// <summary>The phone page is open for the note: the sheet waits behind it.</summary>
        bool waitingNote;

        public IssueSheet(IStackHost host) : base(host)
        {
            title = Box.Text(Px(32f), Th.Ink, 700, 0, 0, 1, text: T("requests.report.title"));
            sub = Box.Text(Th.Caption, Th.Muted, 400, 0, 0, 1, text: T("requests.report.meta"));
            View Line()
            {
                var v = Box.Put(Basics.Box(1, 1), 0, 0, 1, 1);
                v.BackgroundColor = Colors.C(Th.Divider);
                return v;
            }
            lineA = Line(); lineB = Line(); lineC = Line();
            about = Box.Item(new AboutRow(Th, T("requests.report.about")), 0, 0, Px(W - 2 * Pad + 28f), Px(RowH));
            foreach (var (k, h) in new[] { (IssueKind.Video, "requests.issue.video_hint"), (IssueKind.Audio, "requests.issue.audio_hint"),
                (IssueKind.Subtitles, "requests.issue.subtitles_hint"), (IssueKind.Other, "") })
            {
                var r = Box.Item(new CheckRow(Th, CheckRow.Radio), 0, 0, Px(W - 2 * Pad + 28f), Px(RowH));
                r.Label = RequestText.IssueKindOf(k);
                r.Hint = h.Length == 0 ? "" : T(h);
                r.Ok = () => { foreach (var x in kinds) x.row.On = x.row == r; };
                kinds.Add((k, r));
            }
            note = Box.Item(new CheckRow(Th, CheckRow.Link), 0, 0, Px(W - 2 * Pad + 28f), Px(RowH));
            note.Ok = AskNote;
            send = Box.Item(new TextButton(Th, T("requests.report.send"), primary: true), 0, 0, Px(160f), Th.ButtonHeight);
            cancel = Box.Item(new TextButton(Th, T("action.cancel"), primary: false), 0, 0, Px(160f), Th.ButtonHeight);
            send.Ok = Submit;
            cancel.Ok = () => Close(focus: true);
        }

        public override bool KeepOnHide => waitingNote;

        /// <summary>
        /// Opens it for [title] beside [from]: „Betrifft“ offers the whole title and [episodes] (a series' every episode),
        /// starting on [current] (the next one) when it is among them.
        /// </summary>
        public void Open(FocusItem from, RequestTitle title, IReadOnlyList<MediaItem> episodes = null, MediaItem current = null)
        {
            subject = title;
            abouts = new List<(int, int, string)> { (0, 0, T(title.Kind == MediaKind.Series ? "requests.report.whole_series" : "requests.report.whole_movie")) };
            foreach (var e in episodes ?? new MediaItem[0])
                if (e.SeasonNumber > 0 && e.EpisodeNumber > 0) abouts.Add((e.SeasonNumber, e.EpisodeNumber, T("requests.issue.episode", e.SeasonNumber, e.EpisodeNumber)));
            at = 0;
            if (current != null)
            {
                int i = abouts.FindIndex(x => x.season == current.SeasonNumber && x.episode == current.EpisodeNumber);
                if (i > 0) at = i;
            }
            noteText = "";
            waitingNote = false;
            foreach (var x in kinds) x.row.On = false;
            note.Label = T("requests.report.note");
            note.Hint = T("requests.report.note_hint");
            float pad = Px(Pad), w = Px(W), rowH = Px(RowH);
            float h = pad + Px(78f) + Px(18f) + rowH + Px(18f) + 4 * rowH + Px(18f) + rowH + Px(30f) + Th.ButtonHeight + pad;
            Place(from, w, h);
            float x0 = pad, iw = w - 2 * pad;
            title_(x0, pad, iw);
            float y = pad + Px(78f);
            Basics.Frame(lineA, x0, y, iw, 1);
            y += Px(9f);
            Box.Move(about, x0 - Px(14f), y);
            about.Value = abouts[at].label;
            about.Arrows = abouts.Count > 1;
            y += rowH + Px(9f);
            Basics.Frame(lineB, x0, y, iw, 1);
            y += Px(9f);
            foreach (var (_, r) in kinds) { Box.Move(r, x0 - Px(14f), y); y += rowH; }
            y += Px(9f);
            Basics.Frame(lineC, x0, y, iw, 1);
            y += Px(9f);
            Box.Move(note, x0 - Px(14f), y);
            float by = h - pad - Th.ButtonHeight, sw = send.WidthFor(), cw = cancel.WidthFor();
            Box.Resize(send, sw);
            Box.Resize(cancel, cw);
            Box.Move(send, w - pad - sw, by);
            Box.Move(cancel, w - pad - sw - Px(16f) - cw, by);
            Opened(from);
        }

        void title_(float x, float pad, float iw)
        {
            title.Place(x, pad + Px(30f), iw);
            sub.Place(x, pad + Px(66f), iw);
        }

        void Step(int dir)
        {
            if (abouts.Count < 2) return;
            at = (at + dir + abouts.Count) % abouts.Count;
            about.Value = abouts[at].label;
        }

        /// <summary>The note on the phone (H1's dictation path): its words come back to the sheet, which stays open behind the phone page.</summary>
        void AskNote()
        {
            var act = Host.Main;
            var screen = act.Current;
            waitingNote = true;
            PhoneDictation.Await(text =>
            {
                PhoneDictation.Stop();
                waitingNote = false;
                if (act.Current != screen) act.Back();
                // The sheet was closed meanwhile (Back on the phone's page, then on the sheet): the words go nowhere.
                else if (!IsOpen) return;
                if (!IsOpen || !HasBody()) return;
                var t = (text ?? "").Trim();
                noteText = t.Length > 2000 ? t.Substring(0, 2000) : t;
                note.Label = noteText.Length == 0 ? T("requests.report.note") : T("requests.report.note_added");
                note.Hint = noteText.Length == 0 ? T("requests.report.note_hint") : Basics.Fit(noteText, Px(20f), 400, Px(300f));
                Basics.FocusHost?.RequestFocus(send);
            });
            act.Open(Routes.PhoneAt(WebSetup.AnchorNote));
        }

        protected override IFocusItem First() => kinds[0].row;

        /// <summary>Closed while the phone page waits for the note: the phone page's field goes again.</summary>
        protected override void Closed()
        {
            if (waitingNote) PhoneDictation.Stop();
            waitingNote = false;
        }

        public override IFocusItem Move(IFocusItem focused, FocusDir dir)
        {
            if (!Owns(focused)) return null;
            var order = new List<IFocusItem> { about };
            order.AddRange(kinds.Select(x => (IFocusItem)x.row));
            order.Add(note);
            if (focused == about && (dir == FocusDir.Left || dir == FocusDir.Right)) { Step(dir == FocusDir.Left ? -1 : 1); return about; }
            if (focused == send || focused == cancel)
            {
                if (dir == FocusDir.Left) return cancel;
                if (dir == FocusDir.Right) return send;
                if (dir == FocusDir.Up) return note;
                return focused;
            }
            int k = order.IndexOf(focused);
            if (dir == FocusDir.Up) return k > 0 ? order[k - 1] : focused;
            if (dir == FocusDir.Down) return k + 1 < order.Count ? order[k + 1] : (IFocusItem)send;
            return focused;
        }

        public override bool Owns(IFocusItem item) =>
            item != null && (item == about || item == note || item == send || item == cancel || kinds.Any(x => x.row == item));

        void Submit()
        {
            var act = Host.Main;
            var chosen = kinds.FirstOrDefault(x => x.row.On);
            if (chosen.row == null) { act.Say(T("requests.report.choose"), 4); Basics.FocusHost?.RequestFocus(kinds[0].row); return; }
            var (season, episode, _) = abouts[at];
            var t = subject;
            var text = noteText;
            PhoneDictation.Stop();
            waitingNote = false;
            Close(focus: true);
            RequestsRepo.Report(t.Kind, t.TmdbId, chosen.kind, season, episode, text, err => act.Say(err ?? T("requests.reported_done"), err == null ? 4 : 6));
        }
    }
}
