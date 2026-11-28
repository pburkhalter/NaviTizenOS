using System;
using System.Runtime.InteropServices;

namespace Tizen.NUI
{
    /// <summary>
    /// A renderer of a view (DALi's Renderer): only its blending, which the fairy sets (src/Navi/Fairy/Fairy.cs) and the
    /// scene export reads. A handle: API 5's internal way (<see cref="NDalicPINVOKE.Actor_GetRendererAt"/> and the handle
    /// constructor) wraps the view's same renderer again each time. The values are DALi's ints (BlendMode OFF 0, AUTO 1, ON 2; BlendFactor ZERO 0, ONE 1, then GL's values:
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

        /// <summary>API 5's handle constructor (internal there too) for a native renderer: here a handle to its state.</summary>
        internal Renderer(IntPtr cPtr, bool cMemoryOwn)
        {
            var h = GCHandle.FromIntPtr(cPtr);
            state = (State)h.Target;
            h.Free();
        }

        public int BlendMode { get => state.Mode; set => state.Mode = value; }
        public int BlendFactorSrcRgb { get => state.SrcRgb; set => state.SrcRgb = value; }
        public int BlendFactorDestRgb { get => state.DestRgb; set => state.DestRgb = value; }
        public int BlendFactorSrcAlpha { get => state.SrcAlpha; set => state.SrcAlpha = value; }
        public int BlendFactorDestAlpha { get => state.DestAlpha; set => state.DestAlpha = value; }
        public bool BlendPreMultipliedAlpha { get => state.PreMultiplied; set => state.PreMultiplied = value; }
    }

    /// <summary>
    /// API 5's internal P/Invoke class (NDalicPINVOKE, libdali-csharp-binder): only the call behind
    /// View.GetRendererAt, which Navi's Renderers.At takes when API 5 hands out no renderer. Internal: not in SurfaceCheck.
    /// </summary>
    internal static class NDalicPINVOKE
    {
        public static IntPtr Actor_GetRendererAt(HandleRef jarg1, uint jarg2) =>
            ((BaseComponents.View)jarg1.Wrapper).NativeRendererAt(jarg2);
    }
}
