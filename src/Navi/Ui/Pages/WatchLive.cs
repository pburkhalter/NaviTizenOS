using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// Live-TV in the library: Navi's programme guide (<see cref="GuideView"/>, unchanged layout and performance) in
    /// the design's colours, driven by the <see cref="GuideController"/> (what runs at most every 5 minutes,
    /// more hours as the focus moves right, nothing while it is hidden or idle; the plugin resolved at every show). Tizen:
    /// the live sources lead as rows of their own (OK switches the TV like a console); OK on a later broadcast opens its
    /// page in the operator's app where it has one (Swisscom TV's), else it is announced.
    /// </summary>
    sealed class LiveSection : FixedLayer
    {
        public readonly GuideView Guide;
        readonly GuideController live;
        /// <summary>Tizen: the lineup could not be read: said where the guide would be.</summary>
        readonly BaselineText failed;

        public LiveSection(StackPage page, int w, int h)
        {
            var act = page.Host.Main;
            var th = page.Host.Th;
            Size2D = new Size2D(w, h);
            Guide = new GuideView(WatchPages.GuidePalette(th));
            Add(Guide);
            Guide.Resize(w, h);
            failed = Text(th.BodyLarge, th.Muted, 400, th.Margin, th.Px(110f), w - 2 * th.Margin, maxLines: 2);
            live = new GuideController(120, 60, new Listener(this));
            Guide.OnPlay = c =>
            {
                var src = live.SourceOf(c);
                if (src != null) PlayPages.StartConsole(page.Host, src);
                else act.PlayChannel(c, Guide);
            };
            Guide.OnLater = (c, p) =>
            {
                if (LiveTvRepo.Plugin()?.OpensLater == true) act.PlayChannel(c, Guide, p);
                else act.Say(T("watch.guide.later", p.Title, TimeText.Clock(p.Start)), 5);
            };
            Guide.OnMoved = () => { act.Current?.Moved(); Sounds.Play("tick"); };
            Guide.OnNeedMore = to => live.More(to);
            Guide.EmptyText = T("watch.guide.loading");
        }

        /// <summary>It shows: the rows on screen still waiting for a calm frame at once (Tizen), then the data and the minute tick.</summary>
        public void Start()
        {
            Guide.Shown();
            live.Start();
        }

        public void Stop() => live.Stop();

        /// <summary>Tizen: built ahead while hidden, the lineup and the hours without the minute tick (<see cref="GuideController.Prefetch"/>).</summary>
        public void Prefetch() => live.Prefetch();

        /// <summary>The controller's answers into the guide (a late logo after the page went is dropped).</summary>
        sealed class Listener : GuideController.Listener
        {
            readonly LiveSection section;
            GuideView guide => section.Guide;
            BaselineText failed => section.failed;

            public Listener(LiveSection section) { this.section = section; }

            public override void OnChannels(IReadOnlyList<TvChannel> list)
            {
                if (!guide.HasBody()) return;
                if (list.Count > 0) failed.Set("");
                guide.SetChannels(list, section.live.Leading);
            }

            public override void OnFailed()
            {
                if (!guide.HasBody()) return;
                var name = (PluginRegistry.LiveTv() as IPlugin)?.Name ?? T("watch.live_tv");
                failed.Set(T("status.unreachable", name) + " " + T("status.unreachable_text"));
            }

            public override void OnLogo(string id, string file) { if (guide.HasBody()) guide.SetLogo(id, file); }

            public override void OnGuide(long from, long to, long max, IReadOnlyDictionary<string, IReadOnlyList<TvProgram>> programs)
            {
                if (!guide.HasBody()) return;
                guide.EmptyText = T("watch.guide.no_info");
                guide.SetGuide(from, to, max, programs);
            }

            public override void OnMinute() { if (guide.HasBody()) guide.Tick(); }
        }
    }

    /// <summary>
    /// An app as a card of the Apps section (Android's AppCard): its icon and name on the calm surface. Tizen's apps have
    /// an icon only, no TV banner, so Android's banner branch is not here.
    /// </summary>
    sealed class AppCard : FocusItem, IHasPictures
    {
        AppEntry entry;
        /// <summary>The app's icon file (<see cref="Apps.Art"/>, asked when the card is bound and sized).</summary>
        string art;
        bool asked;
        readonly ImageView surface, icon;
        readonly BaselineText label;
        string iconShown;

        public AppCard(Theme th) : base(th)
        {
            surface = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(surface, th.Surface);
            icon = AddOver(Basics.Placed(new ImageView()));
            label = AddOver(new BaselineText(th.Body, th.Ink, 600, HorizontalAlignment.Center));
            Arrange();
        }

        public AppEntry Entry
        {
            get => entry;
            set
            {
                if (value == entry && asked) return;
                entry = value;
                art = null;
                asked = false;
                Name = value?.Label ?? "";
                label.Set(value?.Label ?? "");
                if (value != null) AskArt(value);
                Arrange();
            }
        }

        /// <summary>Its picture goes (a trim); the next bind asks for it again.</summary>
        public void DropPictures()
        {
            art = null;
            asked = false;
            Arrange();
        }

        protected override void Sized()
        {
            if (entry != null && !asked) AskArt(entry);
            Arrange();
        }

        void AskArt(AppEntry e)
        {
            if (BoxW <= 0f) return;
            asked = true;
            Apps.Art(e, (int)BoxW, (int)BoxH, a => { if (entry == e) { art = a; Arrange(); } });
        }

        /// <summary>The calm surface, the icon (42 % of the height, 14 % from the top) and the name 16 % above the bottom.</summary>
        void Arrange()
        {
            if (BoxW <= 0f || entry == null) { surface.Hide(); icon.Hide(); label.Hide(); return; }
            Basics.Frame(surface, BoxX, BoxY, BoxW, BoxH);
            surface.Show();
            if (art != null)
            {
                float s = BoxH * 0.42f;
                if (iconShown != art) { iconShown = art; icon.ResourceUrl = art; }
                Basics.Frame(icon, BoxX + BoxW / 2 - s / 2, BoxY + BoxH * 0.14f, s, s);
                icon.Show();
            }
            else icon.Hide();
            label.Place(BoxX + BoxW / 2, BoxY + BoxH - BoxH * 0.16f, BoxW - Th.Px(24f));
            label.Show();
        }
    }
}
