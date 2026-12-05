using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Navigation;
// NUI's View has a nested FocusDirection of its own (its focus manager's): Android's directions by an alias.
using FocusDir = Navi.Core.Navigation.FocusDirection;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// The „Darstellung“ panel (design 05, draft f1; Android's ViewPanel): an opaque panel on the right, inside the margins
    /// under the header, over a light scrim, in two pages. The view page (from „⇅ Sortierung“): Ansicht (the four views),
    /// Grösse (Gross · Mittel · Klein, "7 Poster pro Reihe"), Sortierung (the chosen one with its direction and ✓; again
    /// turns it round) and the row „Filter  Ungesehen, 4K ⌄“. The filter page (from „Filter“): the row „Ansicht · Poster,
    /// Mittel, Name A–Z ⌃“, Filter (Ungesehen, Favoriten, Angefangen), Bild, Ton und Untertitel (4K, Untertitel
    /// vorhanden), Eingrenzen (Tonsprache, Altersfreigabe „bis 12“, Studio / Sender, Genre, Jahr: each opens a list in the
    /// panel) and „12 von 36 Titeln“ with „Zurücksetzen“. Every choice applies at once (<see cref="IListener"/>); the focus
    /// stays inside (an <see cref="IFocusMover"/>; the list's rows keep it at their ends); Back closes the list, then the
    /// panel. No HDR chip: the library cannot filter by it (F1). Tizen: the lifted look is design.py's shadow, the sheet's
    /// gradient baked once for its size (<see cref="Basics.Diagonal"/>) and a 1 px ring (<see cref="Shapes.Ring"/>); the
    /// list's rows are made when it first opens.
    /// </summary>
    sealed class ViewPanel : FixedLayer, IFocusMover
    {
        public interface IListener
        {
            void OnLook(LibraryLook look);
            void OnSize(LibrarySize size);
            void OnSort(MediaSort sort);
            /// <summary>[name]: one of LibraryView's Filter… ids (Ungesehen, Favoriten, Angefangen, 4K, Untertitel) turned on or off.</summary>
            void OnFilter(string name);
            /// <summary>[id] null: any genre.</summary>
            void OnGenre(string id, string name);
            /// <summary>0: any year.</summary>
            void OnYear(int year);
            /// <summary>A sound language (<see cref="LibraryView.Audio"/>); null: any.</summary>
            void OnAudio(string code);
            /// <summary>Rated for this age or younger; -1: any.</summary>
            void OnAge(int max);
            /// <summary>[id] null: any studio.</summary>
            void OnStudio(string id, string name);
            /// <summary>„Zurücksetzen“: every filter off.</summary>
            void OnReset();
        }

        enum Pick { Audio, Age, Studio, Genre, Year }

        public const int SortSection = 0, FilterSection = 1;
        /// <summary>The room design.py's sheet shadow leaves around the panel (3 × its spot blur + its drop + 4).</summary>
        const int ShadowPad = 96;
        /// <summary>f1: the footer's line (the count and „Zurücksetzen“ centred on it).</summary>
        const float Footer = 804f;
        readonly IListener listener;
        readonly Theme th;
        readonly float pad, iw, panelH;
        readonly FixedLayer main = new FixedLayer(), filters = new FixedLayer(), pick = new FixedLayer();
        readonly BaselineText sub;
        BaselineText filterSub, sizeNote, pickTitle, pickSub, count;
        readonly List<PanelTile> tiles = new List<PanelTile>();
        readonly List<ChoicePill> sizes = new List<ChoicePill>();
        readonly List<PanelRow> sorts = new List<PanelRow>();
        PanelRow filterRow, viewRow, audioRow, ageRow, studioRow, genreRow, yearRow;
        PanelChip unplayed, favorites, resumable, uhd, subtitles;
        ChoicePill reset;
        RecyclingGrid<PanelRow> pickList;
        /// <summary>The parts made so far (<see cref="Grow"/>): the frame and heading with the panel, then a section a step.</summary>
        int stage;
        const int Stages = 6;
        readonly List<IFocusItem> scratch = new List<IFocusItem>();
        LibraryView view = new LibraryView();
        MediaKind kind = MediaKind.Movie;
        bool genrePage;
        /// <summary>The lists' pool, grown a row a step (<see cref="Grow"/>).</summary>
        List<IGrowable> pickPools;
        /// <summary>The list open in the panel and the row it came from; null: a page.</summary>
        Pick? picking;
        PanelRow pickFrom;
        /// <summary>The list's choices: an id (null: any) and its label.</summary>
        List<(string id, string label)> choices = new List<(string, string)>();
        int chosen, req;
        /// <summary>What the library offers for the rows (null: not asked yet); a row without choices is left out.</summary>
        IReadOnlyList<int> years;
        IReadOnlyList<string> ratings;
        IReadOnlyList<Studio> studios;

        public ViewPanel(IStackHost host, IListener listener)
        {
            this.listener = listener;
            th = host.Th;
            float w = th.Px(640f);
            panelH = th.Px(932f);
            pad = th.Px(36f);
            iw = w - 2 * pad;
            // The panel lifts off the page (design: a soft shadow 24 px below it), on the page's own light lifted
            // (#e1e4f1 → #c6cde1 from top left to bottom right) with a 1 px light edge.
            Add(Framed(Basics.NinePatch($"design_sheetshadow_{(int)th.PanelRadius}.9.png", borderOnly: true), -ShadowPad, -ShadowPad,
                w + 2 * ShadowPad, panelH + 2 * ShadowPad));
            // The sheet's gradient and its edge through Shapes.Get: a first run bakes them on a worker, never in a key's frame.
            var sheet = Basics.Placed(new ImageView());
            Add(Framed(sheet, 0, 0, w, panelH));
            int sheetW = (int)w, sheetH = (int)panelH;
            float radius = th.PanelRadius;
            uint top = th.SheetTop, bottom = th.SheetBottom, edgeTint = th.FocusFill;
            Shapes.Get(() => Basics.Diagonal(sheetW, sheetH, radius, top, bottom), u => { if (sheet.HasBody()) sheet.ResourceUrl = u; });
            var edge = Basics.Placed(new ImageView());
            Add(Framed(edge, 0, 0, w, panelH));
            Shapes.Get(() => Shapes.Ring(radius, 1f), u =>
            {
                if (!edge.HasBody()) return;
                var map = new PropertyMap();
                map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.NPatch));
                map.Add(ImageVisualProperty.URL, new PropertyValue(u));
                map.Add(ImageVisualProperty.BorderOnly, new PropertyValue(true));
                edge.Image = map;
                Basics.Tint(edge, edgeTint);
            });
            foreach (var layer in new[] { main, filters, pick })
            {
                layer.Size2D = new Size2D((int)w, (int)panelH);
                Add(layer);
            }
            filters.Hide();
            pick.Hide();
            Hide();

            main.Text(th.Symbol, th.Ink, 700, pad, th.Px(66f), iw, text: T("view.panel"));
            sub = main.Text(th.Caption, th.Muted, 400, pad, th.Px(102f), iw);
        }

        /// <summary>Every section is made (<see cref="Grow"/>).</summary>
        public bool Built => stage >= Stages;

        /// <summary>The panel's sections that are not made yet, at once (its first opening without the steps ahead).</summary>
        public void Complete()
        {
            while (Grow()) { }
        }

        /// <summary>
        /// Makes the next section (Ansicht, Grösse, Sortierung, the filter page's chips, its rows, the lists): false when all
        /// are there. Tizen: built ahead a section per prebuild step (<see cref="OverviewPage.GrowAhead"/>; the whole panel is
        /// some thirty controls and their texts, several hundred ms on the Q60R in one step).
        /// </summary>
        public bool Grow()
        {
            switch (stage)
            {
                case 0: MakeLooks(); break;
                case 1: MakeSizes(); break;
                case 2: MakeSorts(); break;
                case 3: MakeFilterChips(); break;
                case 4: MakeFilterRows(); break;
                case 5: MakePick(); break;
                // The lists' rows, one a step (the first list's OK only binds them).
                case 6: if (pickPools.Count > 0 && pickPools[0].Grow()) return true; break;
                default: return false;
            }
            stage++;
            return true;
        }

        void MakeLooks()
        {
            main.Text(th.Body, th.Ink, 600, pad, th.Px(150f), iw, text: T("view.look"));
            float tw = (iw - 3 * th.Px(12f)) / 4;
            for (int j = 0; j < LibraryView.Looks.Length; j++)
            {
                var l = LibraryView.Looks[j];
                var tile = main.Item(new PanelTile(th, Glyphs.Of(l), OverviewPage.LookName(l)), pad + j * (tw + th.Px(12f)), th.Px(166f), tw, th.Px(92f));
                tile.Ok = () => listener.OnLook(l);
                tiles.Add(tile);
            }
        }

        void MakeSizes()
        {
            main.Text(th.Body, th.Ink, 600, pad, th.Px(306f), iw, text: T("view.size"));
            sizeNote = main.Text(th.Caption, th.Muted, 400, pad + iw, th.Px(306f), iw / 2, align: HorizontalAlignment.End);
            main.Put(new PanelSurface(th.Calm, th.Px(26f)), pad, th.Px(322f), iw, th.Px(52f));
            float sw = iw / 3;
            for (int j = 0; j < LibraryView.Sizes.Length; j++)
            {
                var s = LibraryView.Sizes[j];
                var p = main.Item(new ChoicePill(th, SizeName(s), th.Primary, 0, size: th.Px(22f)), pad + j * sw, th.Px(322f), sw, th.Px(52f));
                p.Ok = () => listener.OnSize(s);
                sizes.Add(p);
            }
        }

        void MakeSorts()
        {
            main.Text(th.Body, th.Ink, 600, pad, th.Px(422f), iw, text: T("view.sort"));
            foreach (MediaSort s in Enum.GetValues(typeof(MediaSort)))
            {
                var sort = s;
                var row = main.Item(new PanelRow(th) { Label = OverviewPage.SortName(s) }, pad, th.Px(438f) + sorts.Count * th.Px(58f), iw, th.Px(50f));
                row.Ok = () => listener.OnSort(sort);
                sorts.Add(row);
            }
            // f1: the row to the filter page under the sorts.
            filterRow = main.Item(new PanelRow(th) { Label = T("view.filter"), Link = "down" }, pad, th.Px(766f), iw, th.Px(52f));
            filterRow.Ok = () => ShowPage(filters, unplayed);
        }

        /// <summary>The filter page's head, its row back to the view page and its chips (f1: Filter at 238, Bild, Ton und Untertitel at 346).</summary>
        void MakeFilterChips()
        {
            filters.Text(th.Symbol, th.Ink, 700, pad, th.Px(66f), iw, text: T("view.panel"));
            filterSub = filters.Text(th.Caption, th.Muted, 400, pad, th.Px(102f), iw);
            viewRow = filters.Item(new PanelRow(th) { Link = "up" }, pad, th.Px(126f), iw, th.Px(48f));
            viewRow.Ok = () => ShowPage(main, tiles[(int)view.Look]);
            filters.Text(th.Body, th.Ink, 600, pad, th.Px(222f), iw, text: T("view.filter"));
            filters.Text(th.Body, th.Ink, 600, pad, th.Px(330f), iw, text: T("filter.av"));
            unplayed = new PanelChip(th) { Label = T("filter.unplayed") };
            favorites = new PanelChip(th) { Label = T("filter.favorites") };
            resumable = new PanelChip(th) { Label = T("filter.resumable") };
            uhd = new PanelChip(th) { Label = T("filter.uhd") };
            subtitles = new PanelChip(th) { Label = T("filter.subtitles") };
            unplayed.Ok = () => listener.OnFilter(LibraryView.FilterUnplayed);
            favorites.Ok = () => listener.OnFilter(LibraryView.FilterFavorites);
            resumable.Ok = () => listener.OnFilter(LibraryView.FilterResumable);
            uhd.Ok = () => listener.OnFilter(LibraryView.FilterUhd);
            subtitles.Ok = () => listener.OnFilter(LibraryView.FilterSubtitles);
            foreach (var c in new[] { unplayed, favorites, resumable }) filters.Item(c, pad, th.Px(238f), th.Px(120f), th.Px(48f));
            foreach (var c in new[] { uhd, subtitles }) filters.Item(c, pad, th.Px(346f), th.Px(120f), th.Px(48f));
        }

        /// <summary>Eingrenzen's rows (from 454, 60 apart) and the footer: the count and „Zurücksetzen“ on one line at 804.</summary>
        void MakeFilterRows()
        {
            filters.Text(th.Body, th.Ink, 600, pad, th.Px(438f), iw, text: T("filter.narrow"));
            PanelRow Row(string label, Pick what)
            {
                var row = filters.Item(new PanelRow(th) { Label = label, Link = "chevron" }, pad, th.Px(454f), iw, th.Px(52f));
                row.Ok = () => ShowPick(what, row);
                return row;
            }
            audioRow = Row(T("filter.audio_title"), Pick.Audio);
            ageRow = Row(T("filter.age_title"), Pick.Age);
            studioRow = Row(T("filter.studio_title"), Pick.Studio);
            genreRow = Row(T("filter.genre_title"), Pick.Genre);
            yearRow = Row(T("filter.year_title"), Pick.Year);
            count = filters.Text(th.BodyLarge, th.Ink, 400, pad, th.Px(Footer) + th.BodyLarge * 0.36f, iw * 0.6f);
            reset = new ChoicePill(th, T("filter.reset"), th.Calm, th.Calm, th.Body);
            float rw = Basics.Measure(reset.Label, th.Body, 600) + th.Px(64f);
            filters.Item(reset, pad + iw - rw, th.Px(Footer) - th.ButtonHeight / 2, rw, th.ButtonHeight);
            reset.Chosen = true;
            reset.Ok = () => listener.OnReset();
        }

        void MakePick()
        {
            // The lists (rows like the sorts', the chosen one with ✓; whole rows down to the panel's padding).
            pickTitle = pick.Text(th.Symbol, th.Ink, 700, pad, th.Px(66f), iw);
            pickSub = pick.Text(th.Caption, th.Muted, 400, pad, th.Px(102f), iw);
            pickList = Basics.BuildingAhead(() => new RecyclingGrid<PanelRow>(1, iw, th.Px(50f), 0f, th.Px(58f), () =>
            {
                var row = new PanelRow(th);
                row.Ok = () => { if (row.Payload is int i) Picked(i); };
                // The list's ends keep the focus inside the panel.
                row.Keys = k => k == "Left" || k == "Right" || k == "Up" && pickList.FocusIndex == 0;
                return row;
            }, (row, i) =>
            {
                row.Payload = i;
                row.Label = i < choices.Count ? choices[i].label : "";
                row.Chosen = i == chosen;
            }), out pickPools);
            int rp = Basics.RimPad(th);
            // Sized now, its rows made a step each after it (Grow), or the rest at once when a list opens first.
            int rows = (int)((panelH - pad - th.Px(140f) - th.Px(50f)) / th.Px(58f)) + 1;
            pick.Put(pickList, pad - rp, th.Px(140f) - rp, iw + 2 * rp, (rows - 1) * th.Px(58f) + th.Px(50f) + 2 * rp);
        }

        static View Framed(View v, float x, float y, float w, float h)
        {
            Basics.Frame(v, x, y, w, h);
            return v;
        }

        static bool Focus(IFocusItem item) => Basics.FocusShown(item);

        /// <summary>
        /// Shows [v] for [k]'s titles ([genrePage]: a genre's own page, no genre filter; [listPage]: Liste, no favourites);
        /// [on] the names of the filters that are on (the view page's „Filter“ row).
        /// </summary>
        public void Bind(LibraryView v, MediaKind k, bool genrePage, bool listPage, LibraryView.Shape shape, IReadOnlyList<string> on)
        {
            Complete();
            if (k != kind) { years = null; ratings = null; studios = null; }
            view = v;
            kind = k;
            this.genrePage = genrePage;
            sub.Set(k == MediaKind.Series ? T("view.applies_series") : T("view.applies_movies"));
            filterSub.Set(sub.Shown);
            for (int j = 0; j < tiles.Count; j++) tiles[j].Chosen = j == (int)v.Look;
            for (int j = 0; j < sizes.Count; j++) sizes[j].Chosen = j == (int)v.Size;
            sizeNote.Set(v.Look == LibraryLook.List ? T("view.rows", shape.WholeRows)
                : v.Look == LibraryLook.Wide ? T("view.per_row_cards", shape.Columns)
                : T("view.per_row_posters", shape.Columns));
            for (int j = 0; j < sorts.Count; j++)
            {
                sorts[j].Chosen = j == (int)v.Sort;
                sorts[j].Value = sorts[j].Chosen ? OverviewPage.SortWay(v.Sort, v.Reversed) : "";
            }
            filterRow.Value = on.Count == 0 ? T("filter.none") : string.Join(", ", on);
            var sort = v.Sort == MediaSort.Name ? OverviewPage.SortName(v.Sort) + " " + OverviewPage.SortWay(v.Sort, v.Reversed)
                : OverviewPage.SortName(v.Sort) + (v.Reversed ? " (" + OverviewPage.SortWay(v.Sort, true) + ")" : "");
            viewRow.Label = T("path", T("view.look"), string.Join(", ", OverviewPage.LookName(v.Look), SizeName(v.Size), sort));
            unplayed.On = v.Unplayed;
            favorites.On = v.Favorites;
            resumable.On = v.Resumable;
            uhd.On = v.Uhd;
            subtitles.On = v.Subtitles;
            if (listPage) favorites.Hide(); else favorites.Show();
            audioRow.Value = v.AudioLanguage == null ? T("filter.any") : LanguageName(v.AudioLanguage);
            ageRow.Value = v.AgeMax < 0 ? T("filter.any") : AgeName(v.AgeMax);
            studioRow.Label = k == MediaKind.Series ? T("filter.network_title") : T("filter.studio_title");
            studioRow.Value = v.StudioId == null ? T("filter.any") : v.StudioName;
            genreRow.Value = v.GenreId == null ? T("filter.any") : v.GenreName;
            yearRow.Value = v.Year > 0 ? v.Year.ToString(CultureInfo.InvariantCulture) : T("filter.any");
            LayoutChips();
            LayoutRows();
            // The rows the library has choices for (asked once per kind; cached by the repository besides).
            if (years == null) MediaRepo.Years(k, ys => { if (kind == k && HasBody()) { years = ys ?? new int[0]; LayoutRows(); } });
            if (ratings == null) MediaRepo.AgeRatings(k, rs => { if (kind == k && HasBody()) { ratings = rs ?? new string[0]; LayoutRows(); } });
            if (studios == null) MediaRepo.Studios(k, ss => { if (kind == k && HasBody()) { studios = ss ?? new Studio[0]; LayoutRows(); } });
        }

        /// <summary>„12 von 36 Titeln“ ([all] the titles without the filters; filters on), else „36 Titel“.</summary>
        public void Counts(int shown, int all, bool filtered)
        {
            if (count == null) return;
            count.Set(filtered && all > 0 ? T("overview.n_of_m", shown, all)
                : shown == 1 ? T("overview.title_one") : T("overview.titles", shown));
        }

        /// <summary>The chips one after the other from the left, 12 apart (f1: row 1 at 238, row 2 at 346).</summary>
        void LayoutChips()
        {
            foreach (var (row, y) in new[] { (new[] { unplayed, favorites, resumable }, 238f), (new[] { uhd, subtitles }, 346f) })
            {
                float x = pad;
                foreach (var c in row)
                {
                    if (!c.Visibility) continue;
                    float w = c.WidthFor();
                    filters.Resize(c, w);
                    filters.Move(c, x, th.Px(y));
                    x += w + th.Px(12f);
                }
            }
        }

        /// <summary>Eingrenzen's rows from 454, 60 apart: those the library has choices for (or that are set).</summary>
        void LayoutRows()
        {
            var shown = new[]
            {
                (audioRow, true),
                (ageRow, ratings == null || LibraryView.Ages(ratings).Count > 0 || view.AgeMax >= 0),
                (studioRow, studios == null || studios.Count > 0 || view.StudioId != null),
                (genreRow, !genrePage),
                (yearRow, years == null || years.Count > 0 || view.Year > 0),
            };
            float y = th.Px(454f);
            foreach (var (row, on) in shown)
            {
                if (!on) { row.Hide(); continue; }
                row.Show();
                filters.Move(row, pad, y);
                y += th.Px(60f);
            }
        }

        /// <summary>Puts the focus on the chosen sort (<see cref="SortSection"/>, the view page) or the first filter (<see cref="FilterSection"/>, the filter page).</summary>
        public void FocusAt(int section)
        {
            ClosePick();
            if (section == SortSection) ShowPage(main, sorts[(int)view.Sort]); else ShowPage(filters, unplayed);
        }

        void ShowPage(FixedLayer page, IFocusItem focus)
        {
            if (page == main) { main.Show(); filters.Hide(); } else { filters.Show(); main.Hide(); }
            Focus(focus);
        }

        /// <summary>Back: the list closes (true), else nothing here (false: the page closes the panel).</summary>
        public bool Back()
        {
            if (picking == null) return false;
            var from = pickFrom;
            ClosePick();
            Focus(from);
            return true;
        }

        /// <summary>The panel closes: its list too.</summary>
        public void Close() => ClosePick();

        void ClosePick()
        {
            if (picking == null) return;
            picking = null;
            req++;
            pick.Hide();
            filters.Show();
        }

        /// <summary>Opens [what]'s list from [row]; the chosen choice takes the focus.</summary>
        void ShowPick(Pick what, PanelRow row)
        {
            picking = what;
            pickFrom = row;
            pickTitle.Set(row.Label);
            pickSub.Set(sub.Shown);
            int r = ++req;
            void Show(List<(string id, string label)> list, string current)
            {
                if (r != req || !HasBody()) return;
                choices = new List<(string, string)> { (null, T("filter.any")) };
                choices.AddRange(list);
                int i = current == null ? -1 : list.FindIndex(x => x.id == current);
                chosen = i < 0 ? 0 : 1 + i;
                filters.Hide();
                pick.Show();
                pickList.SetCount(choices.Count, keepFocus: false);
                pickList.Rebind();
                pickList.FocusCurrent(chosen);
            }
            switch (what)
            {
                case Pick.Audio:
                    Show(LibraryView.Audio.Select(c => (c, LanguageName(c))).ToList(), view.AudioLanguage);
                    break;
                case Pick.Age:
                    MediaRepo.AgeRatings(kind, rs => Show(LibraryView.Ages(rs ?? new string[0])
                        .Select(a => (a.ToString(CultureInfo.InvariantCulture), AgeName(a))).ToList(),
                        view.AgeMax >= 0 ? view.AgeMax.ToString(CultureInfo.InvariantCulture) : null));
                    break;
                case Pick.Studio:
                    MediaRepo.Studios(kind, ss => Show((ss ?? new Studio[0]).Select(x => (x.Id, x.Name)).ToList(), view.StudioId));
                    break;
                case Pick.Genre:
                    MediaRepo.Genres(kind, list => Show((list ?? new Genre[0]).Select(g => (g.Id, g.Name)).ToList(), view.GenreId));
                    break;
                default:
                    MediaRepo.Years(kind, ys => Show((ys ?? new int[0]).Select(y => { var s = y.ToString(CultureInfo.InvariantCulture); return (s, s); }).ToList(),
                        view.Year > 0 ? view.Year.ToString(CultureInfo.InvariantCulture) : null));
                    break;
            }
        }

        void Picked(int i)
        {
            var what = picking;
            if (what == null || i < 0 || i >= choices.Count) return;
            var (id, label) = choices[i];
            int n = id != null && int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : -1;
            switch (what.Value)
            {
                case Pick.Audio: listener.OnAudio(id); break;
                case Pick.Age: listener.OnAge(n); break;
                case Pick.Studio: listener.OnStudio(id, label); break;
                case Pick.Genre: listener.OnGenre(id, label); break;
                default: listener.OnYear(Math.Max(0, n)); break;
            }
            Back();
        }

        // ---- the focus stays inside (Android's focusSearch: the panel's own items, else where it is) ---------------------

        public IFocusItem Move(IFocusItem focused, FocusDir dir)
        {
            if (!Owns(focused)) return null;
            scratch.Clear();
            Collect(pick.Visibility ? pick : filters.Visibility ? filters : main, scratch);
            return FocusFinder.Find(focused, dir, scratch, Screen.RectOf) ?? focused;
        }

        public bool Owns(IFocusItem item)
        {
            for (var v = item?.View; v != null; v = v.GetParent() as View) if (v == this) return true;
            return false;
        }

        static void Collect(View v, List<IFocusItem> into)
        {
            for (uint i = 0; i < v.ChildCount; i++)
            {
                var c = v.GetChildAt(i);
                if (!c.Visibility) continue;
                if (c is FocusItem item) { if (item.CanFocus) into.Add(item); continue; }
                if (c.ChildCount > 0) Collect(c, into);
            }
        }

        public static string SizeName(LibrarySize s) =>
            s == LibrarySize.Large ? T("view.size_large") : s == LibrarySize.Medium ? T("view.size_medium") : T("view.size_small");

        /// <summary>„Deutsch“ for "ger" (the TV's language).</summary>
        public static string LanguageName(string code) => Core.Player.Langs.Name(code, Core.I18n.Language) ?? code;

        /// <summary>„bis 12“; 0: „ohne Altersgrenze“.</summary>
        public static string AgeName(int age) => age == 0 ? T("filter.age_zero") : T("filter.age_upto", age);
    }

    /// <summary>A view's tile in the „Darstellung“ panel (design 05, Android's PanelTile): its icon (30 px) over its name, light when chosen.</summary>
    sealed class PanelTile : FocusItem
    {
        readonly ImageView fill, icon;
        readonly BaselineText regular, bold;
        bool chosen;

        public PanelTile(Theme th, int icon, string label) : base(th)
        {
            Radius = th.RowRadius;
            Name = label;
            FairyX = 0.9f; FairyY = 0.05f; FairyScale = 0.36f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            this.icon = AddOver(Glyphs.Picture(icon, (int)th.Px(30f), th.Ink));
            regular = AddOver(new BaselineText(th.Caption, th.Ink, 400, HorizontalAlignment.Center));
            bold = AddOver(new BaselineText(th.Caption, th.Ink, 600, HorizontalAlignment.Center));
            regular.Set(label);
            bold.Set(label);
            Restyle();
        }

        public bool Chosen
        {
            get => chosen;
            set { if (value == chosen) return; chosen = value; Restyle(); }
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            float size = Th.Px(30f);
            Glyphs.Place(icon, BoxX + BoxW / 2 - size / 2, BoxY + Th.Px(14.5f));
            regular.Place(BoxX + BoxW / 2, BoxY + Th.Px(73f), BoxW);
            bold.Place(BoxX + BoxW / 2, BoxY + Th.Px(73f), BoxW);
        }

        void Restyle()
        {
            Basics.Tint(fill, chosen ? Th.Primary : Th.Calm);
            if (chosen) { bold.Show(); regular.Hide(); } else { regular.Show(); bold.Hide(); }
        }
    }

    /// <summary>
    /// A row of the panel's choices (design 05, Android's PanelRow: the sorts; also the genre and year lists): the label
    /// (22 px; bold when chosen or focused), the chosen one with <see cref="Value"/> (muted) and ✓ at its right end; calm,
    /// focused light with the rim.
    /// </summary>
    sealed class PanelRow : FocusItem
    {
        readonly ImageView fill, tick;
        readonly BaselineText regular, bold, valueText;
        readonly float size;
        string label = "", value = "", link;
        bool chosen;
        ImageView linkIcon;
        BaselineText linkValue;

        public PanelRow(Theme th) : base(th)
        {
            Radius = th.RowRadius;
            size = th.Px(22f);
            FairyX = 0.97f; FairyY = 0.05f; FairyScale = 0.36f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, th.RowFill);
            regular = AddOver(new BaselineText(size, th.Ink, 400));
            bold = AddOver(new BaselineText(size, th.Ink, 600));
            valueText = AddOver(new BaselineText(size, th.Muted, 400, HorizontalAlignment.End));
            tick = AddOver(Glyphs.Picture(Glyphs.Check, (int)th.Px(26f), th.Ink));
            Arrange();
        }

        public string Label
        {
            get => label;
            set { value = value ?? ""; if (value == label) return; label = value; Name = value; regular.Set(value); bold.Set(value); }
        }

        public string Value
        {
            get => value;
            set { var v = value ?? ""; if (v == this.value) return; this.value = v; valueText.Set(v); Arrange(); }
        }

        public bool Chosen
        {
            get => chosen;
            set { if (value == chosen) return; chosen = value; Arrange(); }
        }

        /// <summary>
        /// A row that leads somewhere (F1's „Tonsprache  Deutsch ›“, „Ansicht · Poster … ⌃“): this line icon at the right
        /// ("chevron", "up", "down") and the <see cref="Value"/> bold in ink before it; null = a choice row.
        /// </summary>
        public string Link
        {
            get => link;
            set
            {
                if (value == link) return;
                link = value;
                if (link != null && linkIcon == null)
                {
                    linkIcon = AddOver(LineIcons.Picture(link, LineIcons.Pill, Th.Ink));
                    linkValue = AddOver(new BaselineText(size, Th.Ink, 600, HorizontalAlignment.End));
                }
                else if (link != null) LineIcons.Set(linkIcon, link, LineIcons.Pill);
                Arrange();
            }
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Arrange();
        }

        void Arrange()
        {
            if (BoxW <= 0) return;
            float cy = BoxY + BoxH / 2, base_ = cy + size * 0.36f, right = BoxX + BoxW - Th.Px(22f);
            if (link != null)
            {
                tick.Hide();
                valueText.Hide();
                LineIcons.Centre(linkIcon, LineIcons.Pill, right - Th.Px(10f), cy);
                linkIcon.Show();
                right -= Th.Px(20f + 12f);
                if (value.Length > 0)
                {
                    var v = Basics.Fit(value, size, 600, (BoxW - Th.Px(44f)) * 0.55f);
                    float vw = Basics.Measure(v, size, 600);
                    linkValue.Set(v);
                    linkValue.Place(right, base_, vw + Th.Px(4f));
                    linkValue.Show();
                    right -= vw + Th.Px(16f);
                }
                else linkValue.Hide();
            }
            else if (chosen)
            {
                Glyphs.Place(tick, BoxX + BoxW - Th.Px(22f + 26f), cy - Th.Px(13f));
                tick.Show();
                right -= Th.Px(26f + 14f);
                if (value.Length > 0)
                {
                    float vw = Basics.Measure(value, size);
                    valueText.Place(right, base_, vw + Th.Px(4f));
                    valueText.Show();
                    right -= vw + Th.Px(16f);
                }
                else valueText.Hide();
            }
            else { tick.Hide(); valueText.Hide(); }
            if (link == null) { linkIcon?.Hide(); linkValue?.Hide(); }
            float x = BoxX + Th.Px(22f);
            regular.Place(x, base_, right - x);
            bold.Place(x, base_, right - x);
            Restyle();
        }

        protected override void OnFocus(bool on)
        {
            Basics.Tint(fill, on ? Th.FocusFill : Th.RowFill);
            Restyle();
        }

        void Restyle()
        {
            if (chosen || Focused) { bold.Show(); regular.Hide(); } else { regular.Show(); bold.Hide(); }
        }
    }

    /// <summary>
    /// A filter chip of the panel (design 05, Android's Chip; the name Chip is the legacy Controls.cs's until P30):
    /// „Ungesehen“ (light with ✓ when <see cref="On"/>, else calm). The choices that open a list are rows since F1
    /// (<see cref="PanelRow.Link"/>).
    /// </summary>
    sealed class PanelChip : FocusItem
    {
        readonly ImageView fill, tick;
        readonly BaselineText regular, bold;
        string label = "";
        bool on;
        float fillRadius = -1;

        public PanelChip(Theme th) : base(th, seam: true)
        {
            FairyX = 0.9f; FairyY = 0f; FairyScale = 0.34f;
            fill = AddOver(Basics.Placed(new ImageView()));
            tick = AddOver(Glyphs.Picture(Glyphs.Check, (int)th.Px(20f), th.Ink));
            regular = AddOver(new BaselineText(th.Caption, th.Ink, 400));
            bold = AddOver(new BaselineText(th.Caption, th.Ink, 600));
            Restyle();
        }

        public string Label
        {
            get => label;
            set
            {
                value = value ?? "";
                if (value == label) return;
                label = value;
                Name = value;
                regular.Set(value);
                bold.Set(value);
                Arrange();
            }
        }

        public bool On
        {
            get => on;
            set { if (value == on) return; on = value; Restyle(); }
        }

        /// <summary>The chip's width (design: 20 in, ✓ 20 + 8 when on, the text, 20 out).</summary>
        public float WidthFor() => Th.Px(40f) + (on ? Th.Px(28f) : 0f) + Basics.Measure(label, Th.Caption, on ? 600 : 400);

        protected override void Sized()
        {
            Radius = BoxH / 2;
            if (Radius != fillRadius) { fillRadius = Radius; Basics.SetNinePatch(fill, Basics.Fill(Radius)); }
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Arrange();
        }

        void Arrange()
        {
            if (BoxW <= 0) return;
            float cy = BoxY + BoxH / 2, base_ = cy + Th.Caption * 0.36f, x = BoxX + Th.Px(20f);
            Glyphs.Place(tick, x, cy - Th.Px(10f));
            if (on) x += Th.Px(28f);
            regular.Place(x, base_, BoxX + BoxW - x);
            bold.Place(x, base_, BoxX + BoxW - x);
        }

        protected override void OnFocus(bool focused) { if (SolidFocus) Restyle(); }

        void Restyle()
        {
            // Fokus: the solid focus fill under a dark label.
            Basics.Tint(fill, Focused && SolidFocus ? 0u : on ? Th.Primary : Th.Calm);
            SolidInk(Th.Ink, tick, regular, bold);
            if (on) { tick.Show(); bold.Show(); regular.Hide(); } else { tick.Hide(); regular.Show(); bold.Hide(); }
            Arrange();
        }
    }
}
