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
            // First in the list: only shown when DLIB_callouts has a conversation waiting for this ped.
            InteractionApi.RegisterPedInteraction("Talk", delegate(Ped p) { return DlibDialogueBridge.HasDialogue(p); }, Talk);
            // Only when the Police Computer has a citation/warning written for this ped that hasn't been handed over.
            InteractionApi.RegisterPedInteraction("Hand Citation", delegate(Ped p) { return HandoverBridge.Pending(p) == "Citation"; }, HandOver);
            InteractionApi.RegisterPedInteraction("Hand Warning", delegate(Ped p) { return HandoverBridge.Pending(p) == "Warning"; }, HandOver);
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

            // K9 vehicle + stay/follow (DELIB_K9 v2). On your own vehicle and on the dog itself.
            InteractionApi.RegisterVehicleInteraction("K9: Load into Vehicle", CanK9LoadIntoVehicle, delegate(Vehicle v) { K9Load(v); });
            InteractionApi.RegisterVehicleInteraction("K9: Exit Vehicle", delegate(Vehicle v) { return v.Exists() && K9Bridge.PartnerVehicle() == v; }, delegate(Vehicle v) { K9Exit(); });
            InteractionApi.RegisterPedInteraction("K9: Stay", delegate(Ped p) { return K9Bridge.IsPartner(p) && !K9Bridge.IsInVehicle() && !K9Bridge.IsStaying(); }, delegate(Ped p) { K9Toggle(); });
            InteractionApi.RegisterPedInteraction("K9: Follow", delegate(Ped p) { return K9Bridge.IsPartner(p) && !K9Bridge.IsInVehicle() && K9Bridge.IsStaying(); }, delegate(Ped p) { K9Toggle(); });
            // Shown whenever the dog is out; the click loads it only into a nearby police/emergency unit
            // (class 18 or police flag) and otherwise just shows a notification.
            InteractionApi.RegisterPedInteraction("K9: Load into Vehicle", delegate(Ped p) { return K9Bridge.IsPartner(p) && !K9Bridge.IsInVehicle(); }, delegate(Ped p) { K9Load(PoliceLoadVehicle()); });
            InteractionApi.RegisterPedInteraction("K9: Exit Vehicle", delegate(Ped p) { return K9Bridge.IsPartner(p) && K9Bridge.IsInVehicle(); }, delegate(Ped p) { K9Exit(); });

            // DLMT-40: patrol car trunk radial (only when standing at the back of a police vehicle).
            TrunkMenu.Register();
        }

        /// <summary>The player's current vehicle, or the last one they drove.</summary>
        private static Vehicle PlayersVehicle()
        {
            try
            {
                Ped player = Game.LocalPlayer.Character;
                if (player == null || !player.Exists()) return null;
                Vehicle v = player.CurrentVehicle;
                if (v == null || !v.Exists()) v = player.LastVehicle;
                return v != null && v.Exists() ? v : null;
            }
            catch { return null; }
        }

        private static bool CanK9LoadIntoVehicle(Vehicle v)
        {
            // From outside or inside: only a police/emergency vehicle the dog can actually be loaded into.
            return IsK9Vehicle(v) && K9Bridge.CanLoadInto(v);
        }

        /// <summary>The K9 only rides in police / emergency units: GTA's police flag or vehicle class 18 (Emergency).</summary>
        private static bool IsK9Vehicle(Vehicle v)
        {
            if (v == null || !v.Exists()) return false;
            try { if (v.IsPoliceVehicle) return true; } catch { }
            try { return NativeFunction.Natives.GET_VEHICLE_CLASS<int>(v) == 18; }
            catch { return false; }
        }

        /// <summary>Nearest police/emergency vehicle for the dog (DELIB_K9's pick, else the player's own if it qualifies), or null.</summary>
        internal static Vehicle PoliceLoadVehicleForK9() { return PoliceLoadVehicle(); }

        private static Vehicle PoliceLoadVehicle()
        {
            Vehicle v = K9Bridge.NearestLoadVehicle();
            if (IsK9Vehicle(v)) return v;
            v = PlayersVehicle();
            return IsK9Vehicle(v) ? v : null;
        }

        internal const string K9MissingText = K9Missing;
        private const string K9Missing = "~y~DELIB Interactions~w~: needs an up-to-date ~b~DELIB_K9~w~ with a deployed dog.";

        internal static void K9Load(Vehicle v)
        {
            if (v == null || !IsK9Vehicle(v)) { Game.DisplayNotification("~y~DELIB Interactions~w~: no police or emergency vehicle nearby for the K9."); return; }
            if (K9Bridge.LoadInto(v) == null) Game.DisplayNotification(K9Missing);
        }

        internal static void K9Exit()
        {
            if (K9Bridge.ExitVehicle() == null) Game.DisplayNotification(K9Missing);
        }

        internal static void K9Toggle()
        {
            if (K9Bridge.ToggleStayFollow() == null) Game.DisplayNotification(K9Missing);
        }

        /// <summary>Called on unload: let go of anyone we are still holding.</summary>
        internal static void Cleanup()
        {
            try
            {
                Ped held = _grabbedPed;
                if (held != null) ReleaseGrab(held);
                else _grabbedPed = null;
            }
            catch { }
            try { TrunkMenu.Cleanup(); } catch { }
            lock (ActionLock) { _actionBusy = false; }
        }

        /// <summary>Trunk/hood only on vehicles that really have that door (no bikes, boats, aircraft).</summary>
        internal static bool HasDoor(Vehicle vehicle, int doorIndex, string boneName)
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

        // ---------------- Animations used by Arrest / Search ----------------
        // Dicts/clips are the ones Policing Redefined itself uses, so they exist in the game files.
        private const string CuffDict = "mp_arresting";          // a_uncuff = officer cuffing motion, idle = hands behind back
        // Kneel / hands-up poses that must never stay on a ped we search (GTA "busted" and the
        // random@arrests kneel set PR and ambient AI use). Search stops them and keeps the ped standing.
        private static readonly string[][] KneelAnims =
        {
            new[] { "busted", "idle_a" }, new[] { "busted", "idle_2_hands_up" },
            new[] { "random@arrests", "idle_2_kneel" }, new[] { "random@arrests", "kneeling_arrest_idle" },
            new[] { "random@arrests@busted", "idle_a" }, new[] { "random@arrests@busted", "enter" },
            new[] { "random@getawaydriver", "idle_2_hands_up" }, new[] { "random@getawaydriver", "idle_a" },
            new[] { "missminuteman_1ig_2", "handsup_base" },
        };

        private static void StopKneelAnims(Ped ped)
        {
            if (ped == null || !ped.Exists()) return;
            foreach (string[] a in KneelAnims)
            {
                try
                {
                    if (NativeFunction.Natives.IS_ENTITY_PLAYING_ANIM<bool>(ped, a[0], a[1], 3))
                        NativeFunction.Natives.STOP_ANIM_TASK(ped, a[0], a[1], 2f);
                }
                catch { }
            }
        }
        private const string FriskDict = "anim@gangops@facility@servers@bodysearch@"; // player_search = frisk
        private const string CarSearchDict = "missexile3";       // ex03_dingy_search_case_base_michael = lean in and rummage
        private const string CarSearchClip = "ex03_dingy_search_case_base_michael";
        private const string FallbackScenario = "CODE_HUMAN_POLICE_INVESTIGATE";

        private static bool PlayerOk(Ped player)
        {
            return player != null && player.Exists() && player.IsAlive && !player.IsInAnyVehicle(false) && !player.IsRagdoll;
        }

        private static void Arrest(Ped ped)
        {
            if (!TryBeginAction()) return;
            Ped player = Game.LocalPlayer.Character;
            bool ownAnim = false;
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

                // 1) PR's own animated arrest (suspect turns, officer cuffs, cuffs prop).
                bool prStarted = false;
                if (PRBridge.ArrestAnimated(ped, player))
                {
                    uint startBy = Game.GameTime + 2500;
                    while (Game.GameTime < startBy && ped.Exists())
                    {
                        if (PRBridge.IsPedGettingArrested(ped) || PRBridge.IsPedArrested(ped)) { prStarted = true; break; }
                        GameFiber.Sleep(100);
                    }
                    if (prStarted)
                    {
                        // Wait for PR's cuffing to finish. If PR's task stops without an arrest
                        // (player moved away, suspect resisted), treat it as cancelled.
                        uint doneBy = Game.GameTime + 20000;
                        int idleTicks = 0;
                        while (Game.GameTime < doneBy && ped.Exists() && player.Exists() && player.IsAlive)
                        {
                            bool getting = PRBridge.IsPedGettingArrested(ped);
                            bool arrested = PRBridge.IsPedArrested(ped);
                            if (arrested && !getting) break;
                            idleTicks = (!getting && !arrested) ? idleTicks + 1 : 0;
                            if (idleTicks >= 8) break;
                            GameFiber.Sleep(150);
                        }
                        if (ped.Exists() && !PRBridge.IsPedArrested(ped))
                        {
                            Game.DisplayNotification("~y~DELIB Interactions~w~: arrest interrupted.");
                            return;
                        }
                    }
                    else Game.LogTrivial("[DELIB_Interactions] PR animated arrest didn't start; using DELIB cuffing animation.");
                }

                // 2) Fallback: our own cuffing animation, then PR's public arrest.
                if (ped.Exists() && !PRBridge.IsPedArrested(ped) && !PRBridge.IsPedGettingArrested(ped))
                {
                    ownAnim = true;
                    Func<bool> ok = delegate { return PlayerOk(player) && ped.Exists() && ped.IsAlive && !Anim.PlayerWantsOut(); };

                    // Suspect turns its back to the officer.
                    float away = Anim.HeadingTo(player.Position, ped.Position);
                    try { NativeFunction.Natives.TASK_ACHIEVE_HEADING(ped, away, 1500); } catch { }
                    if (!Anim.Wait(1000, ok)) { Game.DisplayNotification("~y~DELIB Interactions~w~: arrest cancelled."); return; }

                    Vector3 behind = ped.GetOffsetPosition(new Vector3(0f, -0.96f, 0f));
                    Anim.WalkTo(player, behind, ped.Heading, 4000, ok);
                    if (!ok()) { Game.DisplayNotification("~y~DELIB Interactions~w~: arrest cancelled."); return; }
                    player.Heading = ped.Heading;

                    Anim.Play(ped, CuffDict, "idle", -1, Anim.UpperBodyLoop);     // hands behind back
                    if (Anim.Play(player, CuffDict, "a_uncuff", -1, Anim.Normal)) // officer cuffing motion
                    {
                        int ms = Math.Max(1500, Math.Min(6000, Anim.DurationMs(CuffDict, "a_uncuff", 3500)));
                        if (!Anim.Wait(ms, ok)) { Game.DisplayNotification("~y~DELIB Interactions~w~: arrest cancelled."); return; }
                    }
                    Anim.Stop(player, CuffDict, "a_uncuff");

                    if (!PRBridge.Arrest(ped))
                    {
                        Game.DisplayNotification("~r~DELIB Interactions~w~: Policing Redefined refused the arrest. See RagePluginHook.log.");
                        return;
                    }
                    uint deadline = Game.GameTime + 6000;
                    while (Game.GameTime < deadline && ped.Exists() && !PRBridge.IsPedArrested(ped))
                        GameFiber.Sleep(100);
                    // Keep the hands behind the back if PR didn't apply its own cuffed pose.
                    if (ped.Exists() && PRBridge.IsPedArrested(ped) && !Anim.IsPlaying(ped, CuffDict, "idle"))
                        Anim.Play(ped, CuffDict, "idle", -1, Anim.UpperBodyLoop);
                }

                if (ped.Exists() && PRBridge.IsPedArrested(ped))
                    Game.DisplayNotification("~b~DELIB Interactions~w~: suspect ~g~under arrest~w~. Use Policing Redefined to escort or transport.");
                else
                    Game.DisplayNotification("~y~DELIB Interactions~w~: arrest started; Policing Redefined hasn't confirmed it yet.");
            }
            catch (System.Threading.ThreadAbortException) { throw; }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] arrest failed: " + ex); }
            finally
            {
                if (ownAnim)
                {
                    Anim.Stop(player, CuffDict, "a_uncuff");
                    // Interrupted before the arrest went through: release the hands-behind-back pose.
                    if (ped != null && ped.Exists() && !PRBridge.IsPedArrested(ped)) Anim.Stop(ped, CuffDict, "idle");
                }
                EndAction();
            }
        }

        private static void Search(Ped ped)
        {
            if (!TryBeginAction()) return;
            Ped player = Game.LocalPlayer.Character;
            bool playerAnim = false, playerScenario = false;
            bool heldPed = false;
            try
            {
                if (!ValidateTarget(ped, "Search")) return;
                bool cuffed = PRBridge.IsPedArrested(ped);

                // Do not call PR SetPedAsStopped (or any PR stop/kneel call) — that puts the suspect on
                // their knees. No hands-up / kneel anim either: the suspect just stands still, facing
                // away, while being frisked (a cuffed suspect keeps the hands-behind-back upper-body pose).
                try { ped.BlockPermanentEvents = true; heldPed = true; } catch { }
                try { if (ped.Tasks != null) ped.Tasks.ClearImmediately(); } catch { }
                StopKneelAnims(ped);
                try { NativeFunction.Natives.TASK_STAND_STILL(ped, -1); } catch { }

                Func<bool> ok = delegate { return PlayerOk(player) && ped.Exists() && ped.IsAlive && !Anim.PlayerWantsOut(); };

                float away = Anim.HeadingTo(player.Position, ped.Position);
                try { NativeFunction.Natives.TASK_ACHIEVE_HEADING(ped, away, 1500); } catch { }
                if (!Anim.Wait(800, ok)) { Game.DisplayNotification("~y~Search~w~: cancelled."); return; }
                StopKneelAnims(ped);
                try { NativeFunction.Natives.TASK_STAND_STILL(ped, -1); } catch { }
                if (cuffed)
                    Anim.Play(ped, CuffDict, "idle", -1, Anim.UpperBodyLoop); // hands behind the back, still standing

                // Officer steps in behind the suspect and frisks them.
                Vector3 behind = ped.GetOffsetPosition(new Vector3(0f, -0.8f, 0f));
                Anim.WalkTo(player, behind, ped.Heading, 4000, ok);
                if (!ok()) { Game.DisplayNotification("~y~Search~w~: cancelled."); return; }
                player.Heading = Anim.HeadingTo(player.Position, ped.Position);

                int friskMs;
                if (Anim.Play(player, FriskDict, "player_search", -1, Anim.Normal))
                {
                    playerAnim = true;
                    friskMs = Math.Max(3000, Math.Min(9000, Anim.DurationMs(FriskDict, "player_search", 5000)));
                }
                else
                {
                    playerScenario = Anim.Scenario(player, FallbackScenario);
                    friskMs = 4500;
                }
                if (!Anim.Wait(friskMs, ok)) { Game.DisplayNotification("~y~Search~w~: cancelled."); return; }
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
                FieldTest.RecordSearch(ped, null, items, "Left Alt search");
                ShowItems("Search results", items);
            }
            catch (System.Threading.ThreadAbortException) { throw; }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] search failed: " + ex); }
            finally
            {
                if (playerAnim) Anim.Stop(player, FriskDict, "player_search");
                if (playerScenario) { try { if (player.Exists()) player.Tasks.Clear(); } catch { } }
                StopKneelAnims(ped);
                try
                {
                    if (ped != null && ped.Exists() && heldPed && !PRBridge.IsPedArrested(ped))
                    {
                        ped.BlockPermanentEvents = false;
                        if (ped.Tasks != null) ped.Tasks.Clear();
                    }
                }
                catch { }
                EndAction();
            }
        }
        // Verified escort poses (GTA Explorer / GtaHash / FiveForge). arrested_spin_* is a one-shot turn, not a hold.
        private const string CuffWalkDict = "anim@move_m@prisoner_cuffed";
        private const string CuffWalkClip = "idle";
        private const string CuffIdleDict = "mp_arresting";
        private const string CuffIdleClip = "idle";
        private static string _grabAnimDict;
        private static string _grabAnimClip;

        private static void Grab(Ped ped)
        {
            if (!ped.Exists() || ped.IsDead) return;
            try
            {
                // PedAPI exposes IsPedGrabbed only — no public StartGrab/Escort — so we attach ourselves.
                if (PRBridge.IsPedGrabbed(ped) && !IsGrabbed(ped))
                {
                    Game.DisplayNotification("~y~DELIB Interactions~w~: Policing Redefined is already escorting this person.");
                    return;
                }
                if (_grabbedPed != null && _grabbedPed.Exists()) ReleaseGrab(_grabbedPed);
                Ped player = Game.LocalPlayer.Character;
                if (player == null || !player.Exists()) return;
                if (ped.Tasks != null) ped.Tasks.ClearImmediately();
                try { NativeFunction.Natives.CLEAR_PED_TASKS_IMMEDIATELY(ped); } catch { }
                try { NativeFunction.Natives.SET_BLOCKING_OF_NON_TEMPORARY_EVENTS(ped, true); } catch { }

                // Attach to the player's root (bone 0), not SKEL_Pelvis (11816). The pelvis bone's local
                // axes are not upright, so rotation 0,0,0 there laid the ped horizontal at the waist.
                // Entity space: X = right, Y = forward, Z = up. 0.35/0.4/0 is side-by-side at the right arm.
                NativeFunction.Natives.ATTACH_ENTITY_TO_ENTITY(ped, player, 0,
                    0.35f, 0.4f, 0f, 0f, 0f, 0f, false, false, false, true, 2, true);

                _grabbedPed = ped;
                Ped held = ped;
                GameFiber.StartNew(delegate { StartGrabAnim(held); }, "DELIB_Interactions grab anim");
                Game.DisplayNotification("~b~DELIB Interactions~w~: escorting. Use Release to let go.");
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] grab failed: " + ex); }
        }

        // PR-style escort: the held ped stays attached beside the player (so it can't drift or be
        // pushed off), but its legs follow the player's movement: the cuffed walk clip plays while the
        // player moves (anim rate matched to the player's speed) and the cuffed idle plays while the
        // player stands still. Before this, one looping clip played and the ped slid along.
        private const string CuffWalkMoveClip = "walk";
        private const float EscortWalkSpeed = 1.25f; // m/s the walk clip is authored at (approx.)
        private const float EscortMovingAbove = 0.35f; // m/s player speed that counts as walking

        private static void StartGrabAnim(Ped ped)
        {
            try
            {
                if (ped == null || !ped.Exists() || _grabbedPed != ped) return;
                bool cuffDict = LoadAnimDict(CuffWalkDict);
                bool arrestDict = LoadAnimDict(CuffIdleDict);
                if (!cuffDict && !arrestDict)
                {
                    Game.LogTrivial("[DELIB_Interactions] grab: both escort dicts failed to load.");
                    return;
                }
                Game.LogTrivial("[DELIB_Interactions] grab: attach root offset 0.35,0.4,0 rot 0,0,0, escort walk/idle follows player movement.");

                bool? moving = null; // last state we played
                uint lastLog = 0;
                while (ped.Exists() && _grabbedPed == ped && ped.IsAlive)
                {
                    Ped player = Game.LocalPlayer.Character;
                    if (player == null || !player.Exists()) break;
                    bool attached = true;
                    try { attached = NativeFunction.Natives.IS_ENTITY_ATTACHED_TO_ENTITY<bool>(ped, player); } catch { }
                    if (!attached) { Game.LogTrivial("[DELIB_Interactions] grab: ped no longer attached; escort anim loop stopped."); break; }
                    float speed = 0f;
                    try { speed = NativeFunction.Natives.GET_ENTITY_SPEED<float>(player); } catch { }
                    bool nowMoving = speed > EscortMovingAbove;

                    if (moving != nowMoving || !IsPlayingGrabClip(ped))
                    {
                        if (nowMoving) PlayEscortClip(ped, true, cuffDict, arrestDict);
                        else PlayEscortClip(ped, false, cuffDict, arrestDict);
                        moving = nowMoving;
                        if (Game.GameTime - lastLog > 10000)
                        {
                            lastLog = Game.GameTime;
                            Game.LogTrivial("[DELIB_Interactions] grab: escort clip " + _grabAnimDict + "/" + _grabAnimClip +
                                " (player speed " + speed.ToString("0.0") + ").");
                        }
                    }
                    if (nowMoving && !string.IsNullOrEmpty(_grabAnimDict))
                    {
                        // Match the leg cadence to the player: slow walk .. jog.
                        float rate = Math.Max(0.6f, Math.Min(2.2f, speed / EscortWalkSpeed));
                        try { NativeFunction.Natives.SET_ENTITY_ANIM_SPEED(ped, _grabAnimDict, _grabAnimClip, rate); } catch { }
                    }
                    GameFiber.Sleep(100);
                }
            }
            catch (System.Threading.ThreadAbortException) { }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] grab anim failed: " + ex.Message); }
        }

        private static bool IsPlayingGrabClip(Ped ped)
        {
            if (string.IsNullOrEmpty(_grabAnimDict)) return false;
            try { return NativeFunction.Natives.IS_ENTITY_PLAYING_ANIM<bool>(ped, _grabAnimDict, _grabAnimClip, 3); }
            catch { return false; }
        }

        /// <summary>Walk or idle escort clip. Tries the prisoner_cuffed set first, then mp_arresting.</summary>
        private static void PlayEscortClip(Ped ped, bool walk, bool cuffDict, bool arrestDict)
        {
            string oldDict = _grabAnimDict, oldClip = _grabAnimClip;
            string[][] options = walk
                ? new[] { new[] { CuffWalkDict, CuffWalkMoveClip }, new[] { CuffIdleDict, "walk" } }
                : new[] { new[] { CuffWalkDict, CuffWalkClip }, new[] { CuffIdleDict, CuffIdleClip } };
            foreach (string[] o in options)
            {
                if (o[0] == CuffWalkDict && !cuffDict) continue;
                if (o[0] == CuffIdleDict && !arrestDict) continue;
                if (!PlayGrabAnim(ped, o[0], o[1])) continue;
                GameFiber.Yield();
                bool playing = false;
                try { playing = NativeFunction.Natives.IS_ENTITY_PLAYING_ANIM<bool>(ped, o[0], o[1], 3); } catch { }
                if (!playing) continue; // clip missing from this dict: try the next one
                if (!string.IsNullOrEmpty(oldDict) && (oldDict != o[0] || oldClip != o[1]))
                {
                    try { NativeFunction.Natives.STOP_ANIM_TASK(ped, oldDict, oldClip, 4f); } catch { }
                }
                _grabAnimDict = o[0];
                _grabAnimClip = o[1];
                return;
            }
        }

        private static bool PlayGrabAnim(Ped ped, string dict, string clip)
        {
            if (ped == null || !ped.Exists() || !LoadAnimDict(dict)) return false;
            try
            {
                NativeFunction.Natives.TASK_PLAY_ANIM(ped, dict, clip, 8f, -8f, -1, 1, 0f, false, false, false);
                NativeFunction.Natives.SET_PED_KEEP_TASK(ped, true);
                return true;
            }
            catch { return false; }
        }

        private static bool LoadAnimDict(string dict)
        {
            try
            {
                NativeFunction.Natives.REQUEST_ANIM_DICT(dict);
                uint deadline = Game.GameTime + 1500;
                while (!NativeFunction.Natives.HAS_ANIM_DICT_LOADED<bool>(dict) && Game.GameTime < deadline)
                    GameFiber.Yield();
                return NativeFunction.Natives.HAS_ANIM_DICT_LOADED<bool>(dict);
            }
            catch { return false; }
        }

        private static void ReleaseGrab(Ped ped)
        {
            try
            {
                if (ped != null && ped.Exists())
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(_grabAnimDict))
                            NativeFunction.Natives.STOP_ANIM_TASK(ped, _grabAnimDict, _grabAnimClip, 2f);
                    }
                    catch { }
                    try { NativeFunction.Natives.CLEAR_PED_TASKS(ped); } catch { }
                    try { NativeFunction.Natives.SET_PED_KEEP_TASK(ped, false); } catch { }
                    try { NativeFunction.Natives.SET_BLOCKING_OF_NON_TEMPORARY_EVENTS(ped, false); } catch { }
                    NativeFunction.Natives.DETACH_ENTITY(ped, true, true);
                }
                if (_grabbedPed == ped) _grabbedPed = null;
                _grabAnimDict = null;
                _grabAnimClip = null;
                Game.LogTrivial("[DELIB_Interactions] grab released.");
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
                if (!PRBridge.IsPedArrested(ped)) Anim.Stop(ped, CuffDict, "idle");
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

        private static bool DoorValid(Vehicle v, int door)
        {
            try { return NativeFunction.Natives.GET_IS_DOOR_VALID<bool>(v, door); } catch { return false; }
        }

        private static void SearchVehicle(Vehicle vehicle)
        {
            if (!TryBeginAction()) return;
            Ped player = Game.LocalPlayer.Character;
            var opened = new List<int>();
            bool playerAnim = false, playerScenario = false;
            try
            {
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

                Func<bool> ok = delegate
                {
                    return PlayerOk(player) && vehicle.Exists() && !vehicle.IsDead && vehicle.Speed < 1f && !Anim.PlayerWantsOut();
                };

                // Open every door the vehicle has (0-3 side doors, 4 hood, 5 trunk, 6-7 extras) at once.
                // The player stays where they stand: face the vehicle, no walk-to-door tasks.
                for (int door = 0; door <= 7; door++)
                {
                    if (!DoorValid(vehicle, door)) continue;
                    float ratio = 0f;
                    try { ratio = NativeFunction.Natives.GET_VEHICLE_DOOR_ANGLE_RATIO<float>(vehicle, door); } catch { }
                    if (ratio < 0.1f)
                    {
                        try { NativeFunction.Natives.SET_VEHICLE_DOOR_OPEN(vehicle, door, false, false); opened.Add(door); } catch { }
                    }
                }
                try { NativeFunction.Natives.TASK_TURN_PED_TO_FACE_ENTITY(player, vehicle, 800); } catch { }
                Anim.Wait(600, ok);

                bool done = false;
                if (ok())
                {
                    Game.DisplaySubtitle("Searching the vehicle...", 4500);
                    playerAnim = Anim.Play(player, CarSearchDict, CarSearchClip, 4500, Anim.Loop, 2f, -2f);
                    if (!playerAnim) playerScenario = Anim.Scenario(player, FallbackScenario);
                    done = Anim.Wait(4500, ok);
                    if (playerAnim) { Anim.Stop(player, CarSearchDict, CarSearchClip); playerAnim = false; }
                    if (playerScenario) { try { player.Tasks.Clear(); } catch { } playerScenario = false; }
                }
                if (done)
                {
                    // Same as before: doors we opened are shut again once the search is done.
                    foreach (int door in opened)
                    {
                        try { NativeFunction.Natives.SET_VEHICLE_DOOR_SHUT(vehicle, door, false); } catch { }
                    }
                    opened.Clear();
                }

                if (!ok() && (vehicle.Exists() && !vehicle.IsDead))
                {
                    Game.DisplayNotification("~y~Vehicle search~w~: cancelled.");
                    return;
                }
                if (!vehicle.Exists()) return;

                List<PRBridge.FoundItem> items = PRBridge.GetVehicleSearchItems(vehicle);
                if (items == null)
                {
                    Game.DisplayNotification("~b~Vehicle search~w~: nothing obvious in plain view." +
                        "~n~~c~(Install Policing Redefined for full vehicle contents.)");
                    return;
                }
                FieldTest.RecordSearch(null, vehicle, items, "Left Alt vehicle search");
                ShowItems("Vehicle search: " + vehicle.Model.Name, items);
            }
            catch (System.Threading.ThreadAbortException) { throw; }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] vehicle search failed: " + ex); }
            finally
            {
                if (playerAnim) Anim.Stop(player, CarSearchDict, CarSearchClip);
                if (playerScenario) { try { if (player.Exists()) player.Tasks.Clear(); } catch { } }
                if (vehicle != null && vehicle.Exists())
                    foreach (int door in opened)
                    {
                        try { NativeFunction.Natives.SET_VEHICLE_DOOR_SHUT(vehicle, door, false); } catch { }
                    }
                EndAction();
            }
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

        // ---------------- Hand Citation / Hand Warning (Police Computer, optional) ----------------

        private const string GiveDict = "mp_common";
        private const string GiveClip = "givetake1_a";   // giver
        private const string TakeClip = "givetake1_b";   // receiver

        private static void HandOver(Ped ped)
        {
            if (!TryBeginAction()) return;
            Ped player = Game.LocalPlayer.Character;
            bool playerAnim = false, pedAnim = false;
            try
            {
                if (ped == null || !ped.Exists() || ped.IsDead || player == null || !player.Exists() || player.IsDead) return;
                string type = HandoverBridge.Pending(ped);
                if (type == null) { Game.DisplaySubtitle("~y~Nothing to hand over.", 1500); return; }
                if (player.IsInAnyVehicle(false))
                {
                    Game.DisplayNotification("~y~DELIB Interactions~w~: get out of the vehicle to hand it over.");
                    return;
                }
                string name = HandoverBridge.Name(ped);
                if (string.IsNullOrEmpty(name))
                {
                    try { var persona = Functions.GetPersonaForPed(ped); if (persona != null) name = persona.FullName; } catch { }
                }
                if (string.IsNullOrEmpty(name)) name = "the subject";

                Func<bool> ok = delegate { return PlayerOk(player) && ped.Exists() && !ped.IsDead && !Anim.PlayerWantsOut(); };

                // Walk up: in front of them on foot, or beside their door when seated.
                Vector3 stand;
                Vehicle seat = ped.IsInAnyVehicle(false) ? ped.CurrentVehicle : null;
                if (seat != null && seat.Exists())
                {
                    Vector3 local = seat.GetPositionOffset(ped.Position);
                    Vector3 min, max;
                    seat.Model.GetDimensions(out min, out max);
                    float side = local.X < 0f ? min.X - 0.6f : max.X + 0.6f;
                    stand = seat.GetOffsetPosition(new Vector3(side, local.Y + 0.2f, 0f));
                }
                else
                {
                    Vector3 toPlayer = player.Position - ped.Position;
                    toPlayer.Z = 0f;
                    if (toPlayer.Length() < 0.1f) toPlayer = ped.ForwardVector;
                    toPlayer.Normalize();
                    stand = ped.Position + toPlayer * 0.95f;
                }
                if (player.Position.DistanceTo2D(stand) > 0.5f)
                {
                    Anim.NavTo(player, stand, 7000, ok, 0.45f);
                    if (!ok()) { Game.DisplayNotification("~y~Hand " + type.ToLowerInvariant() + "~w~: cancelled."); return; }
                }

                // Face each other.
                try { NativeFunction.Natives.TASK_TURN_PED_TO_FACE_ENTITY(player, ped, 900); } catch { }
                if (seat == null)
                {
                    try { NativeFunction.Natives.TASK_TURN_PED_TO_FACE_ENTITY(ped, player, 900); } catch { }
                }
                if (!Anim.Wait(800, ok)) { Game.DisplayNotification("~y~Hand " + type.ToLowerInvariant() + "~w~: cancelled."); return; }

                // Paper hand-off: giver on the officer, receiver on the subject (upper body when seated).
                int giveMs = Anim.DurationMs(GiveDict, GiveClip, 2200);
                playerAnim = Anim.Play(player, GiveDict, GiveClip, giveMs, Anim.Normal, 4f, -4f);
                pedAnim = Anim.Play(ped, GiveDict, TakeClip, giveMs, seat != null ? (16 | 32) : Anim.Normal, 4f, -4f);
                bool done = Anim.Wait(Math.Min(giveMs, 3500), ok);
                if (!done) { Game.DisplayNotification("~y~Hand " + type.ToLowerInvariant() + "~w~: cancelled."); return; }

                HandoverBridge.MarkDelivered(ped);
                Game.DisplayNotification("~b~" + type + "~w~ handed to " + name + ".");
                Game.LogTrivial("[DELIB_Interactions] " + type + " handed to " + name + ".");
                DlibDialogueBridge.NotifyHandover(ped, type);
            }
            catch (System.Threading.ThreadAbortException) { throw; }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] hand over failed: " + ex); }
            finally
            {
                if (playerAnim) Anim.Stop(player, GiveDict, GiveClip);
                if (pedAnim) Anim.Stop(ped, GiveDict, TakeClip);
                EndAction();
            }
        }

        // ---------------- Talk (DLIB_callouts conversations, optional) ----------------

        private static void Talk(Ped ped)
        {
            if (!DlibDialogueBridge.StartDialogue(ped))
                Game.DisplaySubtitle("~y~They don't want to talk right now.", 1800);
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
