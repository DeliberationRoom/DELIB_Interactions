using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using LSPD_First_Response.Mod.API;
using DELIB_Interactions.Core;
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
                result.Add(MakeFound(item));
            }
            return result;
        }

        internal struct FoundItem
        {
            internal string Name;   // as PR shows it, with its ~r~ colour codes
            internal string Plain;  // same without colour codes
            internal bool IsWeapon; // WeaponItem / FirearmItem
            internal bool IsDrug;   // DrugItem (by type name, so a PR rename can't break the build)
        }

        private static readonly System.Text.RegularExpressions.Regex ColourCodes =
            new System.Text.RegularExpressions.Regex("~[a-zA-Z]~", System.Text.RegularExpressions.RegexOptions.Compiled);

        private static FoundItem MakeFound(PolicingRedefined.Interaction.Assets.SearchItem item)
        {
            string type = item.GetType().Name;
            string name = item.Value.Trim();
            return new FoundItem
            {
                Name = name,
                Plain = ColourCodes.Replace(name, "").Trim(),
                IsWeapon = item is PolicingRedefined.Interaction.Assets.WeaponItem ||
                    type.IndexOf("Weapon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    type.IndexOf("Firearm", StringComparison.OrdinalIgnoreCase) >= 0,
                IsDrug = type.IndexOf("Drug", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    type.IndexOf("Narcotic", StringComparison.OrdinalIgnoreCase) >= 0
            };
        }

        // ---- PR's own search menu (ped pat-down / vehicle search) -----------------------------------------

        private static PolicingRedefined.API.PedDelegate _patDownHandler, _deadSearchedHandler;

        /// <summary>PR raises OnPedPatDown (living ped) and OnDeadPedSearched after its own search menu finishes. False if PR is missing.</summary>
        internal static bool SubscribeSearchEvents(Action<Ped> onSearched)
        {
            if (!IsLoaded() || onSearched == null) return false;
            try { PrSubscribe(onSearched); return true; }
            catch (Exception ex) { Log("SubscribeSearchEvents", ex); return false; }
        }

        internal static void UnsubscribeSearchEvents()
        {
            try { PrUnsubscribe(); } catch { }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PrSubscribe(Action<Ped> cb)
        {
            PrUnsubscribe();
            _patDownHandler = new PolicingRedefined.API.PedDelegate(delegate(Ped p) { cb(p); });
            _deadSearchedHandler = new PolicingRedefined.API.PedDelegate(delegate(Ped p) { cb(p); });
            PolicingRedefined.API.EventsAPI.OnPedPatDown += _patDownHandler;
            PolicingRedefined.API.EventsAPI.OnDeadPedSearched += _deadSearchedHandler;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PrUnsubscribe()
        {
            if (_patDownHandler != null) PolicingRedefined.API.EventsAPI.OnPedPatDown -= _patDownHandler;
            if (_deadSearchedHandler != null) PolicingRedefined.API.EventsAPI.OnDeadPedSearched -= _deadSearchedHandler;
            _patDownHandler = null;
            _deadSearchedHandler = null;
        }

        internal static bool HasPedBeenPatDown(Ped ped)
        {
            if (!IsLoaded() || ped == null || !ped.Exists()) return false;
            try { return PrPatDown(ped); } catch (Exception ex) { Log("GetPedHasBeenPatDown", ex); return false; }
        }

        internal static bool HasVehicleBeenSearched(Vehicle vehicle)
        {
            if (!IsLoaded() || vehicle == null || !vehicle.Exists()) return false;
            try { return PrVehSearched(vehicle); } catch (Exception ex) { Log("GetHasVehicleBeenSearched", ex); return false; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrPatDown(Ped ped) { return PolicingRedefined.API.PedAPI.GetPedHasBeenPatDown(ped); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrVehSearched(Vehicle vehicle) { return PolicingRedefined.API.VehicleAPI.GetHasVehicleBeenSearched(vehicle); }

        /// <summary>
        /// Peds / vehicles PR already holds runtime data for. Reading this does not create data for the rest of
        /// the world (PR's public getters create it on demand), so the watcher only asks about entities PR has
        /// touched. Reads PR's private static table by reflection; null when PR changed its layout.
        /// </summary>
        internal static List<Entity> PrTrackedEntities(bool vehicles)
        {
            if (!IsLoaded()) return null;
            try
            {
                System.Reflection.Assembly asm = typeof(PolicingRedefined.API.PedAPI).Assembly;
                Type ctl = asm.GetType(vehicles
                    ? "PolicingRedefined.Interaction.Assets.VehicleAttributes.VehicleRuntimeDataController"
                    : "PolicingRedefined.Interaction.Assets.PedAttributes.PedRuntimeDataController", false);
                if (ctl == null) return null;
                System.Reflection.FieldInfo f = ctl.GetField("Data",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                System.Collections.IDictionary dict = f == null ? null : f.GetValue(null) as System.Collections.IDictionary;
                if (dict == null) return null;
                var list = new List<Entity>(dict.Count);
                foreach (object key in dict.Keys)
                {
                    Entity e = key as Entity;
                    if (e != null) list.Add(e);
                }
                return list;
            }
            catch (Exception ex) { Log("PrTrackedEntities", ex); return null; }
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
                result.Add(MakeFound(item));
            }
            return result;
        }

        // ---- Backup (self wheel) ------------------------------------------------------------------------

        /// <summary>
        /// Sends a PR backup unit through PolicingRedefined.API.BackupDispatchAPI (the same calls PR's own
        /// dispatch menu makes, with its radio anim and audio). code is 1..3 for coded units, ignored otherwise.
        /// False when PR is missing, the key is unknown or PR threw.
        /// </summary>
        internal static bool DispatchBackup(string unit, int code)
        {
            if (!IsLoaded() || string.IsNullOrEmpty(unit)) return false;
            try
            {
                bool ok = PrDispatchBackup(unit, code);
                Game.LogTrivial("[DELIB_Interactions] Backup " + unit + (code > 0 ? " Code " + code : "") + (ok ? " requested" : " not mapped"));
                return ok;
            }
            catch (Exception ex) { Log("DispatchBackup(" + unit + ", " + code + ")", ex); return false; }
        }

        private static bool ByCode(int code, Action c1, Action c2, Action c3)
        {
            if (code == 1) c1(); else if (code == 2) c2(); else if (code == 3) c3(); else return false;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrDispatchBackup(string unit, int code)
        {
            switch (unit)
            {
                case BackupUnits.LocalPatrol: return ByCode(code, () => { PolicingRedefined.API.BackupDispatchAPI.RequestCode1Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestCode2Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestCode3Backup(); });
                case BackupUnits.StatePatrol: return ByCode(code, () => { PolicingRedefined.API.BackupDispatchAPI.RequestStateCode1Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestStateCode2Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestStateCode3Backup(); });
                case BackupUnits.LocalFemalePatrol: return ByCode(code, () => { PolicingRedefined.API.BackupDispatchAPI.RequestFemaleCode1Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestFemaleCode2Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestFemaleCode3Backup(); });
                case BackupUnits.StateFemalePatrol: return ByCode(code, () => { PolicingRedefined.API.BackupDispatchAPI.RequestStateFemaleCode1Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestStateFemaleCode2Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestStateFemaleCode3Backup(); });
                case BackupUnits.LocalK9: return ByCode(code, () => { PolicingRedefined.API.BackupDispatchAPI.RequestK9Code1Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestK9Code2Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestK9Code3Backup(); });
                case BackupUnits.StateK9: return ByCode(code, () => { PolicingRedefined.API.BackupDispatchAPI.RequestStateK9Code1Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestStateK9Code2Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestStateK9Code3Backup(); });
                case BackupUnits.LocalSWAT: return ByCode(code, () => { PolicingRedefined.API.BackupDispatchAPI.RequestSWATCode1Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestSWATCode2Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestSWATCode3Backup(); });
                case BackupUnits.NooseSWAT: return ByCode(code, () => { PolicingRedefined.API.BackupDispatchAPI.RequestNOOSECode1Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestNOOSECode2Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestNOOSECode3Backup(); });
                case BackupUnits.EMS: return ByCode(code, () => { PolicingRedefined.API.BackupDispatchAPI.RequestEMSCode1Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestEMSCode2Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestEMSCode3Backup(); });
                case BackupUnits.Fire: return ByCode(code, () => { PolicingRedefined.API.BackupDispatchAPI.RequestFireCode1Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestFireCode2Backup(); }, () => { PolicingRedefined.API.BackupDispatchAPI.RequestFireCode3Backup(); });
                case BackupUnits.Group: PolicingRedefined.API.BackupDispatchAPI.RequestGroupBackup(); return true;
                case BackupUnits.Transport: PolicingRedefined.API.BackupDispatchAPI.RequestPoliceTransportBackup(); return true;
                case BackupUnits.Tow: PolicingRedefined.API.BackupDispatchAPI.RequestTowServiceBackup(); return true;
                case BackupUnits.Coroner: PolicingRedefined.API.BackupDispatchAPI.RequestCoronerBackup(); return true;
                case BackupUnits.AnimalControl: PolicingRedefined.API.BackupDispatchAPI.RequestAnimalControlBackup(); return true;
                case BackupUnits.Panic: PolicingRedefined.API.BackupDispatchAPI.RequestPanicBackup(); return true;
                case BackupUnits.OfficerDown: PolicingRedefined.API.BackupDispatchAPI.RequestOfficerDownBackup(); return true;
                case BackupUnits.Pursuit: PolicingRedefined.API.BackupDispatchAPI.RequestPursuitBackup(); return true;
                case BackupUnits.LocalAir: PolicingRedefined.API.BackupDispatchAPI.RequestAirPursuitBackup(); return true;
                case BackupUnits.NooseAir: PolicingRedefined.API.BackupDispatchAPI.RequestNooseAirPursuitBackup(); return true;
                case BackupUnits.SpikeStrips: PolicingRedefined.API.BackupDispatchAPI.RequestSpikeStripsBackup(); return true;
                case BackupUnits.FelonyStop: PolicingRedefined.API.BackupDispatchAPI.InitiateFelonyStop(); return true;
                default: return false;
            }
        }

        private static void Log(string call, Exception ex)
        {
            Game.LogTrivial("[DELIB_Interactions] PR " + call + " failed: " + ex.GetType().Name + ": " + ex.Message);
        }
    }
}

