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

        internal struct FoundItem
        {
            internal string Name;
            internal bool IsWeapon;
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
                    IsWeapon = item is PolicingRedefined.Interaction.Assets.WeaponItem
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
