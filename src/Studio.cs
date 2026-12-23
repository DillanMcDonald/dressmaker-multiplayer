using Framework;
using HarmonyLib;
using UnityEngine;

namespace DressmakerVersus
{
    /// <summary>
    /// The photo studio's backdrop and light colour. Each player picks theirs for their dress's photo; the 3D view
    /// shows a dress in its maker's studio, then puts back the viewer's own.
    /// </summary>
    internal static class Studio
    {
        private static PhotoScene Scene => SingletonBehaviour<PhotoScene>.HasInstance ? SingletonBehaviour<PhotoScene>.Instance : null;

        /// <summary>The backdrop and light colour now chosen in the studio, or (-1, -1) if there's no studio.</summary>
        public static (int environment, int light) Current()
        {
            var s = Scene;
            if (s == null) return (-1, -1);
            try
            {
                var t = Traverse.Create(s);
                return (t.Field("_environmentIndex").GetValue<int>(), t.Field("_lightColorIndex").GetValue<int>());
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Studio: couldn't read the backdrop: " + e.Message);
                return (-1, -1);
            }
        }

        /// <summary>Show a backdrop and light colour (values out of range, or -1, leave that one as it is).</summary>
        public static void Apply((int environment, int light) look)
        {
            var s = Scene;
            if (s == null || (look.environment < 0 && look.light < 0)) return;
            try
            {
                var t = Traverse.Create(s);
                if (look.environment >= 0 && s.environments != null && look.environment < s.environments.Count)
                    t.Field("_environmentIndex").SetValue(look.environment);
                var lights = t.Field("lightColors").GetValue<System.Collections.IList>();
                if (look.light >= 0 && lights != null && look.light < lights.Count)
                    t.Field("_lightColorIndex").SetValue(look.light);
                t.Method("UpdateShownEnvironment").GetValue();
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("Studio: couldn't set the backdrop: " + e.Message); }
        }
    }
}
