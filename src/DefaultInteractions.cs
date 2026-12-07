using System;
using LSPD_First_Response.Mod.API;
using System.Collections.Generic;
using Rage;
using Rage.Native;

namespace DELIB_Interactions
{
    internal static class DefaultInteractions
    {
        private static Ped _grabbedPed;

        internal static void Register()
        {
            InteractionApi.RegisterPedInteraction("Arrest", CanArrest, Arrest);
            InteractionApi.RegisterPedInteraction("Search", CanSearch, Search);
            InteractionApi.RegisterPedInteraction("Grab", CanGrab, Grab);
            InteractionApi.RegisterPedInteraction("Release", IsGrabbed, ReleaseGrab);
            InteractionApi.RegisterPedInteraction("Uncuff", CanUncuff, Uncuff);
            InteractionApi.RegisterPedInteraction("Check ID", CanCheckId, CheckId);
            InteractionApi.RegisterPedInteraction("Place in Vehicle", CanPlaceInVehicle, PlaceInVehicle);
            InteractionApi.RegisterPedInteraction("K9 Sniff", delegate(Ped p) { return K9Bridge.CanSniff(p); }, K9SniffPed);
            InteractionApi.RegisterVehicleInteraction("Toggle Trunk", delegate(Vehicle v) { return HasDoor(v, 5, "boot"); }, delegate(Vehicle v) { ToggleDoor(v, 5); });
            InteractionApi.RegisterVehicleInteraction("Toggle Hood", delegate(Vehicle v) { return HasDoor(v, 4, "bonnet"); }, delegate(Vehicle v) { ToggleDoor(v, 4); });
            InteractionApi.RegisterVehicleInteraction("Search Vehicle", CanSearchVehicle, SearchVehicle);
            InteractionApi.RegisterVehicleInteraction("K9 Sniff", delegate(Vehicle v) { return K9Bridge.CanSniff(v); }, K9SniffVehicle);
        }

        /// <summary>Called on unload: let go of anyone we are still holding.</summary>
        internal static void Cleanup()
        {
            try
            {
                Ped held = _grabbedPed;
                _grabbedPed = null;
                if (held != null && held.Exists()) NativeFunction.Natives.DETACH_ENTITY(held, true, true);
            }
            catch { }
            lock (ActionLock) { _actionBusy = false; }
        }

        /// <summary>Trunk/hood only on vehicles that really have that door (no bikes, boats, aircraft).</summary>
        private static bool HasDoor(Vehicle vehicle, int doorIndex, string boneName)
        {
            if (!NotOccupiedByPlayer(vehicle)) return false;
            try
            {
                if (vehicle.IsBike || vehicle.IsBicycle) return false;
                int cls = NativeFunction.Natives.GET_VEHICLE_CLASS<int>(vehicle);
                if (cls == 8 || cls == 13 || cls == 14 || cls == 15 || cls == 16 || cls == 21) return false;
                if (!NativeFunction.Natives.GET_IS_DOOR_VALID<bool>(vehicle, doorIndex)) return false;
                return NativeFunction.Natives.GET_ENTITY_BONE_INDEX_BY_NAME<int>(vehicle, boneName) != -1;
            }
            catch { return false; }
        }

        private static bool NotOccupiedByPlayer(Vehicle vehicle)
        {
            return vehicle.Exists() && Game.LocalPlayer.Character.CurrentVehicle != vehicle;
        }

        private static bool IsAlive(Ped ped) { return ped.Exists() && ped.IsAlive && ped.IsHuman; }
        private static bool IsGrabbed(Ped ped) { return _grabbedPed != null && _grabbedPed.Exists() && ped == _grabbedPed; }
        private static bool CanGrab(Ped ped) { return IsAlive(ped) && !IsGrabbed(ped); }

        // Arrest / Search go through Policing Redefined so PR and LSPDFR treat the ped as
        // properly arrested (escort, place in vehicle, transport/jail) and the search shows
        // PR's real generated items.
        private static readonly object ActionLock = new object();
        private static bool _actionBusy;
        private const float DistanceTolerance = 0.75f; // metres on top of InteractionDistance

        private static bool IsNotPlayer(Ped ped)
        {
            Ped player = Game.LocalPlayer.Character;
            return player == null || !player.Exists() || ped != player;
        }

        private static bool CanArrest(Ped ped)
        {
            return IsAlive(ped) && IsNotPlayer(ped) && !PRBridge.IsPedArrested(ped);
        }

        private static bool CanSearch(Ped ped)
        {
            return IsAlive(ped) && IsNotPlayer(ped);
        }

        private static bool TryBeginAction()
        {
            lock (ActionLock)
            {
                if (_actionBusy) return false;
                _actionBusy = true;
                return true;
            }
        }

        private static void EndAction()
        {
            lock (ActionLock) { _actionBusy = false; }
        }

        /// <summary>Shared guards. Returns false (after notifying) if the action must not run.</summary>
        private static bool ValidateTarget(Ped ped, string action)
        {
            if (!PRBridge.IsLoaded())
            {
                Game.DisplayNotification("~r~DELIB Interactions~w~: " + action + " needs ~b~Policing Redefined~w~, which isn't loaded.");
                return false;
            }
            return ValidateNear(ped, action);
        }

        /// <summary>Target alive, player on foot and close enough. No PR requirement.</summary>
        private static bool ValidateNear(Ped ped, string action)
        {
            if (ped == null || !ped.Exists() || ped.IsDead || !ped.IsHuman || !IsNotPlayer(ped)) return false;
            Ped player = Game.LocalPlayer.Character;
            if (player == null || !player.Exists() || player.IsDead) return false;
            if (player.IsInAnyVehicle(false))
            {
                Game.DisplayNotification("~y~DELIB Interactions~w~: get out of the vehicle to " + action.ToLowerInvariant() + ".");
                return false;
            }
            float max = Config.InteractionDistance + DistanceTolerance;
            if (ped.Position.DistanceTo(player.Position) > max)
            {
                Game.DisplayNotification("~y~DELIB Interactions~w~: move closer to " + action.ToLowerInvariant() + " this person.");
                return false;
            }
            return true;
        }

        private static void Arrest(Ped ped)
        {
            if (!TryBeginAction()) return;
            try
            {
                if (!ValidateTarget(ped, "Arrest")) return;
                if (PRBridge.IsPedArrested(ped))
                {
                    Game.DisplayNotification("~y~DELIB Interactions~w~: this person is already under arrest.");
                    return;
                }

                // Never hand PR a ped we are still holding with Grab.
                if (IsGrabbed(ped)) ReleaseGrab(ped);

                if (!PRBridge.Arrest(ped))
                {
                    Game.DisplayNotification("~r~DELIB Interactions~w~: Policing Redefined refused the arrest. See RagePluginHook.log.");
                    return;
                }

                // PR plays its own cuffing animation; give it a moment, then confirm.
                uint deadline = Game.GameTime + 6000;
                while (Game.GameTime < deadline && ped.Exists() && !PRBridge.IsPedArrested(ped))
                    GameFiber.Sleep(100);

                if (ped.Exists() && PRBridge.IsPedArrested(ped))
                    Game.DisplayNotification("~b~DELIB Interactions~w~: suspect ~g~under arrest~w~. Use Policing Redefined to escort or transport.");
                else
                    Game.DisplayNotification("~y~DELIB Interactions~w~: arrest started; Policing Redefined hasn't confirmed it yet.");
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] arrest failed: " + ex); }
            finally { EndAction(); }
        }

        private static void Search(Ped ped)
        {
            if (!TryBeginAction()) return;
            try
            {
                if (!ValidateTarget(ped, "Search")) return;

                // Hold the ped in place through PR (a ped that is already stopped or arrested is left as is).
                if (!PRBridge.IsPedArrested(ped) && !PRBridge.IsPedStopped(ped))
                    PRBridge.Stop(ped);

                Game.DisplayNotification("~b~Search~w~: searching...");
                GameFiber.Sleep(1500);
                if (!ped.Exists()) return;

                var items = PRBridge.GetPedSearchItems(ped);
                if (items == null)
                {
                    Game.DisplayNotification("~r~Search~w~: couldn't read results from Policing Redefined. See RagePluginHook.log.");
                    return;
                }
                if (items.Count == 0)
                {
                    Game.DisplayNotification("~b~Search~w~: Policing Redefined found no items on this person.");
                    return;
                }

                Game.LogTrivial("[DELIB_Interactions] search found " + items.Count + " item(s).");
                // A few items per notification so long lists aren't cut off.
                const int perNotification = 4;
                for (int i = 0; i < items.Count; i += perNotification)
                {
                    var lines = new System.Text.StringBuilder();
                    lines.Append(i == 0 ? "~b~Search results~w~ (" + items.Count + ")" : "~b~Search results~w~ (cont.)");
                    for (int j = i; j < items.Count && j < i + perNotification; j++)
                    {
                        lines.Append("~n~");
                        lines.Append(items[j].IsWeapon ? "~r~" : "~w~");
                        lines.Append("- ").Append(items[j].Name).Append("~w~");
                    }
                    Game.DisplayNotification(lines.ToString());
                }
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] search failed: " + ex); }
            finally { EndAction(); }
        }
        private static void Grab(Ped ped)
        {
            if (!ped.Exists() || ped.IsDead) return;
            try
            {
                if (_grabbedPed != null && _grabbedPed.Exists()) ReleaseGrab(_grabbedPed);
                Ped player = Game.LocalPlayer.Character;
                if (ped.Tasks != null) ped.Tasks.ClearImmediately();
                int bone = NativeFunction.Natives.GET_PED_BONE_INDEX<int>(player, 11816); // SKEL_Pelvis
                NativeFunction.Natives.ATTACH_ENTITY_TO_ENTITY(ped, player, bone,
                    0.45f, 0.4f, 0f, 0f, 0f, 0f, false, false, false, false, 2, true);
                _grabbedPed = ped;
                Game.DisplayNotification("~b~DELIB Interactions~w~: holding the ped. Use Release to let go.");
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] grab failed: " + ex); }
        }

        private static void ReleaseGrab(Ped ped)
        {
            try
            {
                if (ped != null && ped.Exists()) NativeFunction.Natives.DETACH_ENTITY(ped, true, true);
                if (_grabbedPed == ped) _grabbedPed = null;
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] release failed: " + ex); }
        }

        // ---------------- Uncuff ----------------

        private static bool CanUncuff(Ped ped)
        {
            return IsAlive(ped) && IsNotPlayer(ped) && PRBridge.IsPedArrested(ped) && !ped.IsInAnyVehicle(false);
        }

        private static void Uncuff(Ped ped)
        {
            if (!TryBeginAction()) return;
            try
            {
                if (!ValidateNear(ped, "Uncuff")) return;
                if (!PRBridge.IsPedArrested(ped))
                {
                    Game.DisplayNotification("~y~DELIB Interactions~w~: this person isn't cuffed.");
                    return;
                }
                if (IsGrabbed(ped)) ReleaseGrab(ped);
                Ped player = Game.LocalPlayer.Character;

                bool viaPr = PRBridge.IsLoaded() && PRBridge.Uncuff(ped, player);
                if (viaPr)
                {
                    uint deadline = Game.GameTime + 7000;
                    while (Game.GameTime < deadline && ped.Exists() && PRBridge.IsPedArrested(ped))
                        GameFiber.Sleep(100);
                }

                if (ped.Exists() && PRBridge.IsPedArrested(ped))
                {
                    // PR missing or didn't release: clear the LSPDFR state and the cuffed task.
                    try { Functions.ForceClearPedArrestedState(ped, false); } catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] LSPDFR uncuff failed: " + ex.Message); }
                    try { Functions.SetPedCuffedTask(ped, false); } catch { }
                    GameFiber.Sleep(300);
                }

                if (!ped.Exists()) return;
                if (PRBridge.IsPedArrested(ped))
                    Game.DisplayNotification("~r~DELIB Interactions~w~: couldn't uncuff this person. See RagePluginHook.log.");
                else
                    Game.DisplayNotification("~g~DELIB Interactions~w~: suspect uncuffed" + (viaPr ? "." : " (LSPDFR fallback)."));
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] uncuff failed: " + ex); }
            finally { EndAction(); }
        }

        // ---------------- Check ID ----------------

        private static bool CanCheckId(Ped ped)
        {
            return IsAlive(ped) && IsNotPlayer(ped) && !PoliceCheck.IsCop(ped);
        }

        private static void CheckId(Ped ped)
        {
            if (!TryBeginAction()) return;
            try
            {
                if (!ValidateNear(ped, "Check ID")) return;
                LSPD_First_Response.Engine.Scripting.Entities.Persona persona = Functions.GetPersonaForPed(ped);
                if (persona == null)
                {
                    Game.DisplayNotification("~y~DELIB Interactions~w~: no ID available for this person.");
                    return;
                }
                string license;
                switch (persona.ELicenseState)
                {
                    case LSPD_First_Response.Engine.Scripting.Entities.ELicenseState.Valid: license = "~g~Valid"; break;
                    case LSPD_First_Response.Engine.Scripting.Entities.ELicenseState.Suspended: license = "~r~Suspended"; break;
                    case LSPD_First_Response.Engine.Scripting.Entities.ELicenseState.Expired: license = "~o~Expired"; break;
                    case LSPD_First_Response.Engine.Scripting.Entities.ELicenseState.Unlicensed: license = "~r~Unlicensed"; break;
                    default: license = "~c~None"; break;
                }
                string wanted = persona.Wanted ? "~r~WANTED" : "~g~No warrants";
                Game.DisplayNotification("~b~ID Check~w~~n~" + persona.FullName +
                    "~n~DOB: " + persona.Birthday.ToString("MM/dd/yyyy") +
                    "~n~License: " + license + "~w~~n~Status: " + wanted);
                Game.LogTrivial("[DELIB_Interactions] ID check: " + persona.FullName + " wanted=" + persona.Wanted + " license=" + persona.ELicenseState);
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] check ID failed: " + ex); }
            finally { EndAction(); }
        }

        // ---------------- Place in Vehicle ----------------

        private static bool CanPlaceInVehicle(Ped ped)
        {
            return IsAlive(ped) && IsNotPlayer(ped) && !ped.IsInAnyVehicle(false) && PRBridge.IsPedArrested(ped);
        }

        private static int FreeRearSeat(Vehicle vehicle)
        {
            try
            {
                int passengers = NativeFunction.Natives.GET_VEHICLE_MAX_NUMBER_OF_PASSENGERS<int>(vehicle);
                // RPH seats: -1 driver, 0 front passenger, 1 rear left, 2 rear right.
                foreach (int seat in new[] { 2, 1 })
                    if (passengers > seat && vehicle.IsSeatFree(seat)) return seat;
            }
            catch { }
            return -2;
        }

        private static Vehicle FindPoliceVehicle(Vector3 near)
        {
            float range = Config.PoliceVehicleSearchRange;
            Ped player = Game.LocalPlayer.Character;
            try
            {
                Vehicle last = player.LastVehicle;
                if (last != null && last.Exists() && !last.IsDead && PoliceCheck.IsPoliceVehicle(last) &&
                    last.Position.DistanceTo(near) <= range && FreeRearSeat(last) != -2)
                    return last;
            }
            catch { }

            Vehicle best = null;
            float bestDist = float.MaxValue;
            foreach (Entity e in World.GetEntities(near, range, GetEntitiesFlags.ConsiderAllVehicles))
            {
                Vehicle v = e as Vehicle;
                if (v == null || !v.Exists() || v.IsDead || !PoliceCheck.IsPoliceVehicle(v)) continue;
                if (FreeRearSeat(v) == -2) continue;
                float dist = v.Position.DistanceTo(near);
                if (dist < bestDist) { bestDist = dist; best = v; }
            }
            return best;
        }

        private static void PlaceInVehicle(Ped ped)
        {
            if (!TryBeginAction()) return;
            try
            {
                if (!ValidateNear(ped, "Place in Vehicle")) return;
                if (!PRBridge.IsPedArrested(ped))
                {
                    Game.DisplayNotification("~y~DELIB Interactions~w~: cuff the suspect first.");
                    return;
                }
                if (!IsGrabbed(ped) && PRBridge.IsPedGrabbed(ped))
                {
                    Game.DisplayNotification("~y~DELIB Interactions~w~: you're escorting this suspect with Policing Redefined. Use PR's place-in-vehicle or let go first.");
                    return;
                }
                Vehicle vehicle = FindPoliceVehicle(ped.Position);
                if (vehicle == null)
                {
                    Game.DisplayNotification("~y~DELIB Interactions~w~: no police vehicle with a free back seat within " +
                        Math.Round(Config.PoliceVehicleSearchRange) + " m.");
                    return;
                }
                int seat = FreeRearSeat(vehicle);
                if (IsGrabbed(ped)) ReleaseGrab(ped);

                ped.BlockPermanentEvents = true;
                ped.Tasks.EnterVehicle(vehicle, 10000, seat);
                uint deadline = Game.GameTime + 9000;
                while (Game.GameTime < deadline && ped.Exists() && vehicle.Exists() && !ped.IsInVehicle(vehicle, false))
                    GameFiber.Sleep(200);

                if (!ped.Exists() || !vehicle.Exists()) return;
                if (!ped.IsInVehicle(vehicle, false))
                {
                    // Cuffed peds often can't path into the seat; warp them in.
                    ped.Tasks.ClearImmediately();
                    if (vehicle.IsSeatFree(seat)) ped.WarpIntoVehicle(vehicle, seat);
                }
                if (ped.IsInVehicle(vehicle, false))
                    Game.DisplayNotification("~g~DELIB Interactions~w~: suspect placed in the back seat.");
                else
                    Game.DisplayNotification("~r~DELIB Interactions~w~: couldn't seat the suspect.");
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] place in vehicle failed: " + ex); }
            finally { EndAction(); }
        }

        // ---------------- Search Vehicle ----------------

        private static bool CanSearchVehicle(Vehicle vehicle)
        {
            return NotOccupiedByPlayer(vehicle) && !vehicle.IsDead && !PoliceCheck.IsPoliceVehicle(vehicle);
        }

        private static void SearchVehicle(Vehicle vehicle)
        {
            if (!TryBeginAction()) return;
            try
            {
                Ped player = Game.LocalPlayer.Character;
                if (vehicle == null || !vehicle.Exists() || player == null || !player.Exists() || player.IsDead) return;
                if (player.IsInAnyVehicle(false))
                {
                    Game.DisplayNotification("~y~DELIB Interactions~w~: get out of the vehicle to search.");
                    return;
                }
                float reach = Config.InteractionDistance + DistanceTolerance + Math.Max(vehicle.Length, vehicle.Width) * 0.5f + 0.5f;
                if (vehicle.Position.DistanceTo(player.Position) > reach)
                {
                    Game.DisplayNotification("~y~DELIB Interactions~w~: move closer to search this vehicle.");
                    return;
                }

                NativeFunction.Natives.TASK_TURN_PED_TO_FACE_ENTITY(player, vehicle, 1000);
                GameFiber.Sleep(1000);
                Game.DisplaySubtitle("Searching the vehicle...", 2000);
                GameFiber.Sleep(2000);
                if (!vehicle.Exists()) return;

                List<PRBridge.FoundItem> items = PRBridge.GetVehicleSearchItems(vehicle);
                if (items == null)
                {
                    Game.DisplayNotification("~b~Vehicle search~w~: nothing obvious in plain view." +
                        "~n~~c~(Install Policing Redefined for full vehicle contents.)");
                    return;
                }
                ShowItems("Vehicle search: " + vehicle.Model.Name, items);
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] vehicle search failed: " + ex); }
            finally { EndAction(); }
        }

        private static void ShowItems(string title, List<PRBridge.FoundItem> items)
        {
            if (items.Count == 0)
            {
                Game.DisplayNotification("~b~" + title + "~w~~n~Nothing found.");
                return;
            }
            for (int i = 0; i < items.Count; i += 4)
            {
                var sb = new System.Text.StringBuilder("~b~" + title + (items.Count > 4 ? " (" + (i / 4 + 1) + ")" : "") + "~w~");
                for (int j = i; j < Math.Min(i + 4, items.Count); j++)
                    sb.Append("~n~").Append(items[j].IsWeapon ? "~r~" : "~w~").Append(items[j].Name);
                Game.DisplayNotification(sb.ToString());
            }
        }

        // ---------------- K9 Sniff (DELIB_K9, optional) ----------------

        private static void K9SniffPed(Ped ped)
        {
            bool? started = K9Bridge.SniffPed(ped);
            if (started == null)
                Game.DisplayNotification("~y~DELIB Interactions~w~: K9 Sniff needs ~b~DELIB_K9~w~ with a deployed dog.");
        }

        private static void K9SniffVehicle(Vehicle vehicle)
        {
            bool? started = K9Bridge.SniffVehicle(vehicle);
            if (started == null)
                Game.DisplayNotification("~y~DELIB Interactions~w~: K9 Sniff needs ~b~DELIB_K9~w~ with a deployed dog.");
        }

        private static void ToggleDoor(Vehicle vehicle, int doorIndex)
        {
            if (!vehicle.Exists()) return;
            try
            {
                float ratio = NativeFunction.Natives.GET_VEHICLE_DOOR_ANGLE_RATIO<float>(vehicle, doorIndex);
                if (ratio > 0.1f) NativeFunction.Natives.SET_VEHICLE_DOOR_SHUT(vehicle, doorIndex, false);
                else NativeFunction.Natives.SET_VEHICLE_DOOR_OPEN(vehicle, doorIndex, false, false);
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] toggle door failed: " + ex); }
        }
    }
}
