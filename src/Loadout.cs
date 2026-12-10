using System;
using System.Collections.Generic;
using System.Text;
using LSPD_First_Response.Mod.API;
using Rage;
using Rage.Native;

namespace DELIB_Interactions
{
    /// <summary>
    /// Duty loadout: gives the configured weapons when the player goes on duty and again after a
    /// respawn while on duty. LSPDFR applies its own inventory around the same time and can wipe
    /// weapons we just gave, so we verify and re-give for a short window afterwards.
    /// Never removes weapons. Settings: DELIB_Interactions.ini [Loadout].
    /// </summary>
    internal static class Loadout
    {
        private static bool _running;
        private static bool _onDuty;
        private static bool _pending;
        private static uint _giveAt;
        private static uint _verifyUntil;
        private static uint _lastEnsure;
        private static bool _wasDown;
        private static uint _lastHandle;
        private static GameFiber _fiber;
        private const int VerifyWindowMs = 25000;

        /// <summary>Flashlight components the player removed on purpose from the self menu; the re-give window must not put them back.</summary>
        internal static readonly HashSet<uint> UserRemovedComponents = new HashSet<uint>();

        internal static void Start()
        {
            _running = true;
            UserRemovedComponents.Clear();
            _onDuty = true; // LSPDFR only loads this plugin while going on duty.
            try
            {
                Functions.OnOnDutyStateChanged += OnDutyChanged;
                Functions.PlayerWentOnDutyFinishedSelection += OnFinishedSelection;
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] loadout: event hookup failed: " + ex.Message); }
            // Plugins are created after "Player went on duty", so the events above may already
            // have fired. Always schedule a give, then verify/re-give for a few seconds in case
            // LSPDFR or another plugin applies its inventory afterwards.
            Schedule(4000);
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
            Schedule(2000); // after LSPDFR has applied its own inventory, then we verify
        }

        private static void Schedule(uint delayMs)
        {
            _giveAt = Game.GameTime + delayMs;
            _pending = true;
            _verifyUntil = _giveAt + (uint)VerifyWindowMs;
        }

        /// <summary>Console command helper: give the loadout right now and re-verify for a few seconds.</summary>
        internal static void GiveNowFromConsole()
        {
            UserRemovedComponents.Clear();
            _onDuty = true;
            Schedule(0);
        }

        private static void Watch()
        {
            while (_running)
            {
                try
                {
                    GameFiber.Sleep(500);
                    if (!Config.LoadoutEnabled || !_onDuty) { _wasDown = false; continue; }
                    Ped player = Game.LocalPlayer.Character;
                    if (player == null || !player.Exists()) continue;

                    // The player ped is replaced or revived on respawn / hospital / bust / outfit swap.
                    if (_lastHandle != 0 && player.Handle.Value != _lastHandle) Schedule(2000);
                    _lastHandle = player.Handle.Value;

                    bool down = player.IsDead || SafeIsBeingArrested();
                    if (down) _wasDown = true;
                    else if (_wasDown)
                    {
                        _wasDown = false;
                        Schedule(2000);
                    }

                    if (down || ScreenBusy()) continue;

                    if (_pending && Game.GameTime >= _giveAt)
                    {
                        _pending = false;
                        EnsureAll(player, true);
                        _lastEnsure = Game.GameTime;
                    }
                    else if (Game.GameTime < _verifyUntil && Game.GameTime - _lastEnsure >= 2000)
                    {
                        _lastEnsure = Game.GameTime;
                        EnsureAll(player, false);
                    }
                }
                catch (System.Threading.ThreadAbortException) { throw; }
                catch (Exception ex)
                {
                    Game.LogTrivial("[DELIB_Interactions] loadout watcher error (kept alive): " + ex);
                    try { GameFiber.Sleep(1000); } catch (System.Threading.ThreadAbortException) { throw; } catch { }
                }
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

        private static bool HasWeapon(Ped player, uint hash)
        {
            try { return NativeFunction.Natives.HAS_PED_GOT_WEAPON<bool>(player, hash, false); }
            catch { return false; }
        }

        private static bool LoadWeaponAsset(uint hash)
        {
            try
            {
                if (NativeFunction.Natives.HAS_WEAPON_ASSET_LOADED<bool>(hash)) return true;
                NativeFunction.Natives.REQUEST_WEAPON_ASSET(hash, 31, 0);
                uint deadline = Game.GameTime + 2500;
                while (Game.GameTime < deadline)
                {
                    if (NativeFunction.Natives.HAS_WEAPON_ASSET_LOADED<bool>(hash)) return true;
                    GameFiber.Yield();
                }
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] loadout: REQUEST_WEAPON_ASSET failed: " + ex.Message); }
            return false;
        }

        /// <summary>Give or top up one weapon. Returns true if the ped has it afterwards.</summary>
        private static bool EnsureWeapon(Ped player, string name, int ammo, StringBuilder detail, ref int given, ref int toppedUp, ref int failed)
        {
            uint hash = Game.GetHashKey(name);
            if (!NativeFunction.Natives.IS_WEAPON_VALID<bool>(hash))
            {
                detail.Append(name).Append("=invalid; ");
                failed++;
                Game.LogTrivial("[DELIB_Interactions] loadout: unknown weapon '" + name + "', skipped.");
                return false;
            }

            // Melee (nightstick, flashlight) often fails to appear if given with 0 ammo.
            int giveAmmo = Math.Max(ammo, 1);
            bool had = HasWeapon(player, hash);
            if (!had)
            {
                LoadWeaponAsset(hash);
                NativeFunction.Natives.GIVE_WEAPON_TO_PED(player, hash, giveAmmo, false, false);
                GameFiber.Yield();
                if (!HasWeapon(player, hash))
                {
                    // Second try through the RAGE inventory API.
                    try { player.Inventory.GiveNewWeapon(new WeaponAsset(name), (short)Math.Min(giveAmmo, short.MaxValue), false); }
                    catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] loadout: GiveNewWeapon " + name + " failed: " + ex.Message); }
                    GameFiber.Yield();
                }
                if (HasWeapon(player, hash))
                {
                    given++;
                    detail.Append(name).Append("=gave; ");
                }
                else
                {
                    failed++;
                    detail.Append(name).Append("=FAILED; ");
                    Game.LogTrivial("[DELIB_Interactions] loadout: gave " + name + " but the ped still doesn't have it.");
                    return false;
                }
            }
            else if (ammo > 0)
            {
                int current = 0;
                try { current = NativeFunction.Natives.GET_AMMO_IN_PED_WEAPON<int>(player, hash); } catch { }
                if (current < ammo)
                {
                    NativeFunction.Natives.SET_PED_AMMO(player, hash, ammo);
                    toppedUp++;
                    detail.Append(name).Append("=ammo ").Append(current).Append("->").Append(ammo).Append("; ");
                }
                else detail.Append(name).Append("=already had; ");
            }
            else detail.Append(name).Append("=already had; ");

            AddFlashlight(player, name, hash);
            try
            {
                // Log the weapon tint (0 = default black, 1 = green, 2 = gold, ...) so a wrongly tinted weapon can be traced.
                int tint = NativeFunction.Natives.GET_PED_WEAPON_TINT_INDEX<int>(player, hash);
                if (tint != 0) detail.Append("(").Append(name).Append(" tint=").Append(tint).Append(") ");
            }
            catch { }
            return true;
        }

        private static void EnsureAll(Ped player, bool announce)
        {
            int given = 0, toppedUp = 0, failed = 0, ok = 0, trunk = 0;
            var detail = new StringBuilder();
            foreach (KeyValuePair<string, int> entry in Config.LoadoutWeapons)
            {
                // DLMT-40: the rifle is taken from the patrol car trunk instead of being handed out on duty.
                if (Config.TrunkEnabled && Config.TrunkRifleOnly &&
                    string.Equals(entry.Key, Config.TrunkRifleWeapon, StringComparison.OrdinalIgnoreCase))
                {
                    trunk++;
                    detail.Append(entry.Key).Append("=in trunk; ");
                    continue;
                }
                try
                {
                    if (EnsureWeapon(player, entry.Key, entry.Value, detail, ref given, ref toppedUp, ref failed)) ok++;
                }
                catch (System.Threading.ThreadAbortException) { throw; }
                catch (Exception ex)
                {
                    failed++;
                    Game.LogTrivial("[DELIB_Interactions] loadout: '" + entry.Key + "' failed: " + ex.Message);
                }
            }
            int total = Config.LoadoutWeapons.Count - trunk;
            Game.LogTrivial("[DELIB_Interactions] duty loadout: " + ok + "/" + total + " present, " + given + " given, " +
                toppedUp + " ammo topped up, " + failed + " failed. " + detail);

            if (!announce && given == 0 && toppedUp == 0) return;
            if (failed == 0 && ok == total)
                Game.DisplayNotification("~b~DELIB Interactions~w~: duty loadout equipped (" + ok + " weapons).");
            else if (given > 0 || announce)
                Game.DisplayNotification("~y~DELIB Interactions~w~: duty loadout " + ok + "/" + total +
                    " weapons present" + (failed > 0 ? " (" + failed + " missing)." : "."));
        }

        /// <summary>Trunk menu: give one weapon with exactly this much ammo (plus the configured flashlight).</summary>
        internal static bool GiveFromTrunk(Ped player, string name, int ammo)
        {
            var detail = new StringBuilder();
            int given = 0, toppedUp = 0, failed = 0;
            bool ok = EnsureWeapon(player, name, ammo, detail, ref given, ref toppedUp, ref failed);
            if (ok)
            {
                try { NativeFunction.Natives.SET_PED_AMMO(player, Game.GetHashKey(name), Math.Max(1, ammo)); } catch { }
            }
            Game.LogTrivial("[DELIB_Interactions] trunk: " + detail);
            return ok;
        }

        private static void AddFlashlight(Ped player, string name, uint weaponHash)
        {
            string component = null;
            if (Config.LoadoutPistolFlashlight && (name.Equals("WEAPON_COMBATPISTOL", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("WEAPON_PISTOL", StringComparison.OrdinalIgnoreCase))) component = "COMPONENT_AT_PI_FLSH";
            else if (Config.LoadoutRifleFlashlight && name.Equals("WEAPON_CARBINERIFLE", StringComparison.OrdinalIgnoreCase)) component = "COMPONENT_AT_AR_FLSH";
            if (component == null) return;
            uint comp = Game.GetHashKey(component);
            if (UserRemovedComponents.Contains(comp)) return;
            if (!NativeFunction.Natives.HAS_PED_GOT_WEAPON_COMPONENT<bool>(player, weaponHash, comp))
                NativeFunction.Natives.GIVE_WEAPON_COMPONENT_TO_PED(player, weaponHash, comp);
        }
    }
}
