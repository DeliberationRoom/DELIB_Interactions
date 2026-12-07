using System;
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
            InteractionApi.RegisterVehicleInteraction("Toggle Trunk", NotOccupiedByPlayer, delegate(Vehicle v) { ToggleDoor(v, 5); });
            InteractionApi.RegisterVehicleInteraction("Toggle Hood", NotOccupiedByPlayer, delegate(Vehicle v) { ToggleDoor(v, 4); });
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
