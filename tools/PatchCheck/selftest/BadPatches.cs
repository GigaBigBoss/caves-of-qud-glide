using ConsoleLib.Console;
using HarmonyLib;
using XRL.Core;

namespace BadPatches
{
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.ProcessBufferExtra))]
    public static class WrongParamName
    {
        static void Prefix(IScreenBufferExtra buffer) { }
    }

    [HarmonyPatch(typeof(XRLCore), "RenderBaseToBufferX")]
    public static class MissingMethod
    {
        static void Prefix() { }
    }

    [HarmonyPatch(typeof(LetterboxCamera), nameof(LetterboxCamera.OnUpdate))]
    public static class ResultOnVoid
    {
        static void Postfix(object __result) { }
    }

    [HarmonyPatch(typeof(XRLCore), nameof(XRLCore.RenderBase))]
    public static class InstanceOnStaticWrongType
    {
        static void Prefix(GameManager __instance) { }
    }

    [HarmonyPatch(typeof(ImposterManager), nameof(ImposterManager.getImposterUpdateFrame))]
    public static class InstanceOnStatic
    {
        static void Postfix(object __instance) { }
    }
}
