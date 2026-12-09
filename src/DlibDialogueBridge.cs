using System;
using System.Linq;
using System.Reflection;
using LSPD_First_Response.Mod.API;
using Rage;

namespace DELIB_Interactions
{
    /// <summary>
    /// Optional link to DLIB_callouts' conversations (DLIB_callouts.API.DialogueApi), found by reflection like
    /// K9Bridge, so neither plugin needs the other. "Talk" only shows when DLIB has a conversation for the ped.
    /// Re-resolves every 5 seconds while DLIB is missing.
    /// </summary>
    internal static class DlibDialogueBridge
    {
        private static Func<Ped, bool> _hasDialogue;
        private static Func<Ped, bool> _startDialogue;
        private static Func<Ped, string, bool> _notifyHandover;
        private static int _lastResolveTick;
        private static bool _resolvedOnce;
        private static bool _loggedMissing;
        private const int RetryMs = 5000;

        private static bool Resolve()
        {
            if (_hasDialogue != null) return true;
            if (_resolvedOnce && unchecked(Environment.TickCount - _lastResolveTick) < RetryMs) return false;
            _resolvedOnce = true;
            _lastResolveTick = Environment.TickCount;
            try
            {
                Assembly asm = null;
                try
                {
                    asm = Functions.GetAllUserPlugins().LastOrDefault(a => a != null &&
                        string.Equals(a.GetName().Name, "DLIB_callouts", StringComparison.OrdinalIgnoreCase));
                }
                catch { }
                if (asm == null)
                {
                    asm = AppDomain.CurrentDomain.GetAssemblies().LastOrDefault(a => a != null &&
                        string.Equals(a.GetName().Name, "DLIB_callouts", StringComparison.OrdinalIgnoreCase));
                }
                if (asm == null)
                {
                    if (!_loggedMissing) { _loggedMissing = true; Game.LogTrivial("[DELIB_Interactions] DLIB_callouts not found; Talk hidden."); }
                    return false;
                }
                Type api = asm.GetType("DLIB_callouts.API.DialogueApi", false);
                if (api == null)
                {
                    if (!_loggedMissing) { _loggedMissing = true; Game.LogTrivial("[DELIB_Interactions] DLIB_callouts has no DialogueApi (update DLIB_callouts); Talk hidden."); }
                    return false;
                }
                const BindingFlags F = BindingFlags.Public | BindingFlags.Static;
                MethodInfo has = api.GetMethod("HasDialogue", F, null, new[] { typeof(Ped) }, null);
                MethodInfo start = api.GetMethod("StartDialogue", F, null, new[] { typeof(Ped) }, null);
                if (has == null || start == null || has.ReturnType != typeof(bool) || start.ReturnType != typeof(bool))
                {
                    Game.LogTrivial("[DELIB_Interactions] DLIB_callouts DialogueApi is missing methods; Talk hidden.");
                    return false;
                }
                _startDialogue = (Func<Ped, bool>)Delegate.CreateDelegate(typeof(Func<Ped, bool>), start);
                // Optional (newer DLIB): tell a callout that a citation/warning was handed to its ped.
                MethodInfo handed = api.GetMethod("NotifyHandover", F, null, new[] { typeof(Ped), typeof(string) }, null);
                if (handed != null && handed.ReturnType == typeof(bool))
                    _notifyHandover = (Func<Ped, string, bool>)Delegate.CreateDelegate(typeof(Func<Ped, string, bool>), handed);
                _hasDialogue = (Func<Ped, bool>)Delegate.CreateDelegate(typeof(Func<Ped, bool>), has);
                Game.LogTrivial("[DELIB_Interactions] linked to DLIB_callouts DialogueApi (Talk).");
                return true;
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] DLIB_callouts link failed: " + ex.GetType().Name + ": " + ex.Message);
                _hasDialogue = null;
                return false;
            }
        }

        internal static bool HasDialogue(Ped ped)
        {
            if (ped == null || !ped.Exists() || !Resolve()) return false;
            try { return _hasDialogue(ped); }
            catch { return false; }
        }

        /// <summary>True if DLIB opened the conversation.</summary>
        internal static bool StartDialogue(Ped ped)
        {
            if (ped == null || !ped.Exists() || !Resolve()) return false;
            try { return _startDialogue(ped); }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] Talk failed: " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        /// <summary>Tells DLIB that a "Citation"/"Warning" was handed to this ped. True if a DLIB callout reacted.</summary>
        internal static bool NotifyHandover(Ped ped, string type)
        {
            if (ped == null || !ped.Exists() || !Resolve() || _notifyHandover == null) return false;
            try { return _notifyHandover(ped, type); }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] DLIB NotifyHandover failed: " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        internal static string Status()
        {
            return _hasDialogue != null ? "DLIB Talk linked" : "DLIB Talk not linked";
        }
    }
}
