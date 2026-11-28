namespace Tizen.NUI
{
    /// <summary>
    /// A renderer of a view (DALi's Renderer): only its blending, which the fairy sets (src/Navi/Fairy/Fairy.cs) and the
    /// scene export reads. A handle: each <see cref="BaseComponents.View.GetRendererAt"/> wraps the view's same renderer
    /// again. The values are DALi's ints (BlendMode OFF 0, AUTO 1, ON 2; BlendFactor ZERO 0, ONE 1, then GL's values:
    /// SRC_ALPHA 0x0302, ONE_MINUS_SRC_ALPHA 0x0303 …); a loaded picture starts with DALi's premultiplied defaults
    /// (AUTO; ONE, ONE_MINUS_SRC_ALPHA, ONE, ONE_MINUS_SRC_ALPHA: read on the Frame, Tizen 8, 2026-11-27), as its image
    /// visual premultiplies on load.
    /// </summary>
    public class Renderer : Animatable
    {
        internal sealed class State
        {
            internal int Mode = 1, SrcRgb = 1, DestRgb = 0x0303, SrcAlpha = 1, DestAlpha = 0x0303;
            internal bool PreMultiplied = true;
        }

        readonly State state;

        internal Renderer(State state) { this.state = state; }

        public int BlendMode { get => state.Mode; set => state.Mode = value; }
        public int BlendFactorSrcRgb { get => state.SrcRgb; set => state.SrcRgb = value; }
        public int BlendFactorDestRgb { get => state.DestRgb; set => state.DestRgb = value; }
        public int BlendFactorSrcAlpha { get => state.SrcAlpha; set => state.SrcAlpha = value; }
        public int BlendFactorDestAlpha { get => state.DestAlpha; set => state.DestAlpha = value; }
        public bool BlendPreMultipliedAlpha { get => state.PreMultiplied; set => state.PreMultiplied = value; }
    }
}
