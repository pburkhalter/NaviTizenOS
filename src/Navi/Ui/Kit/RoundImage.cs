using System;
// NUI's View has a nested FocusDirection of its own (its focus manager's): Android's directions by an alias.
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
    /// <summary>
    /// A picture with the design's rounded corners at exactly its size (Android's RoundImage): decoded at w × h (ScaleToFill
    /// crops the centre) through an alpha mask of that size, or the design's placeholder (a gradient, already rounded)
    /// while there is none. A file is set only when it changes.
    /// </summary>
    sealed class RoundImage : ImageView
    {
        int w, h;
        float radius;
        uint phFrom, phTo;
        string file, shown;
        /// <summary>Which side of a wider picture stays (0.5: the middle, DALi's own crop); whether a window is set (PixelArea).</summary>
        float alignX = 0.5f;
        bool windowed;
        /// <summary>Counts what was asked to show: only the latest answer of <see cref="Shapes.Get"/> sets the picture.</summary>
        int asked;
        /// <summary>The picture set on the view (not the placeholder), and the one DALi reported ready (<see cref="OnReady"/>).</summary>
        string showing, readyFile;
        Action onReady;

        public RoundImage() { Ui.TopLeftPlaced(this); }

        /// <summary>
        /// Once its picture is decoded and shown (DALi's ResourceReady, a failed load too; Start waits for it before the
        /// fairy comes). Only the views that ask listen: a grid's cells do not.
        /// </summary>
        public Action OnReady
        {
            set
            {
                if (onReady == null) ResourceReady += (s, e) => Ui.Safe("picture ready", Decoded);
                onReady = value;
            }
        }

        /// <summary>Its picture is decoded and shown, or it has none (the placeholder needs no wait). With <see cref="OnReady"/> only.</summary>
        public bool Ready => file == null || readyFile == file;

        void Decoded()
        {
            if (showing == null || readyFile == showing) return;
            readyFile = showing;
            onReady?.Invoke();
        }

        /// <summary>The picture's size, corners and placeholder colours (Android's placeholder gradient top-left → bottom-right).</summary>
        public void Shape(int w, int h, float radius, uint placeholderFrom, uint placeholderTo)
        {
            if (w == this.w && h == this.h && radius == this.radius && phFrom == placeholderFrom && phTo == placeholderTo) return;
            this.w = w;
            this.h = h;
            this.radius = radius;
            phFrom = placeholderFrom;
            phTo = placeholderTo;
            Size2D = new Size2D(Math.Max(1, w), Math.Max(1, h));
            shown = null;
            Apply();
        }

        /// <summary>A local file (null: the placeholder).</summary>
        public void Set(string localFile)
        {
            file = localFile;
            Apply();
        }

        /// <summary>
        /// A local file (null: the placeholder) of which a wider picture keeps the side [align] (0 its left edge, 0.5 its
        /// middle, 1 its right edge; Android's Images.load alignX, 946da06).
        /// </summary>
        public void Set(string localFile, float align)
        {
            alignX = align;
            Set(localFile);
        }

        /// <summary>
        /// The placeholder or the picture through its mask. Tizen: the mask and the placeholder are shapes of this size
        /// (<see cref="Shapes"/>): known in this run at once, else from the disk (or baked) on a worker first.
        /// </summary>
        void Apply()
        {
            if (w <= 0 || h <= 0) return;
            var key = file == null ? "" : file + "@" + alignX;
            if (key == shown) return;
            shown = key;
            int pw = w, ph = h, ask = ++asked;
            float r = radius;
            uint from = phFrom, to = phTo;
            var f = file;
            float align = alignX;
            bake?.Cancel();
            bake = null;
            if (f == null) Shapes.Get(() => from == to ? Basics.Flat(pw, ph, r, from) : Basics.Diagonal(pw, ph, r, from, to), url => Show(ask, url, null));
            else if (RoundPictures.On)
            {
                // The corners baked into a picture of exactly this size on a worker: DALi decodes a small PNG, no mask.
                bake = RoundPictures.Get(f, pw, ph, r, align, baked =>
                {
                    if (ask != asked || !HasBody()) return;
                    bake = null;
                    if (baked != null) ShowBaked(ask, baked, f);
                    else Masked(ask, f, pw, ph, r, align);
                });
            }
            else Masked(ask, f, pw, ph, r, align);
        }

        /// <summary>The request for the baked picture under way (cancelled by the next <see cref="Apply"/>).</summary>
        RoundPictures.Request bake;

        /// <summary>DALi's alpha mask over [f] (config `debug.pictureMask`, or a picture that could not be baked).</summary>
        void Masked(int ask, string f, int pw, int ph, float r, float align)
        {
            if (align != 0.5f) Shapes.Get(() => Shapes.Window(f, pw, ph, r, align), mask => Show(ask, f, mask, align));
            else Shapes.Get(() => Basics.Mask(pw, ph, r), mask => Show(ask, f, mask));
        }

        /// <summary>The baked picture [file] of [source]: exactly the view's size, rounded; nothing for DALi to scale or mask.</summary>
        void ShowBaked(int ask, string file, string source)
        {
            if (ask != asked || !HasBody()) return;
            var map = new PropertyMap();
            map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.Image));
            map.Add(ImageVisualProperty.URL, new PropertyValue(file));
            map.Add(ImageVisualProperty.DesiredWidth, new PropertyValue(w));
            map.Add(ImageVisualProperty.DesiredHeight, new PropertyValue(h));
            showing = source;
            Image = map;
            if (windowed)
            {
                PixelArea = new RelativeVector4(0f, 0f, 1f, 1f);
                windowed = false;
            }
            if (onReady != null && IsResourceReady()) Decoded();
        }

        /// <summary>[url] (through [mask] when it is a picture), unless another picture or size came meanwhile.</summary>
        void Show(int ask, string url, string mask, float align = 0.5f)
        {
            if (ask != asked || !HasBody()) return;
            // A window into a wider picture (Shapes.Window): decoded whole at the height, the window shown by its pixel area.
            var (iw, ih) = mask != null && align != 0.5f ? ImageHeader.Cached(url) : (0, 0);
            int fw = Shapes.WindowWidth(iw, ih, w, h);
            var map = new PropertyMap();
            map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.Image));
            map.Add(ImageVisualProperty.URL, new PropertyValue(url));
            if (mask != null)
            {
                map.Add(ImageVisualProperty.DesiredWidth, new PropertyValue(fw));
                map.Add(ImageVisualProperty.DesiredHeight, new PropertyValue(h));
                map.Add(ImageVisualProperty.FittingMode, new PropertyValue((int)FittingModeType.ScaleToFill));
                map.Add(ImageVisualProperty.AlphaMaskURL, new PropertyValue(mask));
                // DALi masks the decoded picture on its loader thread; the mask is scaled to the picture (half-size masks).
                map.Add(ImageVisualProperty.CropToMask, new PropertyValue(false));
            }
            showing = mask != null ? url : null;
            Image = map;
            if (fw > w)
            {
                PixelArea = new RelativeVector4((float)Shapes.WindowX(fw, w, align) / fw, 0f, (float)w / fw, 1f);
                windowed = true;
            }
            else if (windowed)
            {
                PixelArea = new RelativeVector4(0f, 0f, 1f, 1f);
                windowed = false;
            }
            // A texture DALi had already may be ready before a signal comes.
            if (onReady != null && IsResourceReady()) Decoded();
        }
    }
}
