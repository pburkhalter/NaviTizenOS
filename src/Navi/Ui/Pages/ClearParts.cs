using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// A right-aligned group of tabs (Android's StackPage.tabGroup and TabGroup): one calm capsule (like Zuhause's switch,
    /// design 07) that ends at the content's right edge, so the group's visible edge is the margin whatever is chosen
    /// (owner 2026-11-25: „rechts alle Elemente auf einer Linie wie links“). The tabs sit side by side, each its bold label
    /// + 40 wide (nothing moves when one is chosen), the label centred.
    /// </summary>
    sealed class TabGroup
    {
        readonly PanelSurface back;
        public readonly IReadOnlyList<ChoicePill> Pills;
        readonly FixedLayer layer;
        readonly Theme th;
        readonly float right, y;

        TabGroup(PanelSurface back, List<ChoicePill> pills, FixedLayer layer, Theme th, float right, float y, float left)
        {
            this.back = back; Pills = pills; this.layer = layer; this.th = th; this.right = right; this.y = y; Left = left;
        }

        /// <summary>The capsule's left edge (page px): Musik's „Gäste“ sits 24 left of it.</summary>
        public float Left { get; private set; }

        /// <summary>The tabs [labels] on [layer], ending at [right], their shapes at [y] (render.py: 130), 48 px high.</summary>
        public static TabGroup Build(FixedLayer layer, Theme th, IList<string> labels, float right, float y)
        {
            var ws = new float[labels.Count];
            float sum = 0;
            for (int i = 0; i < labels.Count; i++) { ws[i] = Basics.Measure(labels[i], th.Caption, 600) + th.Px(40f); sum += ws[i]; }
            float x = right - sum;
            var back = layer.Put(new PanelSurface(th.Calm, th.Px(24f)), x, y, sum, th.Px(48f));
            var pills = new List<ChoicePill>(labels.Count);
            for (int i = 0; i < labels.Count; i++)
            {
                pills.Add(layer.Item(new ChoicePill(th, labels[i], th.Chosen), x, y, ws[i], th.Px(48f)));
                x += ws[i];
            }
            return new TabGroup(back, pills, layer, th, right, y, right - sum);
        }

        /// <summary>Renames tab [i] (Ansehen's „Studios“ / „Sender“) and lays the capsule out again, still ending at the edge.</summary>
        public void Relabel(int i, string label)
        {
            if (Pills[i].Label == label) return;
            Pills[i].Label = label;
            var ws = Pills.Select(p => Basics.Measure(p.Label, th.Caption, 600) + th.Px(40f)).ToList();
            float x = right - ws.Sum();
            Left = x;
            back.Position2D = new Position2D((int)x, (int)y);
            back.SetSize((int)ws.Sum(), (int)th.Px(48f));
            for (int k = 0; k < Pills.Count; k++)
            {
                layer.Move(Pills[k], x, y);
                layer.Resize(Pills[k], ws[k]);
                x += ws[k];
            }
        }

        /// <summary>Shows or hides the capsule with its tabs.</summary>
        public void Show(bool on)
        {
            if (on) back.Show(); else back.Hide();
            foreach (var p in Pills) if (on) p.Show(); else p.Hide();
        }

        /// <summary>Takes the capsule and its tabs off [parent] (the tabs are built anew).</summary>
        public void Remove(FixedLayer parent)
        {
            parent.Remove(back);
            Ui.DisposeTree(back);
            foreach (var p in Pills) { parent.Remove(p); Ui.DisposeTree(p); }
        }
    }

    /// <summary>
    /// The design's status view (19 empty list, 20 no connection; Android's StatusBlock): a big line, a muted line, a
    /// sentence, the primary and a secondary action, and a row of plain cards to go on from. Built once per page;
    /// <see cref="Bind"/> only changes texts.
    /// </summary>
    sealed class StatusBlock : FixedLayer
    {
        readonly Theme th;
        readonly float m;
        readonly BaselineText hero, meta, description, row;
        public readonly TextButton Primary, Secondary;
        public readonly IReadOnlyList<MediaCard> Cards;

        public StatusBlock(Theme th)
        {
            this.th = th;
            m = th.Margin;
            hero = Text(th.Title, th.Ink, 700, m, th.Px(372f), th.Px(1400f));
            meta = Text(th.BodyLarge, th.Muted, 400, m, th.Px(423f), th.Px(1400f));
            description = Text(th.Body, th.Ink, 400, m, th.Px(470f), th.Px(1400f));
            Primary = Item(new TextButton(th, "", primary: true), m, th.Px(530f), th.Px(160f), th.ButtonHeight);
            Secondary = Item(new TextButton(th, "", primary: false), m + th.Px(180f), th.Px(530f), th.Px(160f), th.ButtonHeight);
            row = Text(th.Section, th.Ink, 700, m, th.Px(725f), th.Px(1400f));
            var cards = new List<MediaCard>(4);
            for (int i = 0; i < 4; i++)
            {
                var c = new MediaCard(th, MediaCard.Plain) { Radius = th.StatusRadius };
                cards.Add(Item(c, m + i * th.Px(355f), th.Px(760f), th.Px(330f), th.Px(120f)));
            }
            Cards = cards;
        }

        /// <summary>Texts and actions; an empty [secondaryLabel] or card label hides that element.</summary>
        public void Bind(string hero, string meta, string description, string primaryLabel, Action onPrimary,
            string secondaryLabel = "", Action onSecondary = null, string row = "", IList<(string label, Action action)> cards = null)
        {
            this.hero.Set(hero);
            this.meta.Set(meta);
            this.description.Set(description);
            Primary.Label = primaryLabel;
            Primary.Ok = onPrimary;
            float w = Primary.WidthFor();
            Resize(Primary, w);
            if (string.IsNullOrEmpty(secondaryLabel)) Secondary.Hide(); else Secondary.Show();
            Secondary.Label = secondaryLabel;
            Secondary.Ok = onSecondary;
            Resize(Secondary, Secondary.WidthFor());
            Move(Secondary, m + w + th.Px(20f), th.Px(530f));
            this.row.Set(row);
            for (int i = 0; i < Cards.Count; i++)
            {
                var e = cards != null && i < cards.Count ? cards[i] : default;
                var c = Cards[i];
                if (e.label == null) c.Hide(); else c.Show();
                c.Title = e.label ?? "";
                c.Ok = e.action;
            }
        }
    }

    /// <summary>The design's loading view (43; Android's LoadingBlock): what is being loaded, "Einen Moment bitte." and five calm placeholder cards.</summary>
    sealed class LoadingBlock : FixedLayer
    {
        readonly BaselineText hero;

        public LoadingBlock(Theme th)
        {
            hero = Text(th.Symbol, th.Ink, 600, th.Margin, th.Px(360f), th.Px(1400f));
            Text(th.Body, th.Muted, 400, th.Margin, th.Px(407f), th.Px(1400f), text: T("loading.wait"));
            // render.py: y 520, 200 high, the five card columns.
            float w = (th.CanvasW * th.Scale - 2 * th.Margin - 4 * th.CardGap) / 5;
            for (int i = 0; i < 5; i++) Put(new PanelSurface(th.Calm, th.CardRadius), th.Margin + i * (w + th.CardGap), th.Px(520f), w, th.Px(200f));
        }

        public void Bind(string hero) => this.hero.Set(hero);
    }

    /// <summary>
    /// Klar's chrome of a stack's views (Android's StackPage.back and tabGroup, which still build Klar's views there): the
    /// stack (Ui/Stack) names no design's classes, so Klar's views call these as `this.Back()` and `this.TabGroup(…)`.
    /// </summary>
    static class ClearStack
    {
        /// <summary>
        /// "‹   Zurück" (render.py: baseline 80 at the margin); OK = the remote's Back. Full-screen views name what they show
        /// instead ([label], "‹ Jetzt läuft") in [light] text. A design that leads back through its own header
        /// (<see cref="DesignKit.PageBack"/> false) keeps it hidden.
        /// </summary>
        public static BackButton Back(this StackPage page, string label = null, bool light = false)
        {
            var th = page.Host.Th;
            var act = page.Host.Main;
            var b = new BackButton(th, label ?? T("common.back")) { Light = light };
            b.Ok = () => act.GoBack();
            if (!act.Kit.PageBack) b.Hide();
            float h = th.Px(48f), cy = th.Px(80f) - b.TextSize * 0.36f;
            return page.Item(b, th.Margin - th.Px(BackButton.Inset), cy - h / 2, b.WidthFor(), h);
        }

        /// <summary>Tabs at the right end of the title line in one calm capsule ending at the content's right edge (<see cref="Pages.TabGroup"/>); [y] &lt; 0: 130.</summary>
        public static TabGroup TabGroup(this StackPage page, IList<string> labels, float y = -1f)
        {
            var th = page.Host.Th;
            return Pages.TabGroup.Build(page, th, labels, th.CanvasW * th.Scale - th.Margin, y < 0 ? th.Px(130f) : y);
        }
    }
}
