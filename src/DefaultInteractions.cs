using System;
using LSPD_First_Response.Engine.Scripting.Entities;
using LSPD_First_Response.Mod.API;
using Rage;
using Rage.Native;

namespace DELIB_Interactions
{
    internal static class DefaultInteractions
    {
        private const ulong PlayAmbientSpeechHash = 0x8E04FEDD28D42462;

        internal static void Register()
        {
            InteractionApi.RegisterPedInteraction("ID Check", IsAlive, IdCheck);
            InteractionApi.RegisterPedInteraction("Hands Up", IsAlive, HandsUp);
            InteractionApi.RegisterPedInteraction("Greet", IsAlive, Greet);
            InteractionApi.RegisterPedInteraction("Check Pulse", IsDead, CheckPulse);
            InteractionApi.RegisterVehicleInteraction("Plate Check", null, PlateCheck);
            InteractionApi.RegisterVehicleInteraction("Toggle Trunk", null, delegate(Vehicle v) { ToggleDoor(v, 5); });
            InteractionApi.RegisterVehicleInteraction("Toggle Hood", null, delegate(Vehicle v) { ToggleDoor(v, 4); });
            InteractionApi.RegisterVehicleInteraction("Lock / Unlock", null, ToggleLock);
        }

        private static bool IsAlive(Ped ped) { return ped.Exists() && ped.IsAlive; }
        private static bool IsDead(Ped ped) { return ped.Exists() && ped.IsDead; }

        private static void IdCheck(Ped ped)
        {
            if (!ped.Exists()) return;
            string name = "Unknown person";
            string details = "";
            try
            {
                Persona persona = Functions.GetPersonaForPed(ped);
                if (persona != null)
                {
                    name = persona.Forename + " " + persona.Surname;
                    details = "~n~DOB: " + persona.Birthday.ToString("MM/dd/yyyy") +
                              (persona.Wanted ? "~n~~r~WANTED" : "");
                }
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] persona lookup failed: " + ex);
            }
            Game.DisplayNotification("~b~ID Check~w~: " + name + details);
        }

        private static void HandsUp(Ped ped)
        {
            if (!ped.Exists() || ped.IsDead) return;
            try { NativeFunction.Natives.TASK_HANDS_UP(ped, 8000, Game.LocalPlayer.Character, -1, false); }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] hands up failed: " + ex); }
        }

        private static void Greet(Ped ped)
        {
            if (!ped.Exists()) return;
            try { NativeFunction.CallByHash<int>(PlayAmbientSpeechHash, ped, "GENERIC_HI", "SPEECH_PARAMS_FORCE"); }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] greet failed: " + ex); }
        }

        private static void CheckPulse(Ped ped)
        {
            Game.DisplayNotification("~r~No pulse.~w~ Subject is deceased.");
        }

        private static void PlateCheck(Vehicle vehicle)
        {
            if (!vehicle.Exists()) return;
            string owner = "Unknown";
            try { owner = Functions.GetVehicleOwnerName(vehicle); }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] owner lookup failed: " + ex); }
            Game.DisplayNotification("~b~Plate Check~w~: " + vehicle.LicensePlate +
                "~n~Registered owner: " + owner);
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

        private static void ToggleLock(Vehicle vehicle)
        {
            if (!vehicle.Exists()) return;
            try
            {
                int status = NativeFunction.Natives.GET_VEHICLE_DOOR_LOCK_STATUS<int>(vehicle);
                bool locked = status == 2 || status == 4 || status == 10;
                NativeFunction.Natives.SET_VEHICLE_DOORS_LOCKED(vehicle, locked ? 1 : 2);
                Game.DisplayNotification(locked ? "~b~Vehicle unlocked." : "~b~Vehicle locked.");
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] toggle lock failed: " + ex); }
        }
    }
}
