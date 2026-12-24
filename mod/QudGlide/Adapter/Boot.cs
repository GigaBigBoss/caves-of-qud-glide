using System;
using XRL;
using XRL.Core;

namespace QudGlide.Adapter
{
    [HasModSensitiveStaticCache]
    public static class GlideBoot
    {
        public const string Version = "0.2.0";
        static bool registered;

        [ModSensitiveCacheInit]
        public static void Init()
        {
            try
            {
                if (!registered)
                {
                    registered = true;
                    XRLCore.RegisterAfterRenderCallback(GlideBridge.AfterRender);
                    UnityEngine.Debug.Log("[QudGlide] boot v=" + Version
                        + " arch=" + System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
                        + " hooks=after-render-callback,before-render-event,buffer-extra-pool"
                        + " pool=" + (GlideBridge.PoolAccessible ? "ok" : "MISSING"));
                }
            }
            catch (Exception ex)
            {
                GlideBridge.Fail("Boot.Register", ex);
            }
            try
            {
                GlideRuntime.EnsureCreated();
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.Log("[QudGlide] runtime will be created on first frame (" + ex.GetType().Name + ")");
            }
        }
    }
}
