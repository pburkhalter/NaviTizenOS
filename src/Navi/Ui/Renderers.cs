using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi
{
    /// <summary>
    /// A view's renderer as NUI hands it out on every TV. TizenFX API 5 (the Q60R's Tizen 5.0) wraps only renderers NUI
    /// made itself: <see cref="View.GetRendererAt"/> asks its registry for the managed object of the native renderer and
    /// returns null for one DALi made (a picture's image visual), so the fairy's blending threw a NullReferenceException
    /// there (2026-11-28) and she was drawn with DALi's normal blending. API 6 and later wrap such a renderer in a new handle
    /// (the Frame). For API 5 this does what they do: the native call behind GetRendererAt (<c>NDalicPINVOKE</c>), the
    /// view's own handle (<c>View.getCPtr</c>) and the renderer's handle constructor (it owns the copy and deletes it on
    /// Dispose), all internal to TizenFX and so reached by reflection; looked up once. UI thread.
    /// </summary>
    static class Renderers
    {
        static readonly MethodInfo handleOf = typeof(View).GetMethod("getCPtr", BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(View) }, null);
        static readonly MethodInfo nativeAt = typeof(View).Assembly.GetType("Tizen.NUI.NDalicPINVOKE")
            ?.GetMethod("Actor_GetRendererAt", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        static readonly ConstructorInfo wrap = typeof(Renderer).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(IntPtr), typeof(bool) }, null);

        /// <summary>
        /// [v]'s renderer [index] (dispose it), null when it has none; [api5]: it came through API 5's way. Throws when NUI
        /// has neither way (its internals changed): the caller notes it.
        /// </summary>
        public static Renderer At(View v, uint index, out bool api5)
        {
            api5 = false;
            if (index >= v.RendererCount) return null;
            var r = v.GetRendererAt(index);
            if (r != null) return r;
            if (handleOf == null || nativeAt == null || wrap == null)
                throw new MissingMemberException("NUI hands out no renderer it did not make, and its internals for one are missing");
            var actor = (HandleRef)handleOf.Invoke(null, new object[] { v });
            var native = (IntPtr)nativeAt.Invoke(null, new object[] { actor, index });
            if (native == IntPtr.Zero) return null;
            api5 = true;
            return (Renderer)wrap.Invoke(new object[] { native, true });
        }
    }
}
