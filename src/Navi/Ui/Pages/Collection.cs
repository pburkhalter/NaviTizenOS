using System;
using System.Collections.Generic;
using System.Globalization;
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
     * Collections (owner 2026-11-29, E5, drafts e5-sammlung and e5-teil-der-sammlung; Android's Collection.kt): a film's
     * pill „Teil der Sammlung „Die Orion-Reihe“ · Film 2 von 3 ›“ and the collection's page with its films in order.
     */

    /// <summary>The film's collection as a control (e5): the stack icon, the label, ›; the light seam when focused.</summary>
    sealed class CollectionPill : FocusItem
    {
        readonly ImageView fill, icon, chevron;
        readonly BaselineText text;
        string label = "";

        public CollectionPill(Theme th) : base(th, seam: true)
        {
            FairyX = 0.95f; FairyY = 0f; FairyScale = 0.4f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(th.ButtonHeight / 2)));
            Basics.Tint(fill, th.Surface);
            icon = AddOver(LineIcons.Picture("stack", LineIcons.Sheet, th.Ink));
            chevron = AddOver(LineIcons.Picture("chevron", LineIcons.Pill, th.Ink));
            text = AddOver(new BaselineText(th.Body, th.Ink, 600));
        }

        public void Bind(string s)
        {
            label = s ?? "";
            Name = label;
            text.Set(label);
            Arrange();
        }

        /// <summary>The shape's width: the icon, the whole label, the ›.</summary>
        public float WidthFor() => Th.ButtonHeight + Basics.Measure(label, Th.Body, 600) + Th.Px(30f + 34f);

        protected override void Sized()
        {
            Radius = BoxH / 2;
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Arrange();
        }

        void Arrange()
        {
            if (BoxW <= 0) return;
            float cy = BoxY + BoxH / 2;
            LineIcons.Centre(icon, LineIcons.Sheet, BoxX + Th.ButtonHeight / 2, cy);
            LineIcons.Centre(chevron, LineIcons.Pill, BoxX + BoxW - Th.Px(30f), cy);
            float x = BoxX + Th.ButtonHeight - Th.Px(4f);
            text.Place(x, cy + Th.Body * 0.36f, BoxX + BoxW - Th.Px(48f) - x);
        }

        /// <summary>Fokus: the solid focus fill under a dark label (Klar: the light seam, nothing changes here).</summary>
        protected override void OnFocus(bool on)
        {
            if (!SolidFocus) return;
            Basics.Tint(fill, on ? 0u : Th.Surface);
            SolidInk(Th.Ink, icon, chevron, text);
        }
    }

    /// <summary>
    /// A collection (e5-sammlung): „Sammlung“, „Filme · Sammlungen“, its name, „3 Filme · 2021–2025 · 6 Std. 48 Min. · 1
    /// gesehen, 1 angefangen“, its overview, the bar (▷ „Weiterschauen: Teil 2 · noch 38 Min.“ / „Abspielen: Teil 3“ /
    /// „Erneut abspielen“ · „Von vorne: Teil 1“ · Merken · „Alle als gesehen markieren“), then „In Reihenfolge“: „1 ·
    /// Orion“, „2021 · gesehen“, „2023 · noch 38 Min.“, „2025 · neu“.
    /// </summary>
    sealed class CollectionPage : StackPage
    {
        readonly BackButton backItem;
        readonly BaselineText heroTitle, heroMeta, heroText;
        readonly ActionBar bar;
        readonly RecyclingRow<MediaCard> cards;
        IReadOnlyList<MediaItem> films = new MediaItem[0];
        string id = "";
        MediaItem self;
        int req;
        string itemArt;
        int askedChanges;

        public static void Open(IStackHost host, string id, string name)
        {
            var p = host.Page(() => new CollectionPage(host));
            p.Bind(id, name);
            host.Push(p);
        }

        public CollectionPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            Heading(T("collection.title"), T("path", T("watch.tab.movies"), T("collection.plural")), subBase: 215f);
            heroTitle = Text(Th.Hero, Th.Ink, 700, M, Px(347f), ContentW);
            heroMeta = Text(Th.BodyLarge, Th.Muted, 400, M, Px(391f), ContentW);
            heroText = Text(Th.BodyLarge, Th.Ink, 400, M, Px(443f), ContentW);
            bar = new ActionBar(this, Th, M, Px(490f));
            bar.Prepare(4, 0);
            Text(Th.Section, Th.Ink, 700, M, Px(707f), ContentW, text: T("collection.in_order"));
            // The cards' titles carry their place: „1 · Orion“.
            cards = WatchPages.MediaRow(this, this, () => films, c => { if (c.Payload is MediaItem it) WatchPages.OpenItem(Host, it); },
                barRoom: true, line: PartLine, name: i => (IndexOf(i) + 1).ToString(CultureInfo.InvariantCulture) + " · " + i.Title,
                options: c => { if (c.Payload is MediaItem it) WatchPages.Options(Host, c, it, WatchPages.Context.None, Load); },
                keys: k => k == "Up" && bar.Focus());
            bar.Down = () => cards.Count > 0 && cards.FocusCurrent();
        }

        public override string Art => itemArt;

        public override IFocusItem DefaultFocus() => (IFocusItem)bar.First ?? backItem;

        public override void OnShown()
        {
            if (id.Length > 0 && askedChanges != MediaRepo.Changes) Load();
        }

        public override void LibraryChanged() => OnShown();

        public void Bind(string collectionId, string name)
        {
            id = collectionId ?? "";
            self = null;
            heroTitle.Set(name ?? "");
            heroMeta.Set("");
            heroText.Set("");
            films = new MediaItem[0];
            cards.SetCount(0, keepFocus: false);
            bar.Reset();
            Actions();
            Load();
        }

        int IndexOf(MediaItem i)
        {
            for (int k = 0; k < films.Count; k++) if (films[k].Id == i.Id) return k;
            return -1;
        }

        void Load()
        {
            req++;
            int r = req;
            askedChanges = MediaRepo.Changes;
            MediaRepo.Collection(id, list =>
            {
                if (r != req || list == null || !HasBody()) return;
                films = list;
                cards.SetCount(list.Count);
                cards.Rebind();
                Facts();
                Actions();
                var art = list.FirstOrDefault(i => WatchPages.Started(i))?.Image(ImageKind.Backdrop, 1280) ?? list.FirstOrDefault()?.Image(ImageKind.Backdrop, 1280);
                itemArt = ClearKit.ArtOf(Th, art);
                Host.ArtChanged(this);
            });
            // The collection's own facts (its overview, whether it is on the list), when the library knows it as an item.
            MediaRepo.Details(id, d =>
            {
                if (r != req || d == null || !HasBody()) return;
                self = d.Item;
                heroTitle.Set(d.Item.Title);
                heroText.Set(d.Item.Overview ?? "");
                Actions();
            });
        }

        static bool Begun(MediaItem i) => WatchPages.Started(i) && !i.Played;

        /// <summary>„3 Filme · 2021–2025 · 6 Std. 48 Min. · 1 gesehen, 1 angefangen“.</summary>
        void Facts()
        {
            var years = films.Select(f => f.Year).Where(y => y > 0).ToList();
            var span = years.Count == 0 ? "" : years.Min() == years.Max() ? years.Min().ToString(CultureInfo.InvariantCulture)
                : years.Min().ToString(CultureInfo.InvariantCulture) + "–" + years.Max().ToString(CultureInfo.InvariantCulture);
            int seen = films.Count(f => f.Played), started = films.Count(Begun);
            var state = string.Join(", ", new[] { seen > 0 ? T("collection.seen", seen) : null, started > 0 ? T("collection.started", started) : null }
                .Where(x => x != null));
            heroMeta.Set(MediaText.Join(films.Count == 1 ? T("collection.film_one") : T("collection.films", films.Count), span,
                MediaText.Runtime(films.Sum(f => f.RuntimeMinutes)), state));
        }

        /// <summary>The bar: the film to continue, else the first not watched, else again from the first; the whole collection's marks.</summary>
        void Actions()
        {
            int started = -1, next = -1;
            for (int k = 0; k < films.Count; k++)
            {
                if (started < 0 && Begun(films[k])) started = k;
                if (next < 0 && !films[k].Played) next = k;
            }
            var label = started >= 0 ? MediaText.Join(T("collection.resume", started + 1), MediaText.Left(films[started]))
                : next >= 0 ? T("collection.play", next + 1)
                : films.Count > 0 ? T("action.replay")
                : T("action.play");
            bool all = films.Count > 0 && films.All(f => f.Played);
            bool saved = self?.Favorite == true;
            bar.Set(new[]
            {
                new ActionBar.Action("play", label, () =>
                {
                    if (started >= 0) Act.PlayMedia(films[started].Id, bar.First, Playback.PlayerScreen.Resume);
                    else if (next >= 0) Act.PlayMedia(films[next].Id, bar.First, Playback.PlayerScreen.Resume);
                    else if (films.Count > 0) Act.PlayMedia(films[0].Id, bar.First, 0);
                }, primary: true),
                new ActionBar.Action("start", T("collection.from_start"), () => { if (films.Count > 0) Act.PlayMedia(films[0].Id, bar.First, 0); }),
                new ActionBar.Action("bookmark", saved ? T("action.unsave") : T("action.save"),
                    () => MediaRepo.SetFavorite(id, !saved, ok => { if (ok) { if (HasBody()) Load(); } else Act.Say(T("action.failed"), 4); }), on: saved),
                new ActionBar.Action("check", all ? T("collection.unmark_all") : T("collection.mark_all"), () => MarkAll(!all), on: all),
            }, new ActionBar.Action[0]);
        }

        /// <summary>Every film of the collection watched or not (one call each: a collection's own mark may not reach its films).</summary>
        void MarkAll(bool played)
        {
            var list = films.ToList();
            int left = list.Count;
            bool failed = false;
            foreach (var f in list)
                MediaRepo.SetPlayed(f.Id, played, ok =>
                {
                    if (!ok) failed = true;
                    if (--left > 0) return;
                    if (failed) Act.Say(T("action.failed"), 4);
                    if (HasBody()) Load();
                });
        }

        /// <summary>A film's line in the row: „2021 · gesehen“, „2023 · noch 38 Min.“, „2025 · neu“.</summary>
        static string PartLine(MediaItem i) => MediaText.Join(i.Year > 0 ? i.Year.ToString(CultureInfo.InvariantCulture) : "",
            i.Played ? T("media.watched") : Begun(i) ? MediaText.Left(i) : T("media.new"));
    }
}
