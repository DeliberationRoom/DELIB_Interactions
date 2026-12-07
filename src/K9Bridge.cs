using System;
using System.Linq;
using System.Reflection;
using LSPD_First_Response.Mod.API;
using Rage;

namespace DELIB_Interactions
{
    /// <summary>
    /// Optional link to DELIB_K9 (DELIB_K9.K9Api) found by reflection, so neither plugin needs
    /// the other installed. Re-resolves every 5 seconds while K9 is missing.
    /// </summary>
    internal static class K9Bridge
    {
        private static Func<Entity, bool> _canSniff;
        private static Func<Ped, bool> _sniffPed;
        private static Func<Vehicle, bool> _sniffVehicle;
        private static int _lastResolveTick;
        private static bool _resolvedOnce;
        private static bool _loggedMissing;
        private const int RetryMs = 5000;

        internal static bool IsAvailable { get { return Resolve(); } }

        private static bool Resolve()
        {
            if (_canSniff != null) return true;
            if (_resolvedOnce && unchecked(Environment.TickCount - _lastResolveTick) < RetryMs) return false;
            _resolvedOnce = true;
            _lastResolveTick = Environment.TickCount;
            try
            {
                Assembly asm = null;
                try
                {
                    asm = Functions.GetAllUserPlugins().LastOrDefault(a => a != null &&
                        string.Equals(a.GetName().Name, "DELIB_K9", StringComparison.OrdinalIgnoreCase));
                }
                catch { }
                if (asm == null)
                {
                    asm = AppDomain.CurrentDomain.GetAssemblies().LastOrDefault(a => a != null &&
                        string.Equals(a.GetName().Name, "DELIB_K9", StringComparison.OrdinalIgnoreCase));
                }
                if (asm == null)
                {
                    if (!_loggedMissing) { _loggedMissing = true; Game.LogTrivial("[DELIB_Interactions] DELIB_K9 not found; K9 Sniff hidden."); }
                    return false;
                }
                Type api = asm.GetType("DELIB_K9.K9Api", false);
                if (api == null) return false;
                MethodInfo can = api.GetMethod("CanSniff", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Entity) }, null);
                MethodInfo ped = api.GetMethod("SniffPed", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Ped) }, null);
                MethodInfo veh = api.GetMethod("SniffVehicle", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Vehicle) }, null);
                if (can == null || ped == null || veh == null)
                {
                    Game.LogTrivial("[DELIB_Interactions] DELIB_K9 found but K9Api is missing methods; K9 Sniff hidden.");
                    return false;
                }
                _sniffPed = (Func<Ped, bool>)Delegate.CreateDelegate(typeof(Func<Ped, bool>), ped);
                _sniffVehicle = (Func<Vehicle, bool>)Delegate.CreateDelegate(typeof(Func<Vehicle, bool>), veh);
                _canSniff = (Func<Entity, bool>)Delegate.CreateDelegate(typeof(Func<Entity, bool>), can);
                Game.LogTrivial("[DELIB_Interactions] linked to DELIB_K9 K9Api.");
                return true;
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] DELIB_K9 link failed: " + ex.GetType().Name + ": " + ex.Message);
                _canSniff = null;
                return false;
            }
        }

        internal static bool CanSniff(Entity target)
        {
            if (target == null || !target.Exists() || !Resolve()) return false;
            try { return _canSniff(target); }
            catch { return false; }
        }

        /// <summary>Returns null if DELIB_K9 is not available, otherwise whether the sniff started.</summary>
        internal static bool? SniffPed(Ped ped)
        {
            if (!Resolve()) return null;
            try { return _sniffPed(ped); }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] K9 SniffPed failed: " + ex); return false; }
        }

        internal static bool? SniffVehicle(Vehicle vehicle)
        {
            if (!Resolve()) return null;
            try { return _sniffVehicle(vehicle); }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] K9 SniffVehicle failed: " + ex); return false; }
        }
    }
}