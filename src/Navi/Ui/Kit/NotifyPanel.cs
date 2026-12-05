using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Content;
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;
using FocusDir = Navi.Core.Navigation.FocusDirection;

namespace Navi.Kit
{
    /// <summary>
    /// The bell's list (owner 2026-12-04, drafts b3–b6, b9; Android's NotifyPanel, 1f2ae65): a sheet under the bell at the
    /// content's right edge over the dimmed page. „Benachrichtigungen · 2 neu“ and the filter Meine · Alle (only where
    /// everyone's requests may be seen), then „Dienste“ (the problems, on top: they are current) and „Jetzt verfügbar“ (the
    /// titles, newest first), at the end „Alle löschen“ with the hint that problems stay. Empty: one line of what shows
    /// here. Rows scroll with the focus (about five show). The focus stays inside (<see cref="Move"/>); Back closes it
    /// (<see cref="NotifyBell"/>). A design draws it by subclassing (<see cref="SheetTop"/>, <see cref="Veil"/>, …): the
    /// layout and the keys are shared. Words from <see cref="NotifyText"/>.
    ///
    /// Tizen: built ahead (<see cref="Grow"/>: the frame, then a row of its pool a step) and bound when it opens or its data
    /// changes, where Android makes its handful of views on each bind; rows past the pool (a long month of titles) are
    /// made one per 40 ms tick below the list's window (<see cref="MakeLater"/>), never in the bind's frame.
    /// </summary>
    abstract class NotifyPanel : FixedLayer, IFocusMover
    {
        public const int FirstRow = -2, None = -1;
        const float RowH = 96f, RowPitch = 104f, HeadingH = 44f, FooterH = 110f, EmptyH = 250f;
        /// <summary>Rows made ahead (b3: three titles and a problem, the list shows about five).</summary>
        const int Pool = 6;
        const uint ScrollMs = 180;

        protected readonly Theme Th;

        /// <summary>The sheet's top (screen px): under the header.</summary>
        protected abstract float SheetTop { get; }
        /// <summary>The page's veil under the sheet.</summary>
        protected abstract uint Veil { get; }
        protected virtual float SheetWidth => Th.Px(700f);
        protected virtual float SheetRight => Th.CanvasW * Th.Scale - Th.Margin;
        protected virtual float SheetRadius => Th.Px(24f);
        protected virtual uint SheetFill => Th.Sheet;

        /// <summary>What the rows do (the bell's controller).</summary>
        public interface IActions
        {
            void OpenTitle(NotifyEntry e);
            void Problem(ServiceProblem p);
            void Filter(NotifyFilter f);
            void Clear();
        }

        public IActions Actions;
        /// <summary>A Navi profile's name for a library account (the line's „angefragt von Leo“).</summary>
        public Func<string, string> Names = _ => null;

        View veil, clip, content, divider;
        ImageView sheet, emptyDisc, emptyBell;
        BaselineText title, fresh, hint, emptyTitle, emptyText;
        readonly List<BaselineText> headings = new List<BaselineText>();
        NotifyButton mine, all, clear;
        EmptyHolder holder;
        readonly List<NotifyRow> rows = new List<NotifyRow>();
        /// <summary>The focusables in their order: the filter, the rows, „Alle löschen“ (or the empty list's holder).</summary>
        readonly List<FocusItem> focusables = new List<FocusItem>();
        /// <summary>The frame's parts made so far (<see cref="FrameParts"/>: three steps of ≈ 10 views, the TV's 46 ms step split).</summary>
        int framed;
        const int FrameParts = 3;
        bool Framed => framed >= FrameParts;
        float listH, scroll;
        Animation scrollAnim;
        /// <summary>A section's first row → its heading's top (list px): the heading scrolls in with it (Android d24b38f).</summary>
        readonly Dictionary<NotifyRow, float> headTops = new Dictionary<NotifyRow, float>();
        /// <summary>Rows past the pool still to make (their place in the list and their bind), one per tick of <see cref="later"/>.</summary>
        readonly Queue<(float y, Action<NotifyRow> bind)> waiting = new Queue<(float, Action<NotifyRow>)>();
        // Kept in a field: a collected NUI timer never fires.
        Timer later;

        protected NotifyPanel(Theme th)
        {
            Th = th;
            Hide();
        }

        /// <summary>Built ahead: one more part a step (the frame, then a row of the pool); false when all are there.</summary>
        public bool Grow()
        {
            if (!Framed) { FramePart(); return true; }
            if (rows.Count < Pool) { NewRow(); return rows.Count < Pool; }
            return false;
        }

        float Px(float v) => Th.Px(v);

        /// <summary>The next part of the frame: the sheet and its heading, then the list's frame and the foot, then the empty list's.</summary>
        void FramePart()
        {
            int part = framed++;
            if (part == 0) FrameHead();
            else if (part == 1) FrameList();
            else FrameEmpty();
        }

        void FrameHead()
        {
            veil = Basics.Box(Ui.W, Ui.H);
            veil.BackgroundColor = Colors.C(Veil);
            Add(veil);
            sheet = Put(Basics.NinePatch(Basics.Fill(SheetRadius)), 0, 0, 1, 1);
            Basics.Tint(sheet, SheetFill);
            title = Text(Px(30f), Th.Ink, 700, 0, 0, 1, text: T("notify.title"));
            fresh = Text(Px(22f), Th.Muted, 400, 0, 0, 1);
            mine = Item(new NotifyButton(Th, T("notify.filter.mine")), 0, 0, 1, Px(44f));
            all = Item(new NotifyButton(Th, T("notify.filter.all")), 0, 0, 1, Px(44f));
            mine.Ok = () => Actions?.Filter(NotifyFilter.Mine);
            all.Ok = () => Actions?.Filter(NotifyFilter.All);
        }

        void FrameList()
        {
            clip = Basics.Placed(new View { ClippingMode = ClippingModeType.ClipToBoundingBox });
            Add(clip);
            content = Basics.Box(1, 1);
            clip.Add(content);
            for (int i = 0; i < 2; i++)
            {
                var h = new BaselineText(Px(20f), Th.Muted, 500);
                content.Add(h);
                headings.Add(h);
            }
            divider = Basics.Box(1, 1);
            divider.BackgroundColor = Colors.C(Th.Divider);
            Add(divider);
            clear = Item(new NotifyButton(Th, T("notify.clear"), trash: true, filled: true), 0, 0, 1, Px(52f));
            clear.Ok = () => Actions?.Clear();
            hint = Text(Px(19f), Th.Muted, 400, 0, 0, 1, text: T("notify.problems_stay"), align: HorizontalAlignment.End);
        }

        void FrameEmpty()
        {
            emptyDisc = Put(Basics.Placed(new ImageView()), 0, 0, Px(84f), Px(84f));
            emptyBell = Put(LineIcons.Picture("bell", LineIcons.Sheet, Th.Ink), 0, 0, LineIcons.Sheet + 2 * LineIcons.Room, LineIcons.Sheet + 2 * LineIcons.Room);
            holder = Item(new EmptyHolder(Th), 0, 0, Px(84f), Px(84f));
            emptyTitle = Text(Px(26f), Th.Ink, 600, 0, 0, 1, text: T("notify.empty"), align: HorizontalAlignment.Center);
            emptyText = Text(Px(21f), Th.Muted, 400, 0, 0, 1, maxLines: 2, text: T("notify.empty_text"), align: HorizontalAlignment.Center);
            // The empty list's disc: a calm circle of the design's (baked once per size, Shapes).
            int d = (int)Px(84f);
            Shapes.Get(() => Basics.Flat(d, d, d / 2f, Th.Calm), url => { if (emptyDisc.HasBody()) emptyDisc.ResourceUrl = url; });
        }

        NotifyRow NewRow()
        {
            var r = new NotifyRow(Th);
            r.SetSize((int)(SheetWidth - Px(44f)) + 2 * r.Pad, (int)Px(RowH) + 2 * r.Pad);
            r.FocusChanged += (row, on) => { if (on) Reveal(row); };
            r.Hide();
            content.Add(r);
            rows.Add(r);
            return r;
        }

        /// <summary>The focused item's index among the focusables (-1: none has it): a rebind keeps the place.</summary>
        public int FocusedIndex() => focusables.FindIndex(f => f.Focused);

        public IReadOnlyList<FocusItem> Focusables => focusables;

        /// <summary>
        /// Shows [s] ([dots]: what was unread when the list opened, <c>r:&lt;request&gt;</c>); the focusable to focus
        /// afterwards in their order ([focus] <see cref="FirstRow"/>: the first row, else the first focusable; <see cref="None"/>:
        /// none), or null.
        /// </summary>
        public FocusItem Bind(Notifications.Snapshot s, ISet<string> dots, int focus)
        {
            while (!Framed) FramePart();
            focusables.Clear();
            waiting.Clear();
            float w = SheetWidth, left = SheetRight - w, top = SheetTop, pad = Px(36f), right = left + w - pad;
            // The heading: the title, „2 neu“, the filter at the right.
            float titleW = Basics.Measure(T("notify.title"), Px(30f), 700);
            title.Place(left + pad, top + Px(58f), titleW + Px(4f));
            int newOnes = s.Available.Count(e => dots.Contains("r:" + e.RequestId));
            fresh.Set(newOnes > 0 ? T("notify.new", newOnes) : "");
            fresh.Place(left + pad + titleW + Px(16f), top + Px(58f), Px(160f));
            if (s.SeesAll)
            {
                float x = right;
                foreach (var b in new[] { all, mine })
                {
                    float bw = b.WantedWidth(Px(44f));
                    Resize(b, bw);
                    Move(b, x - bw, top + Px(26f));
                    x -= bw + Px(8f);
                }
                mine.Chosen = s.Filter == NotifyFilter.Mine;
                all.Chosen = s.Filter == NotifyFilter.All;
                mine.Show(); all.Show();
                focusables.Add(mine);
                focusables.Add(all);
            }
            else { mine.Hide(); all.Hide(); }
            float listTop = top + Px(88f);
            bool empty = s.Problems.Count == 0 && s.Available.Count == 0;
            bool footer = s.Total > 0 || s.Problems.Count > 0;
            int used = 0, headingsUsed = 0;
            if (empty)
            {
                listH = Px(EmptyH);
                clip.Hide();
                float cx = left + w / 2;
                Basics.Frame(emptyDisc, cx - Px(42f), listTop + Px(24f), Px(84f), Px(84f));
                LineIcons.Centre(emptyBell, LineIcons.Sheet, cx, listTop + Px(66f));
                Move(holder, cx - Px(42f), listTop + Px(24f));
                emptyTitle.Place(cx, listTop + Px(150f), w - Px(72f));
                emptyText.Place(cx, listTop + Px(190f), w - Px(72f));
                foreach (var v in new View[] { emptyDisc, emptyBell, holder, emptyTitle, emptyText }) v.Show();
                if (focusables.Count == 0) focusables.Add(holder);
            }
            else
            {
                foreach (var v in new View[] { emptyDisc, emptyBell, holder, emptyTitle, emptyText }) v.Hide();
                // The rows in the list's own coordinates (the clip at the list's top left).
                float y = Px(4f), headAt = -1f;
                void Heading(string text)
                {
                    headAt = y;
                    var h = headingsUsed < headings.Count ? headings[headingsUsed] : null;
                    if (h == null) { h = new BaselineText(Px(20f), Th.Muted, 500); content.Add(h); headings.Add(h); }
                    headingsUsed++;
                    h.Set(text);
                    h.Place(pad, y + Px(26f), w - 2 * pad);
                    h.Show();
                    y += Px(HeadingH);
                }
                // A row of the pool now; past it, the row waits for a tick (it lies below the list's first screen).
                void Row(Action<NotifyRow> bind)
                {
                    float head = headAt;
                    headAt = -1f;
                    Action<NotifyRow> b = r => { if (head >= 0f) headTops[r] = head; else headTops.Remove(r); bind(r); };
                    if (used < rows.Count) { Place(rows[used++], y); b(rows[used - 1]); }
                    else waiting.Enqueue((y, b));
                    y += Px(RowPitch);
                }
                if (s.Problems.Count > 0)
                {
                    Heading(T("notify.section.services"));
                    foreach (var p in s.Problems)
                    {
                        var problem = p;
                        Row(r =>
                        {
                            r.Bind(problem, IconOf(problem));
                            r.Ok = () => Actions?.Problem(problem);
                        });
                    }
                }
                if (s.Available.Count > 0)
                {
                    Heading(T("notify.section.available"));
                    foreach (var e in s.Available)
                    {
                        var entry = e;
                        bool dot = dots.Contains("r:" + e.RequestId);
                        Row(r =>
                        {
                            r.Bind(entry, Names, dot);
                            r.Ok = () => Actions?.OpenTitle(entry);
                        });
                    }
                }
                float max = Px(Basics.ContentBottom) - listTop - Px(FooterH);
                listH = Math.Min(y, max);
                Basics.Frame(clip, left, listTop, w, listH);
                content.Size2D = new Size2D((int)w, (int)Math.Ceiling(y));
                clip.Show();
            }
            for (int i = used; i < rows.Count; i++) { rows[i].Hide(); rows[i].DropPictures(); rows[i].Payload = null; }
            for (int i = headingsUsed; i < headings.Count; i++) headings[i].Hide();
            if (scroll > Math.Max(0f, (content?.SizeHeight ?? 0f) - listH) || empty) ScrollTo(0f, false);
            Fade(null);
            float bottom = listTop + listH;
            if (footer)
            {
                float dividerY = bottom + Px(10f);
                Basics.Frame(divider, left + pad, dividerY, w - 2 * pad, Math.Max(1f, Px(1.5f)));
                divider.Show();
                if (s.Total > 0)
                {
                    Resize(clear, clear.WantedWidth(Px(52f)));
                    Move(clear, left + Px(22f), dividerY + Px(20f));
                    clear.Show();
                    focusables.Add(clear);
                }
                else clear.Hide();
                if (s.Problems.Count > 0) { hint.Place(right, dividerY + Px(54f), w - Px(300f)); hint.Show(); }
                else hint.Hide();
                bottom = dividerY + Px(92f);
            }
            else
            {
                divider.Hide(); clear.Hide(); hint.Hide();
                bottom += Px(24f);
            }
            Basics.Frame(sheet, left, top, w, bottom - top);
            StartLater();
            if (focus == None) return null;
            if (focus == FirstRow) return focusables.OfType<NotifyRow>().FirstOrDefault() ?? focusables.FirstOrDefault();
            return focus >= 0 && focusables.Count > 0 ? focusables[Math.Min(focus, focusables.Count - 1)] : null;
        }

        /// <summary>A pool row at [y] of the list, shown and in the focus order (before „Alle löschen“).</summary>
        void Place(NotifyRow r, float y)
        {
            r.Position2D = new Position2D((int)(Px(22f) - r.Pad), (int)(y - r.Pad));
            r.Show();
            int at = clear != null && clear.Visibility ? focusables.IndexOf(clear) : -1;
            if (at < 0) focusables.Add(r); else focusables.Insert(at, r);
        }

        void StartLater()
        {
            if (waiting.Count == 0) { later?.Stop(); return; }
            if (later == null)
            {
                later = new Timer(40);
                later.Tick += Ui.Tick("notify rows", () => HasBody() && MakeLater() && waiting.Count > 0);
            }
            if (!later.IsRunning()) later.Start();
        }

        /// <summary>The next waiting row: made, placed and bound; false when none waited.</summary>
        bool MakeLater()
        {
            if (waiting.Count == 0) return false;
            var (y, bind) = waiting.Dequeue();
            var r = NewRow();
            Place(r, y);
            bind(r);
            Fade(null);
            return true;
        }

        /// <summary>A problem's sign (Android's iconOf): the music's note for a music login, the library's, the home's, a console's, else ⓘ.</summary>
        static string IconOf(ServiceProblem p)
        {
            if (p.Library) return "icon_video_library.png";
            if (p.Area == T("nav.home")) return "icon_home.png";
            if (p.Area == T("nav.music")) return "icon_music_note.png";
            if (p.Area == T("nav.play")) return "icon_sports_esports.png";
            return "icon_info.png";
        }

        /// <summary>
        /// The focused row in view: the list scrolls so it shows whole (with its rim's room), a section's first with its
        /// heading where both fit („Dienste“ above the first; Android d24b38f).
        /// </summary>
        void Reveal(FocusItem v)
        {
            if (clip == null || !clip.Visibility) return;
            float top = v.PositionY + v.Pad, bottom = top + v.ViewH - 2 * v.Pad, pad = v.Pad;
            if (v is NotifyRow nr && headTops.TryGetValue(nr, out float head) && bottom - head <= listH) top = head + pad;
            float to;
            if (top - pad < scroll) to = top - pad;
            else if (bottom + pad > scroll + listH) to = bottom + pad - listH;
            else return;
            ScrollTo(Math.Max(0f, to), true);
        }

        void ScrollTo(float y, bool animate)
        {
            if (content == null || y == scroll) return;
            scroll = y;
            if (scrollAnim != null) { scrollAnim.Stop(); scrollAnim.Clear(); }
            if (!animate) { content.PositionY = -y; Fade(null); return; }
            if (scrollAnim == null) scrollAnim = new Animation((int)ScrollMs);
            scrollAnim.AnimateTo(content, "PositionY", -y, Basics.EaseOut);
            Fade(scrollAnim);
            scrollAnim.Play();
        }

        /// <summary>The scroll fade on the list (<see cref="EdgeFade"/>, every design's one fade): its rows and headings cut by an edge.</summary>
        void Fade(Animation a)
        {
            if (content == null || clip == null || !clip.Visibility) return;
            Basics.FadeChildren(content, scroll, scroll + listH, scroll > 0f, a);
        }

        // ---- the focus stays inside -----------------------------------------------------------------------------------

        /// <summary>
        /// Up and Down along the list (the filter, the rows, „Alle löschen“), Left and Right between the filter's two; the
        /// focus never leaves the list (an edge keeps it where it is).
        /// </summary>
        public IFocusItem Move(IFocusItem focused, FocusDir dir)
        {
            var f = focused as FocusItem;
            int i = focusables.IndexOf(f);
            if (i < 0) return focusables.FirstOrDefault() ?? focused;
            bool filter = f == mine || f == all;
            switch (dir)
            {
                case FocusDir.Left: return f == all && mine.Visibility ? mine : focused;
                case FocusDir.Right: return f == mine && all.Visibility ? all : focused;
                case FocusDir.Down:
                    if (filter) return focusables.FirstOrDefault(x => x != mine && x != all) ?? focused;
                    // Down from the last row made while rows still wait: they come now (the list goes on below).
                    if (waiting.Count > 0 && f is NotifyRow && !(i + 1 < focusables.Count && focusables[i + 1] is NotifyRow))
                    {
                        while (MakeLater()) { }
                        later?.Stop();
                        i = focusables.IndexOf(f);
                    }
                    return i + 1 < focusables.Count ? focusables[i + 1] : focused;
                default:
                    if (filter) return focused;
                    var before = i > 0 ? focusables[i - 1] : null;
                    // Up from the first row reaches the filter shown, not whichever of the two comes last.
                    if (before == all) return mine.Chosen ? (IFocusItem)mine : all;
                    return before ?? focused;
            }
        }

        public bool Owns(IFocusItem item) => item is FocusItem f && focusables.Contains(f);

        /// <summary>The list's room on screen for the empty state: a focus target that draws nothing (the focus stays inside).</summary>
        sealed class EmptyHolder : FocusItem
        {
            public EmptyHolder(Theme th) : base(th) { FairyX = 0.9f; FairyY = 0.1f; FairyScale = 0.4f; }
            public override void SetFocused(bool on) { }
        }
    }
}
