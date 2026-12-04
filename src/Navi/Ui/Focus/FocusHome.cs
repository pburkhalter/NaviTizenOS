using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Summary;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// Fokus's Home (Android's ui/focus/FocusHome.kt, 1f2ae65; docs/designs.md → Fokus, mockup `home_live_einheitlich`): the
    /// greeting as the title and its line like Klar's Start, then Start's entries (config `start`, <see cref="Nav.StartEntries"/>)
    /// as minimal live cards (<see cref="FocusHomeCard"/>) side by side: the same summaries (<see cref="SummaryPoller"/>, demo
    /// data with `ui.demo`; Zuhause's card features a scene, <see cref="HomeSummary"/>), the same actions and the same loaded
    /// contract for the start's warm-up (<see cref="Loading"/>). Behind the page the colour field of the focused card's
    /// picture, after the focus rested (<see cref="IPageHost.RefreshBackground"/>); every card's field is baked ahead once its
    /// picture is there (<see cref="IPageHost.WarmBackground"/>: on the box the first key's bake waited behind Start's work).
    /// Nothing is selected after opening; the first key selects the first card. Up to five cards share the content width,
    /// more scroll sideways in whole-card steps (Klar's Start's rule).
    ///
    /// Tizen: the cards are made in <see cref="Build"/> (the entries or the data source changed), their texts and pictures
    /// bound as answers come; no view is made in a key's frame.
    /// </summary>
    sealed class FocusHome : Screen
    {
        const int MaxShared = 5;
        /// <summary>Room left of the first card (its rim).</summary>
        const float RowRoom = 24f;
        /// <summary>The mockup: cards 590 tall from 344, 28 apart.</summary>
        const float CardTop = 344f, CardH = 590f, Gap = 28f;
        const int ScrollMs = 180;
        /// <summary>DALi draws what is ready in its next update: the loaded check runs after that.</summary>
        const int DrawnMs = 40;

        readonly Theme th;
        readonly FixedLayer layer = new FixedLayer();
        readonly float m, contentW;
        readonly BaselineText title;
        readonly View rowWindow;
        readonly FixedLayer row = new FixedLayer();
        readonly SummaryPoller poller;
        List<FocusHomeCard> cards = new List<FocusHomeCard>();
        string builtKey = "";
        float pitch = 1f;
        int count, first;
        Animation rowAnim;
        Action whenLoaded;
        bool checkQueued, askedProfiles;
        int hour = Clock.Now.Hour;
        string art;
        float homeX;

        public FocusHome(IPageHost host, Theme th) : base(host)
        {
            this.th = th;
            m = th.Margin;
            contentW = th.CanvasW * th.Scale - 2 * m;
            homeX = th.Px(1330f);
            poller = new SummaryPoller((k, s) => cards.FirstOrDefault(c => c.Entry.Key == k)?.Bind(s), sourceShown: host.StepAside,
                sources: (key, shown) => key == "home" ? new HomeSummary(featureScene: true) : Summaries.Source(key, shown))
            { OnAnswer = LoadChanged };
            title = layer.Text(th.Px(64f), th.Ink, 700, m, th.Px(210f), contentW);
            layer.Text(th.Px(26f), th.Muted, 300, m, th.Px(262f), contentW, text: T("start.subtitle"));
            rowWindow = layer.Put(new View { ClippingMode = ClippingModeType.ClipToBoundingBox }, m - th.Px(RowRoom), 0f,
                th.CanvasW * th.Scale - m + th.Px(RowRoom), Ui.H);
            rowWindow.Add(row);
            Greet();
            Build();
            PluginRegistry.Config.OnChange(this, () => { Build(); Greet(); });
        }

        public override string Key => Nav.Start;
        public override View Root => layer;

        /// <summary>The focused card's picture as the page's colour field (none before a card is chosen: the page's own).</summary>
        public override string Art => art;

        public override bool Loading(Action whenLoaded)
        {
            if (Loaded()) return false;
            this.whenLoaded = whenLoaded;
            return true;
        }

        bool Loaded() => poller.Answered && cards.All(c => c.Loaded);

        /// <summary>An answer or a picture came: once all is there, [whenLoaded] runs after the frame that draws it.</summary>
        void LoadChanged()
        {
            if (whenLoaded == null || checkQueued || !Loaded()) return;
            checkQueued = true;
            MainTimer.After(DrawnMs, () =>
            {
                checkQueued = false;
                if (whenLoaded == null || !Loaded()) return;
                var w = whenLoaded;
                whenLoaded = null;
                w();
            });
        }

        public override void OnHour(int hour)
        {
            this.hour = hour;
            Greet();
        }

        /// <summary>The hour's greeting with the active profile's first name (Klar's Start does the same).</summary>
        void Greet()
        {
            var lib = MediaRepo.Library();
            string name = null;
            if (lib != null)
            {
                var p = Profiles.ActiveProfile();
                if (p != null && !p.Guest) name = p.FirstName;
                if (name == null && !askedProfiles && lib.Status().Ready)
                {
                    askedProfiles = true;
                    Profiles.List(_ =>
                    {
                        if (!title.HasBody()) return;
                        Greet();
                        Host.Kit.ProfileInitial();
                    });
                }
            }
            title.Set(Greeting.Title(hour, name));
            float end = m + Basics.Measure(title.Shown, th.Px(64f), 700);
            homeX = Math.Min(th.Px(1480f), Math.Max(th.Px(1330f), end + th.Px(150f)));
        }

        /// <summary>The cards for Start's entries; rebuilt only when the entries or the data source changed.</summary>
        void Build()
        {
            var cfg = PluginRegistry.Config;
            var list = Nav.StartEntries(cfg);
            var k = string.Join(",", list.Select(e => e.Key)) + "|" + cfg.Demo;
            if (k == builtKey) return;
            builtKey = k;
            var f = Host.Focused;
            int focusAt = f == null ? -1 : cards.FindIndex(c => c.Owns(f));
            foreach (var c in cards) { c.Drop(); row.Remove(c); Ui.DisposeTree(c); }
            int n = Math.Max(1, list.Count), shared = Math.Min(n, MaxShared);
            float gap = th.Px(Gap), w = (contentW - gap * (shared - 1)) / shared, h = th.Px(CardH), y = th.Px(CardTop), x0 = th.Px(RowRoom);
            pitch = w + gap;
            count = list.Count;
            first = 0;
            if (rowAnim != null) { rowAnim.Stop(); rowAnim.Clear(); }
            row.PositionX = 0;
            cards = new List<FocusHomeCard>();
            for (int i = 0; i < list.Count; i++)
            {
                var e = list[i];
                int at = i;
                var card = new FocusHomeCard(th, e, i, w, h, d => at + d >= 0 && at + d < cards.Count ? cards[at + d] : null,
                    Perform, () => Host.Navigate(e.Key), PictureLoaded, PictureFocused);
                row.Put(card, x0 + i * pitch, y, w, h);
                cards.Add(card);
            }
            if (focusAt >= 0 && cards.Count > 0) RequestFocus(cards[Math.Min(focusAt, cards.Count - 1)].Face);
            poller.SetKeys(list.Select(e => e.Key));
            LoadChanged();
        }

        /// <summary>OK on a card: the same ways as Klar's Start (resume at once, a title's details, the summary's action).</summary>
        void Perform(string key, string id, View from)
        {
            Host.Fairy.Wake();
            // Zuhause's own views through the neutral calls (Fokus's or Klar's Zuhause alike).
            if (id.StartsWith(HomeSummary.Open, StringComparison.Ordinal))
            {
                Host.Navigate("home");
                Host.Current?.ShowItem(id.Substring(HomeSummary.Open.Length));
            }
            else if (id == HomeSummary.Pick)
            {
                Host.Navigate("home");
                Host.Current?.ShowView("favorites");
            }
            else if (id.StartsWith(WatchSummary.Resume, StringComparison.Ordinal))
                Host.PlayMedia(id.Substring(WatchSummary.Resume.Length), from, Playback.PlayerScreen.Resume);
            else if (id.StartsWith(WatchSummary.Details, StringComparison.Ordinal))
            {
                Host.Navigate(key);
                Host.Current?.ShowItem(id.Substring(WatchSummary.Details.Length));
            }
            // The Apps card's „app:<id>“ opens the app (the operator's TV app resumes live TV).
            else if (id.StartsWith(AppsSummary.Open, StringComparison.Ordinal)) Host.Launch(id.Substring(AppsSummary.Open.Length), from);
            else poller.Perform(key, id, msg => Host.Say(msg, 5));
        }

        /// <summary>
        /// A card's picture came: its colour field is baked ahead, so the card's first focus fades to it at once (on the box
        /// the first key's bake waited behind Start's work, and the field came with the second key).
        /// </summary>
        void PictureLoaded()
        {
            LoadChanged();
            foreach (var c in cards)
                if (c.Loaded && ThemeArt.ArtOf(th, c.PictureUrl) is string a) Host.WarmBackground(a);
        }

        /// <summary>A card got the focus: its picture becomes the page's colour field once the focus rested (the kit's rest).</summary>
        void PictureFocused(string url)
        {
            var a = ThemeArt.ArtOf(th, url);
            if (a == null || a == art) return;
            bool firstArt = art == null;
            art = a;
            if (Host.Current == this) Host.RefreshBackground(rest: !firstArt);
        }

        public override void OnFocus(IFocusItem item)
        {
            if (item == null || count <= MaxShared) return;
            int i = cards.FindIndex(c => c.Owns(item));
            if (i < 0) return;
            int f = i < first ? i : i > first + MaxShared - 1 ? i - MaxShared + 1 : first;
            f = Math.Max(0, Math.Min(count - MaxShared, f));
            if (f == first) return;
            first = f;
            if (rowAnim == null) rowAnim = new Animation(ScrollMs);
            else { rowAnim.Stop(); rowAnim.Clear(); }
            rowAnim.AnimateTo(row, "PositionX", (float)-Math.Round(f * pitch), new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseOut));
            rowAnim.Play();
        }

        public override IFocusItem DefaultFocus() => cards.FirstOrDefault()?.Face;

        /// <summary>Back from a card's heading returns to its card first (then the shell deselects).</summary>
        public override bool OnBack()
        {
            var f = Host.Focused;
            var card = cards.FirstOrDefault(c => ReferenceEquals(c.Heading, f));
            if (card == null) return false;
            RequestFocus(card.Face);
            return true;
        }

        public override void OnShow()
        {
            OnHour(Clock.Now.Hour);
            Build();
            poller.OnShow();
            Navi.Core.Data.WeatherArt.Refresh();
        }

        public override void OnHide() => poller.OnHide();

        /// <summary>Without a focus the fairy hovers right of the title, not over the cards.</summary>
        public override (float x, float y, float scale) HomeAnchor() => (homeX, th.Px(150f), 0.75f);
    }
}
