using System;
using System.Collections.Generic;
using LSPD_First_Response.Mod.API;
using Rage;
using Rage.Native;

namespace DELIB_Interactions
{
    /// <summary>
    /// Duty loadout: gives the configured weapons when the player goes on duty and again after a
    /// respawn while on duty. Never removes weapons and only tops ammo up to the configured amount.
    /// Settings: DELIB_Interactions.ini [Loadout].
    /// </summary>
    internal static class Loadout
    {
        private static bool _running;
        private static bool _onDuty;
        private static bool _pending;
        private static uint _giveAt;
        private static bool _wasDown;
        private static uint _lastHandle;
        private static GameFiber _fiber;

        internal static void Start()
        {
            _running = true;
            try
            {
                Functions.OnOnDutyStateChanged += OnDutyChanged;
                Functions.PlayerWentOnDutyFinishedSelection += OnFinishedSelection;
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] loadout: event hookup failed: " + ex.Message); }
            _fiber = GameFiber.StartNew(Watch, "DELIB_Interactions loadout");
        }

        internal static void Stop()
        {
            _running = false;
            try { Functions.OnOnDutyStateChanged -= OnDutyChanged; } catch { }
            try { Functions.PlayerWentOnDutyFinishedSelection -= OnFinishedSelection; } catch { }
            GameFiber f = _fiber;
            _fiber = null;
            try { if (f != null && f.IsAlive) f.Abort(); } catch { }
        }

        private static void OnDutyChanged(bool onDuty)
        {
            _onDuty = onDuty;
            if (onDuty) Schedule(2500);
        }

        private static void OnFinishedSelection()
        {
            _onDuty = true;
            Schedule(1500); // after LSPDFR has applied its own inventory
        }

        private static void Schedule(uint delayMs)
        {
            _giveAt = Game.GameTime + delayMs;
            _pending = true;
        }

        /// <summary>Console command helper: give the loadout right now.</summary>
        internal static void GiveNowFromConsole()
        {
            _onDuty = true;
            Schedule(0);
        }

        private static void Watch()
        {
            while (_running)
            {
                GameFiber.Sleep(500);
                try
                {
                    if (!Config.LoadoutEnabled || !_onDuty) { _wasDown = false; continue; }
                    Ped player = Game.LocalPlayer.Character;
                    if (player == null || !player.Exists()) continue;

                    // The player ped is replaced or revived on respawn / hospital / bust.
                    if (_lastHandle != 0 && player.Handle.Value != _lastHandle) Schedule(2000);
                    _lastHandle = player.Handle.Value;

                    bool down = player.IsDead || SafeIsBeingArrested();
                    if (down) _wasDown = true;
                    else if (_wasDown)
                    {
                        _wasDown = false;
                        Schedule(2000);
                    }

                    if (_pending && Game.GameTime >= _giveAt && !down && !ScreenBusy())
                    {
                        _pending = false;
                        GiveAll(player);
                    }
                }
                catch (System.Threading.ThreadAbortException) { throw; }
                catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] loadout watcher: " + ex.GetType().Name + ": " + ex.Message); }
            }
        }

        private static bool SafeIsBeingArrested()
        {
            try { return NativeFunction.Natives.IS_PLAYER_BEING_ARRESTED<bool>(Game.LocalPlayer, false); }
            catch { return false; }
        }

        private static bool ScreenBusy()
        {
            try
            {
                return NativeFunction.Natives.IS_SCREEN_FADED_OUT<bool>() || NativeFunction.Natives.IS_SCREEN_FADING_OUT<bool>() ||
                       NativeFunction.Natives.IS_SCREEN_FADING_IN<bool>() || NativeFunction.Natives.IS_CUTSCENE_PLAYING<bool>();
            }
            catch { return false; }
        }

        private static void GiveAll(Ped player)
        {
            int given = 0, toppedUp = 0;
            foreach (KeyValuePair<string, int> entry in Config.LoadoutWeapons)
            {
                try
                {
                    uint hash = Game.GetHashKey(entry.Key);
                    if (!NativeFunction.Natives.IS_WEAPON_VALID<bool>(hash))
                    {
                        Game.LogTrivial("[DELIB_Interactions] loadout: unknown weapon '" + entry.Key + "', skipped.");
                        continue;
                    }
                    int ammo = entry.Value;
                    bool has = NativeFunction.Natives.HAS_PED_GOT_WEAPON<bool>(player, hash, false);
                    if (!has)
                    {
                        NativeFunction.Natives.GIVE_WEAPON_TO_PED(player, hash, ammo, false, false);
                        given++;
                    }
                    else if (ammo > 0)
                    {
                        int current = NativeFunction.Natives.GET_AMMO_IN_PED_WEAPON<int>(player, hash);
                        if (current < ammo)
                        {
                            NativeFunction.Natives.SET_PED_AMMO(player, hash, ammo);
                            toppedUp++;
                        }
                    }
                    AddFlashlight(player, entry.Key, hash);
                }
                catch (System.Threading.ThreadAbortException) { throw; }
                catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] loadout: '" + entry.Key + "' failed: " + ex.Message); }
            }
            Game.LogTrivial("[DELIB_Interactions] duty loadout applied: " + given + " given, " + toppedUp + " ammo topped up.");
            if (given > 0 || toppedUp > 0) Game.DisplayNotification("~b~DELIB Interactions~w~: duty loadout equipped.");
        }

        private static void AddFlashlight(Ped player, string name, uint weaponHash)
        {
            string component = null;
            if (Config.LoadoutPistolFlashlight && name.Equals("WEAPON_COMBATPISTOL", StringComparison.OrdinalIgnoreCase)) component = "COMPONENT_AT_PI_FLSH";
            else if (Config.LoadoutRifleFlashlight && name.Equals("WEAPON_CARBINERIFLE", StringComparison.OrdinalIgnoreCase)) component = "COMPONENT_AT_AR_FLSH";
            if (component == null) return;
            uint comp = Game.GetHashKey(component);
            if (!NativeFunction.Natives.HAS_PED_GOT_WEAPON_COMPONENT<bool>(player, weaponHash, comp))
                NativeFunction.Natives.GIVE_WEAPON_COMPONENT_TO_PED(player, weaponHash, comp);
        }
    }
}