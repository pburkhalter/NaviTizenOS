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
        /// The placeholder or the picture through its mask. Tizen: the mask and the placeholder are shapes of this size
        /// (<see cref="Shapes"/>): known in this run at once, else from the disk (or baked) on a worker first.
        /// </summary>
        void Apply()
        {
            if (w <= 0 || h <= 0) return;
            var key = file ?? "";
            if (key == shown) return;
            shown = key;
            int pw = w, ph = h, ask = ++asked;
            float r = radius;
            uint from = phFrom, to = phTo;
            var f = file;
            if (f == null) Shapes.Get(() => from == to ? Basics.Flat(pw, ph, r, from) : Basics.Diagonal(pw, ph, r, from, to), url => Show(ask, url, null));
            else Shapes.Get(() => Basics.Mask(pw, ph, r), mask => Show(ask, f, mask));
        }

        /// <summary>[url] (through [mask] when it is a picture), unless another picture or size came meanwhile.</summary>
        void Show(int ask, string url, string mask)
        {
            if (ask != asked || !HasBody()) return;
            var map = new PropertyMap();
            map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.Image));
            map.Add(ImageVisualProperty.URL, new PropertyValue(url));
            if (mask != null)
            {
                map.Add(ImageVisualProperty.DesiredWidth, new PropertyValue(w));
                map.Add(ImageVisualProperty.DesiredHeight, new PropertyValue(h));
                map.Add(ImageVisualProperty.FittingMode, new PropertyValue((int)FittingModeType.ScaleToFill));
                map.Add(ImageVisualProperty.AlphaMaskURL, new PropertyValue(mask));
                // DALi masks the decoded picture on its loader thread; the mask is scaled to the picture (half-size masks).
                map.Add(ImageVisualProperty.CropToMask, new PropertyValue(false));
            }
            showing = mask != null ? url : null;
            Image = map;
            // A texture DALi had already may be ready before a signal comes.
            if (onReady != null && IsResourceReady()) Decoded();
        }
    }
}
