using System;
using System.Collections.Generic;
using Navi.Core.Navigation;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Wizard
{
    /// <summary>
    /// The wizard's rail (Android's StepRail, drafts e1–e16): every step by name in a line, ✓ done, a dashed ring skipped
    /// or not needed (with the reason under its name), the current one in the accent with its halo, „nötig“ under a
    /// required step that is not done yet. Its views are made once for the steps (<see cref="Build"/>); <see cref="Set"/>
    /// only changes what differs.
    /// </summary>
    sealed class StepRail : View
    {
        public const int HeightDp = 50;
        readonly uint accent;
        readonly float r = 7.5f.Dp();
        readonly List<Cell> cells = new List<Cell>();
        readonly List<View> lines = new List<View>();
        int width;

        sealed class Cell
        {
            public Dot Halo, Circle;
            public ImageView Check;
            public TextLabel Number, Name, Sub;
            public string Shown = "";
        }

        public StepRail(uint accent)
        {
            this.accent = accent;
            Ui.TopLeftPlaced(this);
        }

        /// <summary>Makes the cells of [n] steps [w] px wide (once; again only when the steps change).</summary>
        public void Build(int n, int w)
        {
            if (n == cells.Count && w == width) return;
            foreach (var c in cells) foreach (var v in new View[] { c.Halo, c.Circle, c.Check, c.Number, c.Name, c.Sub }) { Remove(v); v.Dispose(); }
            foreach (var l in lines) { Remove(l); l.Dispose(); }
            cells.Clear();
            lines.Clear();
            width = w;
            Size2D = new Size2D(w, HeightDp.Dp());
            if (n == 0) return;
            float cell = w / (float)n, cy = r + 3.Dp();
            for (int i = 0; i < n - 1; i++)
            {
                var l = new View();
                Ui.TopLeftPlaced(l);
                int x0 = (int)(cell * (i + 0.5f) + r), x1 = (int)(cell * (i + 1.5f) - r);
                l.Position2D = new Position2D(x0, (int)cy);
                l.Size2D = new Size2D(Math.Max(1, x1 - x0), Math.Max(1, 1.Dp()));
                Add(l);
                lines.Add(l);
            }
            for (int i = 0; i < n; i++)
            {
                float cx = cell * (i + 0.5f);
                var c = new Cell { Halo = new Dot(r + 3.Dp()), Circle = new Dot(r) };
                c.Halo.Position2D = new Position2D((int)(cx - r - 3.Dp()), (int)(cy - r - 3.Dp()));
                c.Circle.Position2D = new Position2D((int)(cx - r), (int)(cy - r));
                c.Check = new ImageView(Ui.Res(Icons.Res("check")));
                Ui.TopLeftPlaced(c.Check);
                int cs = (int)(r * 1.25f);
                c.Check.Size2D = new Size2D(cs, cs);
                c.Check.Position2D = new Position2D((int)(cx - cs / 2f), (int)(cy - cs / 2f));
                Icons.Tint(c.Check, 0xFF0E1A30);
                c.Number = Labels.Label((i + 1).ToString(), 7f, Fonts.Medium);
                c.Number.HorizontalAlignment = HorizontalAlignment.Center;
                c.Number.Size2D = new Size2D((int)(2 * r), (int)Fonts.LineHeight(c.Number.PixelSize));
                c.Number.Position2D = new Position2D((int)(cx - r), (int)Fonts.CenteredTop(cy, c.Number.PixelSize));
                int cw = (int)cell - 6.Dp();
                c.Name = Labels.Label("", 9f, Fonts.Regular);
                c.Name.HorizontalAlignment = HorizontalAlignment.Center;
                c.Name.Size2D = new Size2D(cw, (int)Fonts.LineHeight(c.Name.PixelSize));
                float ly = cy + r + 15.Dp();
                c.Name.Position2D = new Position2D((int)(cx - cw / 2f), (int)Fonts.Top(ly, c.Name.PixelSize));
                c.Sub = Labels.Label("", 7f, Fonts.Regular);
                c.Sub.HorizontalAlignment = HorizontalAlignment.Center;
                c.Sub.Size2D = new Size2D(cw, (int)Fonts.LineHeight(c.Sub.PixelSize));
                c.Sub.Position2D = new Position2D((int)(cx - cw / 2f), (int)Fonts.Top(ly + 11.Dp(), c.Sub.PixelSize));
                foreach (var v in new View[] { c.Halo, c.Circle, c.Check, c.Number, c.Name, c.Sub }) Add(v);
                cells.Add(c);
            }
        }

        /// <summary>The rail as it stands: the steps' [names] and [states], the [current] one, the [required] ones; [subOf] the line under a skipped one.</summary>
        public void Set(IReadOnlyList<string> names, IReadOnlyList<StepState> states, int current, IReadOnlyList<bool> required, string need, Func<StepState, string> subOf)
        {
            int n = Math.Min(names.Count, cells.Count);
            float cell = width / (float)Math.Max(1, cells.Count);
            for (int i = 0; i < lines.Count; i++) lines[i].BackgroundColor = Colors.C(i < current ? 0x8CFFFFFFu : 0x33FFFFFFu);
            for (int i = 0; i < n; i++)
            {
                var c = cells[i];
                var st = states[i];
                bool cur = i == current, passed = st == StepState.Skipped || st == StepState.NotNeeded;
                var key = (cur ? "c" : "") + st + (required[i] ? "r" : "") + names[i];
                if (key == c.Shown) continue;
                c.Shown = key;
                c.Check.Hide();
                c.Number.Show();
                if (cur) c.Halo.Show(); else c.Halo.Hide();
                if (cur)
                {
                    c.Halo.Disc((accent & 0xFFFFFF) | 0x33000000);
                    c.Circle.Ring(accent, 1.5f.Dp());
                    c.Number.Text = (i + 1).ToString();
                    c.Number.TextColor = Colors.C(accent);
                }
                else if (st == StepState.Done)
                {
                    c.Circle.Disc(0xFFF2F3F5);
                    c.Number.Hide();
                    c.Check.Show();
                }
                else if (passed)
                {
                    c.Circle.Dashed(0x80FFFFFF);
                    c.Number.Text = "–";
                    c.Number.TextColor = Colors.C(0x99FFFFFF);
                }
                else
                {
                    c.Circle.Ring(0x66FFFFFF, 1f.Dp());
                    c.Number.Text = (i + 1).ToString();
                    c.Number.TextColor = Colors.C(0xB3FFFFFF);
                }
                uint labelColor = cur ? Colors.Text : st == StepState.Done ? 0xE6FFFFFFu : passed ? 0x80FFFFFFu : 0xA6FFFFFFu;
                c.Name.TextColor = Colors.C(labelColor);
                Fonts.Apply(c.Name, cur ? Fonts.SemiBold : Fonts.Regular);
                var name = Basics.Fit(names[i], c.Name.PixelSize, cur ? 600 : 400, cell - 6.Dp());
                if (c.Name.Text != name) c.Name.Text = name;
                var sub = passed ? subOf(st) : required[i] && st != StepState.Done ? need : "";
                if (c.Sub.Text != sub) c.Sub.Text = sub;
                c.Sub.TextColor = Colors.C(sub == need && sub.Length > 0 ? accent : 0x80FFFFFFu);
            }
        }
    }
}
