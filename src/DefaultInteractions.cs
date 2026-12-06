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
            InteractionApi.RegisterPedInteraction("Arrest", IsAlive, Arrest);
            InteractionApi.RegisterPedInteraction("Search", IsAlive, Search);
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

        private static void Arrest(Ped ped)
        {
            if (!ped.Exists() || ped.IsDead) return;
            try
            {
                ped.BlockPermanentEvents = true;
                if (ped.Tasks != null) ped.Tasks.ClearImmediately();
                NativeFunction.Natives.REQUEST_ANIM_DICT("mp_arresting");
                uint deadline = Game.GameTime + 2000;
                while (!NativeFunction.Natives.HAS_ANIM_DICT_LOADED<bool>("mp_arresting") && Game.GameTime < deadline)
                    GameFiber.Yield();
                NativeFunction.Natives.SET_ENABLE_HANDCUFFS(ped, true);
                NativeFunction.Natives.TASK_PLAY_ANIM(ped, "mp_arresting", "idle", 8f, -8f, -1, 49, 0f, false, false, false);
                Game.DisplayNotification("~b~DELIB Interactions~w~: suspect cuffed.");
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] arrest failed: " + ex); }
        }

        private static void Search(Ped ped)
        {
            if (!ped.Exists() || ped.IsDead) return;
            try
            {
                NativeFunction.Natives.TASK_HANDS_UP(ped, 6000, Game.LocalPlayer.Character, -1, false);
                GameFiber.Sleep(1200);
                if (!ped.Exists()) return;
                Game.DisplayNotification("~b~Search~w~: nothing of note found.");
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] search failed: " + ex); }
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
