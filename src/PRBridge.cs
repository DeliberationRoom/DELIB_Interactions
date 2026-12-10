using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using LSPD_First_Response.Mod.API;
using Rage;

namespace DELIB_Interactions
{
    /// <summary>
    /// Thin wrapper around the Policing Redefined public API (PR 1.0.0.5).
    /// Every call into PolicingRedefined.dll lives in a NoInlining method that is only
    /// reached after IsLoaded() returns true, so this plugin still loads (and fails
    /// gracefully) when PR is not installed.
    /// </summary>
    internal static class PRBridge
    {
        private static bool? _loaded;
        private static int _lastCheckTick;
        private const int RecheckMs = 5000;

        internal static bool IsLoaded()
        {
            if (_loaded == true) return true;
            if (_loaded == false && unchecked(Environment.TickCount - _lastCheckTick) < RecheckMs) return false;
            _lastCheckTick = Environment.TickCount;
            try
            {
                _loaded = Functions.GetAllUserPlugins().Any(a => a != null &&
                    string.Equals(a.GetName().Name, "PolicingRedefined", StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                _loaded = false;
            }
            Game.LogTrivial("[DELIB_Interactions] Policing Redefined detected: " + _loaded.Value);
            return _loaded.Value;
        }

        internal static bool IsPedArrested(Ped ped)
        {
            if (ped == null || !ped.Exists()) return false;
            bool lspdfr = false;
            try { lspdfr = Functions.IsPedArrested(ped); } catch { }
            if (lspdfr) return true;
            if (!IsLoaded()) return false;
            try { return PrIsPedArrested(ped); }
            catch (Exception ex) { Log("IsPedArrested", ex); return false; }
        }

        internal static bool IsPedStopped(Ped ped)
        {
            if (!IsLoaded() || ped == null || !ped.Exists()) return false;
            try { return PrIsPedStopped(ped); }
            catch (Exception ex) { Log("IsPedStopped", ex); return false; }
        }

        /// <summary>Hands the ped to PR: PR plays its cuffing animation, marks the ped arrested and raises OnPedArrested.</summary>
        internal static bool Arrest(Ped ped)
        {
            if (!IsLoaded() || ped == null || !ped.Exists()) return false;
            try { PrSetPedAsArrested(ped); return true; }
            catch (Exception ex) { Log("SetPedAsArrested", ex); return false; }
        }

        internal static bool Stop(Ped ped)
        {
            if (!IsLoaded() || ped == null || !ped.Exists()) return false;
            try { PrSetPedAsStopped(ped); return true; }
            catch (Exception ex) { Log("SetPedAsStopped", ex); return false; }
        }

        /// <summary>
        /// PR's generated pat-down items for the ped (contraband, weapons, misc).
        /// Returns null if PR could not be queried.
        /// </summary>
        internal static List<FoundItem> GetPedSearchItems(Ped ped)
        {
            if (!IsLoaded() || ped == null || !ped.Exists()) return null;
            try { return PrGetPedSearchItems(ped); }
            catch (Exception ex) { Log("GetPedSearchItems", ex); return null; }
        }

        /// <summary>True if PR (or LSPDFR) is escorting/grabbing the ped. PedAPI has IsPedGrabbed only — no public StartGrab/Escort.</summary>
        internal static bool IsPedGrabbed(Ped ped)
        {
            if (ped == null || !ped.Exists()) return false;
            try { if (Functions.IsPedBeingGrabbed(ped)) return true; } catch { }
            if (!IsLoaded()) return false;
            try { return PrIsPedGrabbed(ped); }
            catch (Exception ex) { Log("IsPedGrabbed", ex); return false; }
        }

        /// <summary>
        /// Asks PR to uncuff the ped (PR internal: PedStopController.AsStoppedPed(ped).Uncuff(officer)).
        /// PR has no public uncuff API, so this uses reflection and may break on a PR update.
        /// </summary>
        internal static bool Uncuff(Ped ped, Ped officer)
        {
            if (!IsLoaded() || ped == null || !ped.Exists()) return false;
            try { return PrUncuff(ped, officer); }
            catch (Exception ex) { Log("Uncuff", ex); return false; }
        }

        /// <summary>
        /// PR's animated arrest (internal StoppedPed.Arrest(officer, frontCuffs): suspect turns away,
        /// officer cuffing anim, rear-cuff anim and cuffs prop). PR's public SetPedAsArrested skips the
        /// animation. Internal API: may break on a PR update; callers fall back to their own anim.
        /// </summary>
        internal static bool ArrestAnimated(Ped ped, Ped officer)
        {
            if (!IsLoaded() || ped == null || !ped.Exists()) return false;
            try { return PrArrestAnimated(ped, officer); }
            catch (Exception ex) { Log("ArrestAnimated", ex); return false; }
        }

        internal static bool IsPedGettingArrested(Ped ped)
        {
            if (ped == null || !ped.Exists()) return false;
            try { if (Functions.IsPedGettingArrested(ped) || Functions.IsPedBeingCuffed(ped)) return true; } catch { }
            if (!IsLoaded()) return false;
            try { return PrIsPedGettingArrested(ped); }
            catch { return false; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrArrestAnimated(Ped ped, Ped officer)
        {
            const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var asm = typeof(PolicingRedefined.API.PedAPI).Assembly;
            var controller = asm.GetType("PolicingRedefined.Interaction.Modules.PedStop.PedStopController", false);
            if (controller == null) return false;
            object stopped = null;
            var asStopped = controller.GetMethod("AsStoppedPed", Any | System.Reflection.BindingFlags.Static, null, new[] { typeof(Ped) }, null);
            if (asStopped != null) stopped = asStopped.Invoke(null, new object[] { ped });
            if (stopped == null)
            {
                var stop = controller.GetMethod("StopPed", Any | System.Reflection.BindingFlags.Static, null, new[] { typeof(Ped), typeof(bool) }, null);
                if (stop != null) stopped = stop.Invoke(null, new object[] { ped, false });
            }
            if (stopped == null) return false;
            var arrest = stopped.GetType().GetMethod("Arrest", Any | System.Reflection.BindingFlags.Instance, null, new[] { typeof(Ped), typeof(bool) }, null);
            if (arrest == null) return false;
            arrest.Invoke(stopped, new object[] { officer, false });
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrIsPedGettingArrested(Ped ped)
        {
            var asm = typeof(PolicingRedefined.API.PedAPI).Assembly;
            var controller = asm.GetType("PolicingRedefined.Interaction.Modules.PedStop.PedStopController", false);
            var m = controller == null ? null : controller.GetMethod("IsPedGettingArrested",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static,
                null, new[] { typeof(Ped) }, null);
            return m != null && (bool)m.Invoke(null, new object[] { ped });
        }

        /// <summary>PR's vehicle search contents, or null if PR could not be queried.</summary>
        internal static List<FoundItem> GetVehicleSearchItems(Vehicle vehicle)
        {
            if (!IsLoaded() || vehicle == null || !vehicle.Exists()) return null;
            try { return PrGetVehicleSearchItems(vehicle); }
            catch (Exception ex) { Log("GetVehicleSearchItems", ex); return null; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrIsPedGrabbed(Ped ped) { return PolicingRedefined.API.PedAPI.IsPedGrabbed(ped); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrUncuff(Ped ped, Ped officer)
        {
            var asm = typeof(PolicingRedefined.API.PedAPI).Assembly;
            var controller = asm.GetType("PolicingRedefined.Interaction.Modules.PedStop.PedStopController", false);
            if (controller == null) return false;
            var asStopped = controller.GetMethod("AsStoppedPed",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static,
                null, new[] { typeof(Ped) }, null);
            if (asStopped == null) return false;
            object stopped = asStopped.Invoke(null, new object[] { ped });
            if (stopped == null) return false;
            var uncuff = stopped.GetType().GetMethod("Uncuff",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                null, new[] { typeof(Ped) }, null);
            if (uncuff == null) return false;
            uncuff.Invoke(stopped, new object[] { officer });
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<FoundItem> PrGetVehicleSearchItems(Vehicle vehicle)
        {
            var result = new List<FoundItem>();
            var items = PolicingRedefined.API.SearchItemsAPI.GetVehicleSearchItems(vehicle);
            if (items == null) return result;
            foreach (var item in items)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.Value)) continue;
                result.Add(new FoundItem
                {
                    Name = item.Value.Trim(),
                    IsWeapon = item is PolicingRedefined.Interaction.Assets.WeaponItem,
                    IsDrug = item.GetType().Name.IndexOf("Drug", StringComparison.OrdinalIgnoreCase) >= 0
                });
            }
            return result;
        }

        internal struct FoundItem
        {
            internal string Name;
            internal bool IsWeapon;
            internal bool IsDrug; // PR DrugItem (by type name, so a PR rename can't break the build)
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrIsPedArrested(Ped ped) { return PolicingRedefined.API.PedAPI.IsPedArrested(ped); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrIsPedStopped(Ped ped) { return PolicingRedefined.API.PedAPI.IsPedStopped(ped); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PrSetPedAsArrested(Ped ped) { PolicingRedefined.API.PedAPI.SetPedAsArrested(ped, false); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PrSetPedAsStopped(Ped ped) { PolicingRedefined.API.PedAPI.SetPedAsStopped(ped); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<FoundItem> PrGetPedSearchItems(Ped ped)
        {
            var result = new List<FoundItem>();
            var items = PolicingRedefined.API.SearchItemsAPI.GetPedSearchItems(ped);
            if (items == null) return result;
            foreach (var item in items)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.Value)) continue;
                result.Add(new FoundItem
                {
                    Name = item.Value.Trim(),
                    IsWeapon = item is PolicingRedefined.Interaction.Assets.WeaponItem,
                    IsDrug = item.GetType().Name.IndexOf("Drug", StringComparison.OrdinalIgnoreCase) >= 0
                });
            }
            return result;
        }

        private static void Log(string call, Exception ex)
        {
            Game.LogTrivial("[DELIB_Interactions] PR " + call + " failed: " + ex.GetType().Name + ": " + ex.Message);
        }
    }
}
