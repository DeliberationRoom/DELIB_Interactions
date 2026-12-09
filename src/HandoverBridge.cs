using System;
using System.Linq;
using System.Reflection;
using LSPD_First_Response.Mod.API;
using Rage;

namespace DELIB_Interactions
{
    /// <summary>
    /// Optional link to the Police Computer's pending citations/warnings (PoliceComputer.HandoverApi), found by
    /// reflection like K9Bridge, so neither plugin needs the other. "Hand Citation"/"Hand Warning" only show when the
    /// Police Computer has one waiting for the targeted ped. Re-resolves every 5 seconds while it is missing.
    /// </summary>
    internal static class HandoverBridge
    {
        private static Func<Ped, string> _getPending;
        private static Func<Ped, string> _getName;
        private static Func<Ped, bool> _markDelivered;
        private static int _lastResolveTick;
        private static bool _resolvedOnce;
        private static bool _loggedMissing;
        private const int RetryMs = 5000;

        private static bool Resolve()
        {
            if (_getPending != null) return true;
            if (_resolvedOnce && unchecked(Environment.TickCount - _lastResolveTick) < RetryMs) return false;
            _resolvedOnce = true;
            _lastResolveTick = Environment.TickCount;
            try
            {
                Assembly asm = null;
                try
                {
                    asm = Functions.GetAllUserPlugins().LastOrDefault(a => a != null &&
                        string.Equals(a.GetName().Name, "PoliceComputer", StringComparison.OrdinalIgnoreCase));
                }
                catch { }
                if (asm == null)
                {
                    asm = AppDomain.CurrentDomain.GetAssemblies().LastOrDefault(a => a != null &&
                        string.Equals(a.GetName().Name, "PoliceComputer", StringComparison.OrdinalIgnoreCase));
                }
                Type api = asm == null ? null : asm.GetType("PoliceComputer.HandoverApi", false);
                if (api == null)
                {
                    if (!_loggedMissing) { _loggedMissing = true; Game.LogTrivial("[DELIB_Interactions] Police Computer HandoverApi not found; Hand Citation/Warning hidden."); }
                    return false;
                }
                const BindingFlags F = BindingFlags.Public | BindingFlags.Static;
                MethodInfo get = api.GetMethod("GetPending", F, null, new[] { typeof(Ped) }, null);
                MethodInfo name = api.GetMethod("GetPendingName", F, null, new[] { typeof(Ped) }, null);
                MethodInfo mark = api.GetMethod("MarkDelivered", F, null, new[] { typeof(Ped) }, null);
                if (get == null || mark == null || get.ReturnType != typeof(string) || mark.ReturnType != typeof(bool))
                {
                    Game.LogTrivial("[DELIB_Interactions] Police Computer HandoverApi is missing methods; Hand Citation/Warning hidden.");
                    return false;
                }
                _markDelivered = (Func<Ped, bool>)Delegate.CreateDelegate(typeof(Func<Ped, bool>), mark);
                if (name != null && name.ReturnType == typeof(string)) _getName = (Func<Ped, string>)Delegate.CreateDelegate(typeof(Func<Ped, string>), name);
                _getPending = (Func<Ped, string>)Delegate.CreateDelegate(typeof(Func<Ped, string>), get);
                Game.LogTrivial("[DELIB_Interactions] linked to Police Computer HandoverApi (Hand Citation/Warning).");
                return true;
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] Police Computer handover link failed: " + ex.GetType().Name + ": " + ex.Message);
                _getPending = null;
                return false;
            }
        }

        /// <summary>"Citation", "Warning" or null.</summary>
        internal static string Pending(Ped ped)
        {
            if (ped == null || !ped.Exists() || !Resolve()) return null;
            try { return _getPending(ped); }
            catch { return null; }
        }

        internal static string Name(Ped ped)
        {
            if (_getName == null || ped == null || !ped.Exists()) return null;
            try { return _getName(ped); }
            catch { return null; }
        }

        internal static bool MarkDelivered(Ped ped)
        {
            if (ped == null || !Resolve()) return false;
            try { return _markDelivered(ped); }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] MarkDelivered failed: " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }
    }
}
