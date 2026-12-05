using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using static Navi.Text;
using Console = Navi.Core.Content.Console;

namespace Navi.Focus
{
    /// <summary>
    /// Ansehen's Live-TV in Fokus (Android's FocusLivePage, FocusWatchSections.kt; mockup `live_tv.png`, path „Home ·
    /// Live-TV“): the programme guide over the page's width under the header, Klar's guide (<see cref="Navi.Pages.LiveSection"/>:
    /// one view group, redrawn only on scroll, data or the minute) in Fokus's tokens; it runs only while the view shows.
    /// Tizen without a live TV plugin: the live sources (the TV box on an input) as pills; OK switches the TV there like a
    /// console (Samsung's Anynet+/HDMI-CEC wakes the box).
    /// </summary>
    sealed class FocusLivePage : StackPage
    {
        const int MaxSources = 4;
        const float GuideTop = 126f;
        readonly Navi.Pages.LiveSection live;
        readonly List<FButton> sources = new List<FButton>();
        readonly BaselineText hint;

        public FocusLivePage(IStackHost host) : base(host)
        {
            int w = (int)(Th.CanvasW * Th.Scale), h = (int)(Px(Basics.ContentBottom) - Px(GuideTop));
            live = Put(new Navi.Pages.LiveSection(this, w, h), 0, Px(GuideTop), w, h);
            for (int i = 0; i < MaxSources; i++)
            {
                var b = Item(new FButton(Th, "", "tv"), M, Px(200f), Px(200f), Px(64f));
                b.Ok = () => { if (b.Payload is Console c) Navi.Pages.PlayPages.StartConsole(Host, c); };
                b.Hide();
                sources.Add(b);
            }
            hint = Text(Px(24f), Th.Muted, 300, M, Px(320f), ContentW * 0.6f, maxLines: 2, text: T("watch.live.source_hint"));
            hint.Hide();
        }

        static bool Guided => LiveTvRepo.Plugin() != null;

        public override string Crumb => Nav.Get(FocusWatchScreen.Live)?.Title();

        public override IFocusItem DefaultFocus() => Guided ? live.Guide : (IFocusItem)sources.FirstOrDefault(s => s.Visibility) ?? Act.Kit.SectionPart();

        public override void OnShown()
        {
            bool guided = Guided;
            live.Show(guided);
            if (guided) { HideSources(); live.Start(); return; }
            live.Stop();
            var list = GamesRepo.LiveSources();
            float x = M, bh = Px(64f);
            for (int i = 0; i < sources.Count; i++)
            {
                var b = sources[i];
                var c = i < list.Count ? list[i] : null;
                b.Payload = c;
                if (c == null) { b.Hide(); continue; }
                b.Label = c.Name;
                float w = b.WantedWidth(bh);
                Move(b, x, Px(200f));
                Resize(b, w);
                b.Show();
                x += w + Px(16f);
            }
            hint.Show(list.Count > 0);
            if (Unchosen()) RequestFocus(DefaultFocus());
        }

        void HideSources()
        {
            foreach (var b in sources) b.Hide();
            hint.Hide();
        }

        public override void OnHidden() => live.Stop();

        /// <summary>Tizen, built ahead: the lineup and the hours without the minute tick.</summary>
        public override bool GrowAhead()
        {
            if (prefetched || !Guided) return false;
            prefetched = true;
            live.Prefetch();
            return true;
        }

        bool prefetched;
    }

    /// <summary>
    /// Ansehen's Anfragen in Fokus (Android's FocusRequestsPage; mockups `anfragen_entdecken`, `anfragen_meine`, path „Home
    /// · Anfragen“): the tabs Entdecken · Meine Anfragen as text tabs under the header, the section's content from Klar's
    /// <see cref="Navi.Pages.RequestsSection"/> (the service's titles, the request and problem sheets) in Fokus's tokens; the
    /// colour field follows the focused title.
    /// </summary>
    sealed class FocusRequestsPage : StackPage
    {
        readonly Navi.Pages.RequestsSection section;
        readonly List<TextTab> tabs = new List<TextTab>();
        string art;

        public FocusRequestsPage(IStackHost host) : base(host)
        {
            section = new Navi.Pages.RequestsSection(this, inlineSearch: false);
            Add(section);
            float x = M - Px(16f);
            var labels = new[] { T("requests.tab.discover"), T("requests.tab.mine") };
            for (int i = 0; i < labels.Length; i++)
            {
                var tab = new TextTab(Th, labels[i]);
                float w = tab.WantedWidth();
                Item(tab, x, Px(136f), w, Px(56f));
                int at = i;
                tab.Ok = () => Choose(at);
                tab.Keys = k => k == "Down" && section.FocusFirst() || k == "Up" && Basics.FocusShown(Act.Kit.SectionPart());
                tabs.Add(tab);
                x += w + Px(12f);
            }
            section.OnUp = () => tabs[Math.Min(section.Tab, tabs.Count - 1)] is TextTab t && RequestFocus(t);
            section.OnTitleFocus = t =>
            {
                var a = ThemeArt.ArtOf(Th, t.Backdrop ?? t.Poster);
                if (a == null || a == art) return;
                art = a;
                Host.ArtChanged(this);
            };
            tabs[0].Chosen = true;
        }

        public override string Crumb => Nav.Get(FocusWatchScreen.Requests)?.Title();

        public override string Art => art;

        void Choose(int i)
        {
            for (int j = 0; j < tabs.Count; j++) tabs[j].Chosen = j == i;
            if (section.Tab == i) return;
            section.ShowTab(i);
            section.Load(force: i == Navi.Pages.RequestsSection.Mine);
        }

        public override IFocusItem DefaultFocus() => section.First() ?? HeaderDown();

        public override IFocusItem HeaderDown() => tabs[Math.Min(section.Tab, tabs.Count - 1)];

        protected override IFocusItem Chooser() => HeaderDown();

        public override void FocusMoved(IFocusItem item) => section.Follow(item);

        public override void OnShown()
        {
            // „Meine Anfragen ›“ elsewhere (a title's page): this tab first.
            int next = Navi.Pages.RequestsSection.NextTab;
            if (next >= 0)
            {
                Navi.Pages.RequestsSection.NextTab = -1;
                for (int j = 0; j < tabs.Count; j++) tabs[j].Chosen = j == next;
                section.ShowTab(next);
            }
            section.Load(force: section.Tab == Navi.Pages.RequestsSection.Mine);
        }

        public override void OnHidden() => section.Rest();

        public override bool GrowAhead() => section.Grow();

        protected override void ReloadPictures()
        {
            base.ReloadPictures();
            section.ReloadPictures();
        }
    }

    /// <summary>
    /// A title only the request service knows, in Fokus (Android's FocusRequestTitlePage, FocusWatchRequests.kt; mockup
    /// `anfragen_titel.png`), the details' layout: the poster at the left with the one action under it, as wide as the
    /// poster („+ Anfragen“, a series with seasons missing „Fehlende Staffeln anfragen“, else „Meine Anfragen ›“); at the
    /// right the title, „Serie · 2023“ with its state's chip, „Noch nicht in der Bibliothek.“ and the overview; „▶ Trailer“
    /// under the action when the service knows one (owner 2026-12-05, Android 67da25a: the display language's, else the
    /// original's or English) and the TV's YouTube app can take it (made with the page, shown when the answer comes; Down and
    /// Up step between the two). Klar's logic: the service's details, the request sheet; asked anew when a request changed
    /// meanwhile.
    /// </summary>
    sealed class FocusRequestTitlePage : StackPage
    {
        const float PosterW = 420f, PosterH = 630f, Col = 720f;
        readonly MediaCard poster;
        readonly FButton action, trailerButton;
        readonly BaselineText title, note, overview;
        readonly MetaLine meta;
        RequestTitle r;
        RequestDetails details;
        Action run;
        /// <summary>The trailer's YouTube video, null: none (no button).</summary>
        string trailer;
        int req, askedChanges = -1;

        public FocusRequestTitlePage(IStackHost host) : base(host)
        {
            poster = Item(new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Px(10f) }, Px(176f), Px(170f), Px(PosterW), Px(PosterH));
            action = Item(new FButton(Th, "", "add", centred: true), Px(176f), Px(840f), Px(PosterW), Px(60f));
            action.Ok = () => run?.Invoke();
            action.Keys = k =>
            {
                if (k == "Down") { if (trailerButton.Visibility) RequestFocus(trailerButton); return true; }
                return k == "Left" || k == "Right";
            };
            trailerButton = Item(new FButton(Th, T("action.trailer"), "play_fill", centred: true), Px(176f), Px(916f), Px(PosterW), Px(60f));
            trailerButton.Ok = () => { if (trailer != null) YouTubeApp.Play(trailer); };
            trailerButton.Keys = k =>
            {
                if (k == "Up") return RequestFocus(action);
                return k == "Down" || k == "Left" || k == "Right";
            };
            trailerButton.Hide();
            title = Text(Px(76f), Th.Ink, 700, Px(Col), Px(228f), Right - Px(Col));
            meta = new MetaLine(this, Th, Px(Col), Px(285f), Right - Px(Col), Px(22f), Th.Muted);
            meta.Prepare(1, 0, 1);
            note = Text(Px(24f), Th.Ink, 500, Px(Col), Px(372f), Right - Px(Col));
            overview = Text(Px(23f), Th.Ink, 300, Px(Col), Px(424f), Px(1000f), maxLines: 5);
        }

        public override string Crumb => r?.Title;

        public override string Art => r == null ? null : ThemeArt.ArtOf(Th, r.Backdrop ?? r.Poster);

        public override IFocusItem DefaultFocus() => action;

        public override void OnShown()
        {
            if (askedChanges != RequestsRepo.Changes && r != null) Load(r);
        }

        public void Bind(RequestTitle t)
        {
            r = t;
            details = null;
            trailer = null;
            if (trailerButton.Focused) RequestFocus(action);
            trailerButton.Hide();
            title.Set(t.Title);
            overview.Set(t.Overview ?? "");
            Facts(t);
            Actions();
            poster.Title = t.Title;
            poster.Image = null;
            poster.LoadPicture(t.Poster, (int)Px(PosterW), (int)Px(PosterH), f => poster.Image = f);
            Host.ArtChanged(this);
            Load(t);
            RequestsRepo.Trailer(t.Kind, t.TmdbId, url =>
            {
                // Only a YouTube video the TV's YouTube app takes: else no button (Android hands any address to a view intent).
                var video = url != null && YouTubeApp.Ready ? WebTrailers.YouTubeId(url) : null;
                if (r?.Key != t.Key || video == null || !HasBody()) return;
                trailer = video;
                trailerButton.Show();
            });
        }

        void Load(RequestTitle t)
        {
            int k = ++req;
            askedChanges = RequestsRepo.Changes;
            RequestsRepo.Details(t.Kind, t.TmdbId, d =>
            {
                if (k != req || d == null || !HasBody()) return;
                details = d;
                r = d.Title;
                title.Set(d.Title.Title);
                if (d.Title.Overview != null) overview.Set(d.Title.Overview);
                Facts(d.Title);
                Actions();
            });
        }

        void Facts(RequestTitle x)
        {
            var chip = Navi.Pages.RequestText.ChipOf(x);
            var parts = new List<MetaLine.Part> { MetaLine.Part.Of(Navi.Pages.RequestText.KindYear(x)) };
            if (!chip.Action) parts.Add(MetaLine.Part.ChipOf(chip.Label, chip.Icon));
            meta.Set(parts);
            note.Set(x.Status == Availability.Available ? "" : T("focus.requests.not_in_library"));
        }

        void Actions()
        {
            var x = r;
            if (x == null) return;
            bool missing = details != null && details.Seasons.Any(s => s.Status == Availability.Unknown);
            if (x.Kind == MediaKind.Series && missing && x.Status != Availability.Unknown) Set(T("requests.action.ask_missing"), "add", Ask);
            else if (x.Status == Availability.Unknown) Set(T("requests.action.request"), "add", Ask);
            else Set(T("requests.action.mine") + "  ›", null, () => Navi.Pages.RequestPages.OpenMine(Act));
        }

        void Set(string label, string icon, Action a)
        {
            action.Label = label;
            action.Icon = icon;
            run = a;
        }

        void Ask()
        {
            var d = details;
            if (d == null) { Act.Say(T("requests.loading"), 3); return; }
            Host.Form(() => new Navi.Pages.RequestSheet(Host)).Open(action, d, onDone: () => { if (r != null && HasBody()) Load(r); });
        }
    }
}
