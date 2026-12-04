using System;
using System.Collections.Generic;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi
{
    /// <summary>
    /// Android's toast (Toast.makeText(…).show(): Android 12's text toast, as navi/start/17 shows it): a dark pill centred
    /// 24 dp above the bottom edge with the app's icon and up to two lines of 14 sp text, shown for <see cref="Short"/> or
    /// <see cref="Long"/>, one after another (at most five waiting, like Android's queue per app). Navi's notes
    /// (<see cref="IPageHost.Toast"/>) and the fairy's messages while she is switched off. Its own layer above the fairy;
    /// views made once, a toast only sets texts, sizes and one animation. UI thread.
    /// </summary>
    sealed class Toast
    {
        /// <summary>Android's LENGTH_SHORT and LENGTH_LONG.</summary>
        public const int Short = 2000, Long = 3500;
        const int MaxWaiting = 5;
        // Measured on Android's toast (px): 88 high for one line (lines 40 apart), the icon 38 px square 37 from the left,
        // the text from 100 to 32 before the right edge (Roboto 28 px, its first baseline 54 below the top), 48 above the
        // screen's bottom; the fill #191C1E with 28 dp corners (a pill at one line).
        const float Height = 88f, Line = 40f, IconX = 37f, IconSize = 38f, TextX = 100f, PadEnd = 32f, TextPx = 28f, Baseline = 54f;
        const float Bottom = 48f, Margin = 32f;
        const uint TextColor = 0xFFF0F0F3;

        readonly Layer layer;
        readonly View root, content;
        readonly ImageView bg, icon;
        readonly TextLabel label;
        readonly Queue<(string text, int ms)> waiting = new Queue<(string, int)>();
        // One animation and one timer, reused (a collected NUI animation or timer stops).
        readonly Animation anim = new Animation(333);
        readonly Timer timer = new Timer(Short);
        bool showing, leaving;

        public Toast(Window win)
        {
            layer = new Layer();
            win.AddLayer(layer);
            root = new View();
            Ui.TopLeftPlaced(root);
            root.Hide();
            bg = new ImageView();
            Ui.TopLeftPlaced(bg);
            root.Add(bg);
            content = new View();
            Ui.TopLeftPlaced(content);
            root.Add(content);
            // The app's icon (shared/res/navi.png), baked at the toast's size by tools/assets/specs/fairy.py.
            icon = Ui.Image("images/toast_icon.png", (int)IconSize, (int)IconSize);
            content.Add(icon);
            label = Labels.Label("", TextPx / 2f, Fonts.Regular, TextColor);
            label.Ellipsis = false;
            label.LineSpacing = Line - Fonts.LineHeight(TextPx);
            content.Add(label);
            layer.Add(root);
            timer.Tick += Ui.Tick("toast", () => { Leave(); return false; });
            anim.Finished += (s, e) => { if (leaving) Ui.Safe("toast gone", Gone); };
        }

        /// <summary>The toast's layer (the scene export draws it too).</summary>
        public Layer Layer => layer;

        /// <summary>Shows [text] for [ms] after the toasts before it.</summary>
        public void Show(string text, int ms = Short)
        {
            if (string.IsNullOrEmpty(text) || waiting.Count >= MaxWaiting) return;
            waiting.Enqueue((text, ms));
            if (!showing) Next();
        }

        void Next()
        {
            if (waiting.Count == 0) { showing = false; return; }
            var (text, ms) = waiting.Dequeue();
            showing = true;
            leaving = false;
            Func<string, float> measure = s => Basics.Measure(s, TextPx, 400);
            float max = Ui.W - 2 * Margin - TextX - PadEnd;
            var lines = PageMetrics.Wrap(text, measure, max, 2);
            float widest = 0f;
            foreach (var l in lines) widest = Math.Max(widest, measure(l));
            int w = (int)Math.Ceiling(TextX + widest + PadEnd);
            int h = (int)(Height + (lines.Count - 1) * Line);
            label.MultiLine = lines.Count > 1;
            label.Text = string.Join("\n", lines);
            // A little wider than the lines: the TV's layout must not wrap them again.
            label.Size2D = new Size2D((int)Math.Ceiling(widest) + 8, (int)(lines.Count * Line));
            label.Position2D = new Position2D((int)TextX, (int)(Baseline - Fonts.Ascent(TextPx)));
            icon.Position2D = new Position2D((int)IconX, (int)((h - IconSize) / 2f));
            // 28 dp corners, at most half the height: a pill at one line.
            Basics.SetNinePatch(bg, lines.Count > 1 ? "toast2.9.png" : "toast.9.png");
            bg.Size2D = new Size2D(w, h);
            root.Size2D = new Size2D(w, h);
            content.Size2D = new Size2D(w, h);
            root.Position2D = new Position2D((Ui.W - w) / 2, (int)(Ui.H - Bottom - h));
            // Above everything, the player's layer too (made at its first play), like Android's system window.
            layer.RaiseToTop();
            // In (Android 12's toast animation): the card grows from 0.9 and fades in at once, its content a moment later.
            anim.Stop();
            anim.Clear();
            root.Scale = new Vector3(0.9f, 0.9f, 1f);
            root.Opacity = 0f;
            content.Opacity = 0f;
            root.Show();
            anim.Duration = 333;
            anim.AnimateTo(root, "Scale", new Vector3(1f, 1f, 1f), 0, 333, new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseOut));
            anim.AnimateTo(root, "Opacity", 1f, 0, 66);
            anim.AnimateTo(content, "Opacity", 1f, 50, 333, new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseOut));
            anim.Play();
            timer.Interval = (uint)ms;
            timer.Start();
        }

        /// <summary>Out: the card shrinks back to 0.9 and fades, then the next toast.</summary>
        void Leave()
        {
            leaving = true;
            anim.Stop();
            anim.Clear();
            anim.Duration = 250;
            anim.AnimateTo(root, "Scale", new Vector3(0.9f, 0.9f, 1f), 0, 250, new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseIn));
            anim.AnimateTo(content, "Opacity", 0f, 0, 166, new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseIn));
            anim.AnimateTo(root, "Opacity", 0f, 150, 250);
            anim.Play();
        }

        void Gone()
        {
            leaving = false;
            root.Hide();
            Next();
        }
    }
}
