using System;
using System.Collections.Concurrent;
using System.IO;
using Navi.Preview;

namespace Tizen.NUI.BaseComponents
{
    /// <summary>
    /// An image view. Set by URL (ResourceUrl, the constructor) it reads back that URL and an empty Image map; set by a
    /// property map (Image) it reads back a copy of the map and an empty ResourceUrl, as DALi's ImageView does. Its
    /// natural size is the desired size of the map, else the picture's own size (a 9-patch without its guide pixels).
    /// Nothing is decoded: tools/shot.py draws the files. ResourceReady comes like DALi's: once per picture set, on a
    /// later turn of the UI thread while the view is on the window (also when the file is missing: DALi reports a
    /// failed load through the same signal); IsResourceReady() is true from then until another picture is set. Its picture's
    /// renderer comes with the load (before ResourceReady, as DALi's visual adds it) and goes with another picture or the
    /// window (a new one then has DALi's default blending again).
    /// </summary>
    public class ImageView : View
    {
        string url = "";
        PropertyMap map;
        bool ready;
        int loads;

        public ImageView()
        {
            AddedToWindow += (s, e) => Load();
            RemovedFromWindow += (s, e) => renderers.Clear();
        }
        public ImageView(string url) : this() { ResourceUrl = url; }

        public event EventHandler<ResourceReadyEventArgs> ResourceReady;

        public class ResourceReadyEventArgs : EventArgs
        {
            public View View { get; set; }
        }

        public bool IsResourceReady() { Use("IsResourceReady"); return ready; }

        /// <summary>A picture was set or the view came onto the window: it is "loaded" on a later turn.</summary>
        void Load()
        {
            ready = false;
            renderers.Clear();
            if (!OnWindow || url.Length == 0 && map == null) return;
            int n = ++loads;
            MainLoop.Post(() =>
            {
                if (disposed || n != loads || !OnWindow) return;
                ready = true;
                renderers.Add(new Renderer.State());
                ResourceReady?.Invoke(this, new ResourceReadyEventArgs { View = this });
            });
        }

        public string ResourceUrl
        {
            get { Use("ResourceUrl"); return url; }
            set { Use("ResourceUrl"); url = value ?? ""; map = null; if (url.Length > 0) Work.Pictures++; Changed(); }
        }

        public PropertyMap Image
        {
            get { Use("Image"); return map == null ? new PropertyMap() : new PropertyMap(map); }
            set { Use("Image"); map = value == null ? null : new PropertyMap(value); url = ""; if (map != null) Work.Pictures++; Changed(); }
        }

        public void SetImage(string url) => ResourceUrl = url;

        RelativeVector4 pixelArea = new RelativeVector4(0f, 0f, 1f, 1f);

        /// <summary>The part of the picture shown (fractions: x, y, width, height); an animatable uniform on the TV.</summary>
        public RelativeVector4 PixelArea
        {
            get { Use("PixelArea"); return new RelativeVector4(pixelArea.X, pixelArea.Y, pixelArea.Z, pixelArea.W); }
            set { Use("PixelArea"); pixelArea = value == null ? new RelativeVector4(0f, 0f, 1f, 1f) : new RelativeVector4(value.X, value.Y, value.Z, value.W); }
        }

        void Changed() { if (OnWindow) Stage.MarkDirty(); Load(); }

        internal override (float w, float h) NaturalSizeOf()
        {
            string file = url;
            if (map != null)
            {
                int dw = 0, dh = 0;
                map.Find(ImageVisualProperty.DesiredWidth)?.Get(out dw);
                map.Find(ImageVisualProperty.DesiredHeight)?.Get(out dh);
                if (dw > 0 && dh > 0) return (dw, dh);
                map.Find(ImageVisualProperty.URL)?.Get(out file);
            }
            return ImageInfo.Size(file);
        }

        public static ImageView DownCast(BaseHandle handle) => handle as ImageView;
    }

    /// <summary>
    /// A text label. Measures with the stand-in font (Navi.Preview.Font): natural width = the kerned advance of the
    /// widest line rounded up to whole pixels, height = lines × FreeType's line height; GetHeightForWidth wraps
    /// multi-line text at word boundaries. Defaults like DALi: Ellipsis on, alignment Begin/Top, single line.
    /// </summary>
    public class TextLabel : View
    {
        string text = "";
        float pixelSize = 24f; // assumed default (the TV theme's point size is not known); the app always sets one
        Color textColor = new Color(0, 0, 0, 1);
        PropertyMap fontStyle = new PropertyMap();
        string fontFamily = "";
        bool multiLine, ellipsis = true;
        float lineSpacing;
        HorizontalAlignment halign = HorizontalAlignment.Begin;
        VerticalAlignment valign = VerticalAlignment.Top;

        public TextLabel() { Work.Labels++; }
        public TextLabel(string text) : this() { Text = text; }

        public string Text
        {
            get { Use("Text"); return text; }
            set { Use("Text"); var t = value ?? ""; if (t != text) Work.Texts++; text = t; Changed(); }
        }

        public float PixelSize
        {
            get { Use("PixelSize"); return pixelSize; }
            set { Use("PixelSize"); pixelSize = value; Changed(); }
        }

        public Color TextColor
        {
            get { Use("TextColor"); return new Color(textColor.R, textColor.G, textColor.B, textColor.A); }
            set { Use("TextColor"); textColor = new Color(value.R, value.G, value.B, value.A); }
        }

        /// <summary>DALi keeps the style as weight/width/slant strings and returns them as a map ("weight": "bold").</summary>
        public PropertyMap FontStyle
        {
            get { Use("FontStyle"); return new PropertyMap(fontStyle); }
            set { Use("FontStyle"); fontStyle = value == null ? new PropertyMap() : new PropertyMap(value); Changed(); }
        }

        public string FontFamily { get { Use("FontFamily"); return fontFamily; } set { Use("FontFamily"); fontFamily = value ?? ""; Changed(); } }
        public bool MultiLine { get { Use("MultiLine"); return multiLine; } set { Use("MultiLine"); multiLine = value; Changed(); } }
        public bool Ellipsis { get { Use("Ellipsis"); return ellipsis; } set { Use("Ellipsis"); ellipsis = value; } }
        public float LineSpacing { get { Use("LineSpacing"); return lineSpacing; } set { Use("LineSpacing"); lineSpacing = value; Changed(); } }
        public HorizontalAlignment HorizontalAlignment { get { Use("HorizontalAlignment"); return halign; } set { Use("HorizontalAlignment"); halign = value; } }
        public VerticalAlignment VerticalAlignment { get { Use("VerticalAlignment"); return valign; } set { Use("VerticalAlignment"); valign = value; } }

        PropertyMap outline = new PropertyMap(), shadow = new PropertyMap();

        /// <summary>The text's outline ("color", "width"); kept as given (the shot does not draw it).</summary>
        public PropertyMap Outline { get { Use("Outline"); return new PropertyMap(outline); } set { Use("Outline"); outline = value == null ? new PropertyMap() : new PropertyMap(value); Changed(); } }

        /// <summary>The text's drop shadow ("color", "offset", "blurRadius"); kept as given (the shot does not draw it).</summary>
        public PropertyMap Shadow { get { Use("Shadow"); return new PropertyMap(shadow); } set { Use("Shadow"); shadow = value == null ? new PropertyMap() : new PropertyMap(value); Changed(); } }

        void Changed() { if (OnWindow) Stage.MarkDirty(); }

        /// <summary>The weight the style names (DALi's names), 400 when none.</summary>
        int Weight()
        {
            string w = null;
            fontStyle.Find(-1, "weight")?.Get(out w);
            switch ((w ?? "").ToLowerInvariant())
            {
                case "thin": return 100;
                case "ultralight": case "extralight": return 200;
                case "light": return 300;
                case "demilight": case "semilight": return 350;
                case "book": return 380;
                case "medium": return 500;
                case "demibold": case "semibold": return 600;
                case "bold": return 700;
                case "ultrabold": case "extrabold": return 800;
                case "black": case "heavy": case "extrablack": return 900;
                default: return 400;
            }
        }

        float Line() => Font.Default.LineHeight(pixelSize) + lineSpacing;

        internal override (float w, float h) NaturalSizeOf()
        {
            var f = Font.Default;
            if (text.Length == 0) return (0f, Line());
            if (!multiLine) return ((float)Math.Ceiling(f.Width(text.Replace("\n", " "), pixelSize, Weight())), Line());
            int lines = text.Split('\n').Length;
            return ((float)Math.Ceiling(f.WidestLine(text, pixelSize, Weight())), lines * Line());
        }

        internal override float HeightForWidthOf(float width)
        {
            if (!multiLine || text.Length == 0) return Line();
            return Font.Default.Lines(text, pixelSize, Weight(), width) * Line();
        }

        public static TextLabel DownCast(BaseHandle handle) => handle as TextLabel;
    }
}

namespace Navi.Preview
{
    /// <summary>The pixel size of a PNG or JPEG from its header (a 9-patch without its 1-pixel guides); cached by path.</summary>
    internal static class ImageInfo
    {
        static readonly ConcurrentDictionary<string, (float, float)> sizes = new ConcurrentDictionary<string, (float, float)>();

        public static (float w, float h) Size(string file)
        {
            if (string.IsNullOrEmpty(file) || file.StartsWith("http")) return (0, 0);
            return sizes.GetOrAdd(file, Read);
        }

        static (float, float) Read(string file)
        {
            try
            {
                var b = new byte[64 * 1024];
                int n;
                using (var s = File.OpenRead(file)) n = s.Read(b, 0, b.Length);
                if (n > 24 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G')
                {
                    int w = (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19], h = (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23];
                    return file.EndsWith(".9.png") ? (w - 2, h - 2) : (w, h);
                }
                if (n > 4 && b[0] == 0xFF && b[1] == 0xD8)
                {
                    for (int i = 2; i + 9 < n;)
                    {
                        if (b[i] != 0xFF) { i++; continue; }
                        int m = b[i + 1], len = (b[i + 2] << 8) | b[i + 3];
                        if (m >= 0xC0 && m <= 0xCF && m != 0xC4 && m != 0xC8 && m != 0xCC)
                            return ((b[i + 7] << 8) | b[i + 8], (b[i + 5] << 8) | b[i + 6]);
                        i += 2 + len;
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return (0, 0);
        }
    }
}
