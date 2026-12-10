using System;
using System.Collections.Generic;
using Rage;
using Rage.Native;

namespace DELIB_Interactions
{
    /// <summary>
    /// DLMT-40 trunk radial. Left Alt at the back of a police vehicle, click "Trunk Gear": the trunk opens and the
    /// car's radial switches to rifle / field test / spike strip / cones / flares. Release Left Alt or click Back to leave.
    /// </summary>
    internal static class TrunkMenu
    {
        private const string TrunkDict = "mini@repair";
        private const string TrunkClip = "fixing_a_player";
        private const string PlaceDict = "pickup_object";
        private const string PlaceClip = "putdown_low";
        private const string TestDict = "amb@prop_human_parking_meter@male@base";
        private const string TestClip = "base";
        private const uint Unarmed = 0xA2719263u;

        private static readonly object Sync = new object();
        private static int _storedRifleAmmo = -1;
        private static bool _carryingSpikes;
        private static Rage.Object _spike;
        private static float _spikeHalfX, _spikeHalfY;
        private static readonly List<Rage.Object> Cones = new List<Rage.Object>();
        private static readonly List<Rage.Object> Flares = new List<Rage.Object>();
        private static readonly List<int> FlareFx = new List<int>();
        private static uint _flaresOutAt;
        private static GameFiber _watch;

        internal static bool CarryingSpikeStrip { get { return _carryingSpikes; } }

        internal static void Register()
        {
            if (!Config.TrunkEnabled) return;
            InteractionApi.RegisterVehicleInteraction("Trunk Gear", CanOpen, Open);
        }

        // ------------------------------------------------------------------ open

        private static Vector3 Dims(Vehicle v)
        {
            try { Vector3 d = v.Model.Dimensions; if (d.Y > 1f) return d; } catch { }
            return new Vector3(2f, 4.8f, 1.5f);
        }

        private static Vector3 LocalOffset(Entity e, Vector3 world)
        {
            return NativeFunction.Natives.GET_OFFSET_FROM_ENTITY_GIVEN_WORLD_COORDS<Vector3>(e, world.X, world.Y, world.Z);
        }

        /// <summary>Police vehicle, player on foot and standing behind it.</summary>
        internal static bool AtTrunk(Vehicle v)
        {
            if (v == null || !Config.TrunkEnabled) return false;
            try { return CanOpen(v); } catch { return false; }
        }

        private static bool CanOpen(Vehicle v)
        {
            Ped player = Game.LocalPlayer.Character;
            if (v == null || !v.Exists() || v.IsDead || player == null || !player.Exists() || player.IsInAnyVehicle(false)) return false;
            if (!PoliceCheck.IsPoliceVehicle(v)) return false;
            try
            {
                if (v.IsBike || v.IsBicycle || v.IsHelicopter || v.IsBoat || v.IsPlane) return false;
            }
            catch { }
            Vector3 d = Dims(v);
            Vector3 local = LocalOffset(v, player.Position);
            float half = d.Y / 2f;
            return local.Y < -half + 1.3f && local.Y > -half - 2.2f && Math.Abs(local.X) < d.X / 2f + 0.7f;
        }

        private static void Open(Vehicle v)
        {
            Ped player = Game.LocalPlayer.Character;
            if (!CanOpen(v)) return;
            try { NativeFunction.Natives.TASK_TURN_PED_TO_FACE_ENTITY(player, v, 900); } catch { }
            try
            {
                if (NativeFunction.Natives.GET_IS_DOOR_VALID<bool>(v, 5))
                    NativeFunction.Natives.SET_VEHICLE_DOOR_OPEN(v, 5, false, false);
            }
            catch { }
            InteractionEngine.OpenSubMenu(v, "TRUNK", delegate { return BuildOptions(v); });
            Game.LogTrivial("[DELIB_Interactions] trunk menu opened on " + v.Model.Name + ".");
        }

        private static List<InteractionOption> BuildOptions(Vehicle v)
        {
            var list = new List<InteractionOption>();
            Ped player = Game.LocalPlayer.Character;
            bool hasRifle = player != null && player.Exists() && HasRifle(player);
            list.Add(new InteractionOption(hasRifle ? "Stow Rifle" : "Equip Rifle", delegate { ToggleRifle(v); }));

            int pending = player != null && player.Exists() ? FieldTest.PendingCount(player.Position, Config.FieldTestRangeMeters) : 0;
            list.Add(new InteractionOption(pending > 0 ? "Field Test (" + pending + ")" : "Field Test", delegate { RunFieldTest(v); }));

            string spikeLabel = _carryingSpikes ? "Return Spikes" : (SpikeExists() ? "Pick Up Spikes" : "Take Spikes");
            list.Add(new InteractionOption(spikeLabel, delegate { SpikeFromTrunk(v); }));

            bool cones;
            bool flares;
            lock (Sync) { cones = Cones.Count > 0; flares = Flares.Count > 0; }
            list.Add(new InteractionOption(cones ? "Pick Up Cones" : "Set Cones", delegate { ToggleCones(v); }));
            list.Add(new InteractionOption(flares ? "Put Out Flares" : "Light Flares", delegate { ToggleFlares(v); }));
            list.Add(new InteractionOption("Close Trunk", delegate
            {
                try { if (v.Exists()) NativeFunction.Natives.SET_VEHICLE_DOOR_SHUT(v, 5, false); } catch { }
                InteractionEngine.CloseSubMenu();
            }));
            return list;
        }

        private static bool PlayerOk(Ped p) { return p != null && p.Exists() && p.IsAlive && !p.IsInAnyVehicle(false); }

        private static void TrunkAnim(Ped player, int ms)
        {
            bool played = Anim.Play(player, TrunkDict, TrunkClip, -1, Anim.Normal);
            Anim.Wait(ms, delegate { return PlayerOk(player); });
            if (played) Anim.Stop(player, TrunkDict, TrunkClip);
        }

        // ------------------------------------------------------------------ rifle

        private static bool HasRifle(Ped player)
        {
            try { return NativeFunction.Natives.HAS_PED_GOT_WEAPON<bool>(player, Game.GetHashKey(Config.TrunkRifleWeapon), false); }
            catch { return false; }
        }

        private static void ToggleRifle(Vehicle v)
        {
            Ped player = Game.LocalPlayer.Character;
            if (!PlayerOk(player)) return;
            uint hash = Game.GetHashKey(Config.TrunkRifleWeapon);
            TrunkAnim(player, 1400);
            if (!PlayerOk(player)) return;
            if (HasRifle(player))
            {
                int ammo = 0;
                try { ammo = NativeFunction.Natives.GET_AMMO_IN_PED_WEAPON<int>(player, hash); } catch { }
                _storedRifleAmmo = Math.Max(0, ammo);
                try { NativeFunction.Natives.SET_CURRENT_PED_WEAPON(player, Unarmed, true); } catch { }
                try { NativeFunction.Natives.REMOVE_WEAPON_FROM_PED(player, hash); } catch { }
                Game.DisplayNotification("~b~Trunk~w~: rifle stowed (" + _storedRifleAmmo + " rounds).");
            }
            else
            {
                int ammo = _storedRifleAmmo > 0 ? _storedRifleAmmo : Config.TrunkRifleAmmo;
                if (Loadout.GiveFromTrunk(player, Config.TrunkRifleWeapon, ammo))
                {
                    try { NativeFunction.Natives.SET_CURRENT_PED_WEAPON(player, hash, true); } catch { }
                    Game.DisplayNotification("~b~Trunk~w~: rifle equipped (" + ammo + " rounds).");
                }
                else Game.DisplayNotification("~y~Trunk~w~: couldn't give " + Config.TrunkRifleWeapon + " (see RagePluginHook.log).");
            }
        }

        // ------------------------------------------------------------------ field test

        private static void RunFieldTest(Vehicle v)
        {
            Ped player = Game.LocalPlayer.Character;
            if (!PlayerOk(player)) return;
            List<FieldTest.Sample> pending = FieldTest.Pending(player.Position, Config.FieldTestRangeMeters);
            if (pending.Count == 0)
            {
                Game.DisplayNotification("~b~Field Test~w~: nothing to test. Narcotics found by a Left Alt ~y~Search~w~ or a Policing Redefined search show up here.");
                return;
            }
            Game.DisplaySubtitle("~b~Running NIK field test on " + pending.Count + " sample(s)...", 4000);
            TrunkAnim(player, 1200);
            bool played = Anim.Play(player, TestDict, TestClip, -1, Anim.Loop);
            bool done = Anim.Wait(3500, delegate { return PlayerOk(player) && !Anim.PlayerWantsOut(); });
            if (played) Anim.Stop(player, TestDict, TestClip);
            if (!done) { Game.DisplayNotification("~y~Field Test~w~: cancelled."); return; }

            var sb = new System.Text.StringBuilder("~b~Field Test results~w~");
            int shown = 0;
            foreach (FieldTest.Sample s in pending)
            {
                FieldTest.Complete(s);
                Game.LogTrivial("[DELIB_Interactions] field test: '" + s.Item + "' " + (s.Positive ? "POSITIVE" : "NEGATIVE") + ".");
                if (shown++ < 5) sb.Append("~n~").Append(s.Item).Append(": ").Append(s.Positive ? "~r~POSITIVE~w~" : "~g~NEGATIVE~w~");
            }
            if (pending.Count > 5) sb.Append("~n~+" + (pending.Count - 5) + " more (see log)");
            Game.DisplayNotification(sb.ToString());
        }

        // ------------------------------------------------------------------ spike strip

        private static bool SpikeExists()
        {
            Rage.Object s = _spike;
            return s != null && s.Exists();
        }

        internal static bool SpikeStripNear(float range)
        {
            Rage.Object s = _spike;
            Ped player = Game.LocalPlayer.Character;
            return s != null && s.Exists() && player != null && player.Exists() && s.Position.DistanceTo(player.Position) <= range;
        }

        private static void SpikeFromTrunk(Vehicle v)
        {
            Ped player = Game.LocalPlayer.Character;
            if (!PlayerOk(player)) return;
            TrunkAnim(player, 1000);
            if (_carryingSpikes)
            {
                _carryingSpikes = false;
                Game.DisplayNotification("~b~Trunk~w~: spike strip put back.");
            }
            else if (SpikeExists())
            {
                RemoveSpike();
                Game.DisplayNotification("~b~Trunk~w~: spike strip packed away.");
            }
            else
            {
                _carryingSpikes = true;
                Game.DisplayNotification("~b~Trunk~w~: spike strip in hand. Stand at the road edge facing across it, then ~y~LShift + Left Alt~w~ > ~y~Deploy Spike Strip~w~.");
            }
        }

        /// <summary>Self menu: lay the carried strip in front of the player, across the way they face.</summary>
        internal static void DeploySpikeStrip()
        {
            Ped player = Game.LocalPlayer.Character;
            if (!PlayerOk(player) || !_carryingSpikes) return;
            var model = new Model(Config.SpikeStripModel);
            if (!model.IsValid) { Game.DisplayNotification("~y~Spike strip~w~: model '" + Config.SpikeStripModel + "' not found."); return; }
            model.LoadAndWait();
            bool played = Anim.Play(player, PlaceDict, PlaceClip, -1, Anim.Normal);
            Anim.Wait(900, delegate { return PlayerOk(player); });
            if (played) Anim.Stop(player, PlaceDict, PlaceClip);
            if (!PlayerOk(player)) return;

            Vector3 d = new Vector3(3.6f, 0.5f, 0.2f);
            try { Vector3 md = model.Dimensions; if (md.X > 0.1f || md.Y > 0.1f) d = md; } catch { }
            bool alongX = d.X >= d.Y;
            float half = Math.Max(d.X, d.Y) / 2f;
            float heading = alongX ? player.Heading + 90f : player.Heading;
            Vector3 pos = player.GetOffsetPosition(new Vector3(0f, half + 0.6f, 0f));
            Rage.Object strip = null;
            try
            {
                strip = new Rage.Object(model, pos, heading);
                NativeFunction.Natives.PLACE_OBJECT_ON_GROUND_PROPERLY(strip);
                NativeFunction.Natives.FREEZE_ENTITY_POSITION(strip, true);
                NativeFunction.Natives.SET_ENTITY_COLLISION(strip, false, false);
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] spike strip spawn failed: " + ex);
                try { if (strip != null && strip.Exists()) strip.Delete(); } catch { }
                return;
            }
            _spikeHalfX = d.X / 2f;
            _spikeHalfY = d.Y / 2f;
            _spike = strip;
            _carryingSpikes = false;
            EnsureWatch();
            Game.DisplayNotification("~b~Spike strip~w~ deployed. Pick it up from the SELF menu (LShift + Left Alt) or at the trunk.");
        }

        internal static void PickUpSpikeStrip()
        {
            Ped player = Game.LocalPlayer.Character;
            if (!PlayerOk(player) || !SpikeExists()) return;
            bool played = Anim.Play(player, PlaceDict, PlaceClip, -1, Anim.Normal);
            Anim.Wait(900, delegate { return PlayerOk(player); });
            if (played) Anim.Stop(player, PlaceDict, PlaceClip);
            RemoveSpike();
            _carryingSpikes = true;
            Game.DisplayNotification("~b~Spike strip~w~ picked up. Put it back at the trunk or deploy it again.");
        }

        private static void RemoveSpike()
        {
            Rage.Object s = _spike;
            _spike = null;
            try { if (s != null && s.Exists()) s.Delete(); } catch { }
        }

        private static readonly string[] WheelBones = { "wheel_lf", "wheel_rf", "wheel_lm1", "wheel_rm1", "wheel_lr", "wheel_rr" };

        private static void CheckSpikeHits()
        {
            Rage.Object strip = _spike;
            if (strip == null || !strip.Exists()) return;
            foreach (Entity e in World.GetEntities(strip.Position, 10f, GetEntitiesFlags.ConsiderAllVehicles))
            {
                Vehicle veh = e as Vehicle;
                if (veh == null || !veh.Exists()) continue;
                try
                {
                    if (!NativeFunction.Natives.GET_VEHICLE_TYRES_CAN_BURST<bool>(veh)) continue;
                    for (int i = 0; i < WheelBones.Length; i++)
                    {
                        int bone = NativeFunction.Natives.GET_ENTITY_BONE_INDEX_BY_NAME<int>(veh, WheelBones[i]);
                        if (bone == -1) continue;
                        Vector3 wp = NativeFunction.Natives.GET_WORLD_POSITION_OF_ENTITY_BONE<Vector3>(veh, bone);
                        Vector3 local = LocalOffset(strip, wp);
                        if (Math.Abs(local.X) <= _spikeHalfX + 0.2f && Math.Abs(local.Y) <= _spikeHalfY + 0.25f && Math.Abs(local.Z) < 1.0f)
                        {
                            if (!NativeFunction.Natives.IS_VEHICLE_TYRE_BURST<bool>(veh, i, false))
                                NativeFunction.Natives.SET_VEHICLE_TYRE_BURST(veh, i, false, 1000f);
                        }
                    }
                }
                catch { }
            }
        }

        // ------------------------------------------------------------------ cones and flares

        /// <summary>Spot behind the car: x left/right of centre (negative = driver side), y metres back from the rear.</summary>
        private static Vector3 BehindCar(Vehicle v, float x, float back)
        {
            Vector3 d = Dims(v);
            return v.GetOffsetPosition(new Vector3(x, -d.Y / 2f - back, 0f));
        }

        private static Rage.Object SpawnProp(string name, Vector3 pos, float heading, bool freeze)
        {
            var model = new Model(name);
            if (!model.IsValid) { Game.LogTrivial("[DELIB_Interactions] trunk: prop model '" + name + "' not found."); return null; }
            model.LoadAndWait();
            var obj = new Rage.Object(model, pos, heading);
            try { NativeFunction.Natives.PLACE_OBJECT_ON_GROUND_PROPERLY(obj); } catch { }
            if (freeze) { try { NativeFunction.Natives.FREEZE_ENTITY_POSITION(obj, true); } catch { } }
            return obj;
        }

        private static void ToggleCones(Vehicle v)
        {
            Ped player = Game.LocalPlayer.Character;
            if (!PlayerOk(player) || !v.Exists()) return;
            TrunkAnim(player, 1000);
            bool any;
            lock (Sync) any = Cones.Count > 0;
            if (any)
            {
                RemoveAll(Cones);
                Game.DisplayNotification("~b~Trunk~w~: cones picked up.");
                return;
            }
            float side = -(Dims(v).X / 2f);
            var made = new List<Rage.Object>();
            for (int k = 0; k < 4; k++)
            {
                // Taper out from the rear driver-side corner.
                Rage.Object c = SpawnProp("prop_roadcone02a", BehindCar(v, side - 0.2f - k * 0.55f, 1.5f + k * 2.5f), v.Heading, false);
                if (c != null) made.Add(c);
            }
            lock (Sync) Cones.AddRange(made);
            EnsureWatch();
            Game.DisplayNotification("~b~Trunk~w~: " + made.Count + " cones set behind the car.");
        }

        private static void ToggleFlares(Vehicle v)
        {
            Ped player = Game.LocalPlayer.Character;
            if (!PlayerOk(player) || !v.Exists()) return;
            TrunkAnim(player, 1000);
            bool any;
            lock (Sync) any = Flares.Count > 0;
            if (any)
            {
                RemoveFlares();
                Game.DisplayNotification("~b~Trunk~w~: flares put out.");
                return;
            }
            float side = -(Dims(v).X / 2f);
            bool fxReady = LoadPtfx("core");
            var made = new List<Rage.Object>();
            var fx = new List<int>();
            for (int k = 0; k < 3; k++)
            {
                Rage.Object f = SpawnProp("prop_flare_01", BehindCar(v, side - 0.4f - k * 0.7f, 4f + k * 4f), v.Heading, true);
                if (f == null) continue;
                made.Add(f);
                if (fxReady)
                {
                    try
                    {
                        NativeFunction.Natives.USE_PARTICLE_FX_ASSET("core");
                        int h = NativeFunction.Natives.START_PARTICLE_FX_LOOPED_ON_ENTITY<int>("exp_grd_flare", f, 0f, 0f, 0.05f, 0f, 0f, 0f, 1.0f, false, false, false);
                        if (h != 0) fx.Add(h);
                    }
                    catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] flare fx failed: " + ex.Message); }
                }
            }
            lock (Sync)
            {
                Flares.AddRange(made);
                FlareFx.AddRange(fx);
                _flaresOutAt = Game.GameTime + (uint)Config.FlareBurnSeconds * 1000u;
            }
            EnsureWatch();
            Game.DisplayNotification("~b~Trunk~w~: " + made.Count + " flares lit (burn " + Config.FlareBurnSeconds + "s).");
        }

        private static bool LoadPtfx(string asset)
        {
            try
            {
                if (NativeFunction.Natives.HAS_NAMED_PTFX_ASSET_LOADED<bool>(asset)) return true;
                NativeFunction.Natives.REQUEST_NAMED_PTFX_ASSET(asset);
                uint end = Game.GameTime + 2500;
                while (Game.GameTime < end)
                {
                    if (NativeFunction.Natives.HAS_NAMED_PTFX_ASSET_LOADED<bool>(asset)) return true;
                    GameFiber.Yield();
                }
            }
            catch { }
            return false;
        }

        private static void RemoveAll(List<Rage.Object> list)
        {
            Rage.Object[] copy;
            lock (Sync) { copy = list.ToArray(); list.Clear(); }
            foreach (Rage.Object o in copy) { try { if (o != null && o.Exists()) o.Delete(); } catch { } }
        }

        private static void RemoveFlares()
        {
            int[] fx;
            lock (Sync) { fx = FlareFx.ToArray(); FlareFx.Clear(); }
            foreach (int h in fx) { try { NativeFunction.Natives.REMOVE_PARTICLE_FX(h, false); } catch { } }
            RemoveAll(Flares);
        }

        // ------------------------------------------------------------------ watcher

        private static void EnsureWatch()
        {
            GameFiber w = _watch;
            if (w != null && w.IsAlive) return;
            _watch = GameFiber.StartNew(Watch, "DELIB_Interactions trunk gear");
        }

        private static void Watch()
        {
            while (true)
            {
                try
                {
                    bool spike = SpikeExists();
                    Rage.Object[] flares;
                    int cones;
                    uint outAt;
                    lock (Sync) { flares = Flares.ToArray(); cones = Cones.Count; outAt = _flaresOutAt; }
                    if (!spike && flares.Length == 0 && cones == 0) { _watch = null; return; }

                    Ped player = Game.LocalPlayer.Character;
                    Vector3 me = player != null && player.Exists() ? player.Position : Vector3.Zero;

                    if (spike)
                    {
                        CheckSpikeHits();
                        Rage.Object s = _spike;
                        if (s != null && s.Exists() && me != Vector3.Zero && s.Position.DistanceTo(me) > 200f) { RemoveSpike(); _carryingSpikes = false; }
                    }
                    if (flares.Length > 0)
                    {
                        if (Game.GameTime >= outAt || (me != Vector3.Zero && flares[0].Exists() && flares[0].Position.DistanceTo(me) > 250f)) RemoveFlares();
                        else
                            foreach (Rage.Object f in flares)
                            {
                                if (f == null || !f.Exists()) continue;
                                Vector3 p = f.Position;
                                NativeFunction.Natives.DRAW_LIGHT_WITH_RANGE(p.X, p.Y, p.Z + 0.3f, 255, 40, 20, 6f, 2.5f);
                            }
                    }
                    if (cones > 0 && me != Vector3.Zero)
                    {
                        Rage.Object first;
                        lock (Sync) first = Cones.Count > 0 ? Cones[0] : null;
                        if (first != null && (!first.Exists() || first.Position.DistanceTo(me) > 250f)) RemoveAll(Cones);
                    }
                }
                catch (System.Threading.ThreadAbortException) { throw; }
                catch (Exception ex)
                {
                    Game.LogTrivial("[DELIB_Interactions] trunk gear watcher error (kept alive): " + ex.Message);
                    GameFiber.Sleep(500);
                }
                GameFiber.Yield();
            }
        }

        /// <summary>Plugin unload / off duty: delete every prop we placed.</summary>
        internal static void Cleanup()
        {
            GameFiber w = _watch;
            _watch = null;
            try { if (w != null && w.IsAlive) w.Abort(); } catch { }
            RemoveSpike();
            RemoveFlares();
            RemoveAll(Cones);
            _carryingSpikes = false;
            FieldTest.Clear();
        }
    }
}
