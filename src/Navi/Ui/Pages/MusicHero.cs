using System;
using System.Collections.Generic;
using System.Linq;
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
    /// <summary>The hero's progress line (variant A): the track and what has played, 6 px high (Android's HeroProgress).</summary>
    sealed class HeroProgress : View, ISized
    {
        readonly ImageView track, fill;
        int w, h;
        float part = -1f;

        public HeroProgress(Theme th)
        {
            Ui.TopLeftPlaced(this);
            track = Basics.NinePatch(Basics.Bar(6));
            fill = Basics.NinePatch(Basics.Bar(6));
            Basics.Tint(track, th.Track);
            Basics.Tint(fill, th.Ink);
            Add(track);
            Add(fill);
            fill.Hide();
        }

        public void SetSize(int w, int h)
        {
            this.w = w;
            this.h = h;
            Size2D = new Size2D(w, h);
            Basics.Frame(track, 0, 0, w, h);
            float p = part;
            part = -1f;
            SetPart(Math.Max(0f, p));
        }

        public void Set(long pos, long dur) => SetPart(dur > 0 ? Math.Max(0f, Math.Min(1f, pos / (float)dur)) : 0f);

        void SetPart(float p)
        {
            if (p == part) return;
            part = p;
            int fw = (int)(w * p);
            if (fw < h) { fill.Hide(); return; }
            Basics.Frame(fill, 0, 0, fw, h);
            fill.Show();
        }
    }

    /// <summary>
    /// The slim „Jetzt läuft“ strip at the top of the scrolled Für dich (owner 2026-11-29: „ja streifen stehen lassen“,
    /// musik-a-weiter-unten; Android's NowStrip): the cover, the title and the artist in a calm capsule; OK scrolls back up
    /// to the hero.
    /// </summary>
    sealed class NowStrip : FocusItem, IHasPictures
    {
        readonly ImageView fill;
        readonly RoundImage pic;
        readonly BaselineText titleText, artistText;
        string title = "", artist = "", url;
        float fillRadius = -1;
        /// <summary>The picture of <see cref="url"/> came (no second load for the same cover).</summary>
        bool has;

        public NowStrip(Theme th) : base(th, seam: true)
        {
            FairyX = 0.95f; FairyY = 0.1f; FairyScale = 0.36f;
            fill = AddOver(Basics.Placed(new ImageView()));
            Basics.Tint(fill, th.Calm);
            pic = AddOver(new RoundImage());
            titleText = AddOver(new BaselineText(th.Body, th.Ink, 600));
            artistText = AddOver(new BaselineText(th.Body, th.Muted));
        }

        public void Bind(string title, string artist, string image)
        {
            var a = string.IsNullOrEmpty(artist) ? "" : "  ·  " + artist;
            if (title != this.title || a != this.artist) { this.title = title ?? ""; this.artist = a; Name = this.title; Arrange(); }
            if (image == url && (image == null || has || Request != null)) return;
            url = image;
            Payload = image;
            has = false;
            int s = (int)Th.Px(44f);
            LoadPicture(image, s, s, f => { pic.Set(f); has = f != null; });
        }

        public void DropPictures()
        {
            url = null;
            has = false;
            pic.Set(null);
        }

        protected override void Sized()
        {
            Radius = BoxH / 2;
            if (Radius != fillRadius) { fillRadius = Radius; Basics.SetNinePatch(fill, Basics.Fill(Radius)); }
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            float s = Th.Px(44f);
            Basics.Frame(pic, BoxX + Th.Px(10f), BoxY + (BoxH - s) / 2, s, s);
            pic.Shape((int)s, (int)s, Th.Px(8f), Th.Thumb, Th.Thumb);
            Arrange();
        }

        /// <summary>The title cut to 60 % of the room, the artist after it in what is left.</summary>
        void Arrange()
        {
            if (BoxW <= 0) return;
            float x = BoxX + Th.Px(10f + 44f + 16f), w = BoxX + BoxW - Th.Px(24f) - x;
            float base_ = BoxY + BoxH / 2 + Th.Body * 0.36f;
            var t = Basics.Fit(title, Th.Body, 600, w * 0.6f);
            titleText.Set(t);
            float tw = Basics.Measure(t, Th.Body, 600);
            titleText.Place(x, base_, tw + Th.Px(4f));
            artistText.Set(artist);
            artistText.Place(x + tw, base_, Math.Max(1f, w - tw));
        }
    }
}
