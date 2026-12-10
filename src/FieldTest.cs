using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using Rage;
using Rage.Native;

namespace DELIB_Interactions
{
    /// <summary>
    /// DLMT-40 narcotics field test. Every narcotic located - by DELIB's Left Alt Search / Search Vehicle or by
    /// Policing Redefined's own search menu (see <see cref="PrSearchWatch"/>) - is remembered here; the trunk menu
    /// tests them. Results are published on <see cref="FieldTestApi"/> and, if a charge hook is loaded, sent there
    /// by loose reflection.
    /// </summary>
    internal static class FieldTest
    {
        internal sealed class Sample
        {
            internal Ped Suspect;       // who to charge; null when nobody can be tied to the find
            internal Entity Source;     // the ped or vehicle it was found on
            internal Vehicle Vehicle;
            internal string Item;       // plain text, no colour codes
            internal string Origin;     // "Left Alt search", "PR ped search", ...
            internal bool PrDrug;
            internal Vector3 Where;
            internal uint FoundAt;
            internal bool Tested;
            internal bool Positive;
        }

        private static readonly object Sync = new object();
        private static readonly List<Sample> Samples = new List<Sample>();
        private static readonly Random Rng = new Random();

        // Same wording as DELIB_K9's drug-dog classifier: PR's item type decides first, text only for untyped items.
        private static readonly Regex DrugWords = new Regex(
            @"\b(drugs?|narcotics?|cannabis|marijuana|weed|joints?|blunts?|cocaine|coke|crack|meth|methamphetamine|heroin|fentanyl|" +
            @"oxy\w*|pills?|xanax|mdma|ecstasy|lsd|acid tabs?|mushrooms?|psilocybin|pcp|codeine|morphine|hydrocodone|adderall|" +
            @"opioids?|baggies?|syringes?|needles?|crystal|kush|edibles?|vyvanse|ritalin|concerta|mescaline|powder)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex NonDrugWords = new Regex(
            @"\b(knuckles?|knife|knives|blade|baton|gun|handgun|pistol|rifle|long gun|firearm|revolver|shotgun|ammo|ammunition|" +
            @"magazine|rounds|taser|stun|pepper spray|mace|machete|bat|explosive|grenade|weapon)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        internal static bool LooksLikeDrug(PRBridge.FoundItem item)
        {
            if (item.IsWeapon) return false;
            if (item.IsDrug) return true;
            string text = item.Plain ?? item.Name ?? "";
            return DrugWords.IsMatch(text) && !NonDrugWords.IsMatch(text);
        }

        private static bool NamedDrug(string name)
        {
            return !string.IsNullOrEmpty(name) && DrugWords.IsMatch(name) && !NonDrugWords.IsMatch(name);
        }

        /// <summary>Log the drugs among a search's items. <paramref name="origin"/> says which search found them.</summary>
        internal static int RecordSearch(Ped ped, Vehicle vehicle, List<PRBridge.FoundItem> items, string origin)
        {
            if (items == null) return 0;
            int added = 0;
            try
            {
                Entity source = ped != null ? (Entity)ped : vehicle;
                if (source == null || !source.Exists()) return 0;
                Ped suspect = ped;
                if (suspect == null) suspect = GuessVehicleSuspect(vehicle);
                Vector3 where = source.Position;
                lock (Sync)
                {
                    Prune();
                    foreach (PRBridge.FoundItem item in items)
                    {
                        if (!LooksLikeDrug(item)) continue;
                        string plain = string.IsNullOrEmpty(item.Plain) ? item.Name : item.Plain;
                        bool dup = false;
                        foreach (Sample s in Samples)
                            if (s.Source == source && s.Item == plain) { dup = true; break; }
                        if (dup) continue;
                        Samples.Add(new Sample
                        {
                            Suspect = suspect, Source = source, Vehicle = vehicle, Item = plain, Origin = origin,
                            PrDrug = item.IsDrug, Where = where, FoundAt = Game.GameTime
                        });
                        added++;
                    }
                }
                if (added > 0)
                {
                    Game.LogTrivial("[DELIB_Interactions] field test: " + added + " suspected narcotic item(s) logged from " + origin + ".");
                    Game.DisplayNotification("~b~DELIB Interactions~w~: " + added + " suspected narcotic item(s) bagged (" + origin +
                        "). Field test them at your ~y~trunk~w~.");
                }
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] field test record failed: " + ex.Message); }
            return added;
        }

        /// <summary>
        /// Who the drugs in a car belong to, for the charge: the driver, else a stopped/arrested ped whose last car
        /// this was. Null (no charge, test result still recorded) when nobody fits.
        /// </summary>
        private static Ped GuessVehicleSuspect(Vehicle vehicle)
        {
            try
            {
                if (vehicle == null || !vehicle.Exists()) return null;
                Ped me = Game.LocalPlayer.Character;
                Ped driver = null;
                try { driver = vehicle.Driver; } catch { }
                if (driver != null && driver.Exists() && driver != me && !PoliceCheck.IsCop(driver)) return driver;
                foreach (Entity e in World.GetEntities(vehicle.Position, 30f, GetEntitiesFlags.ConsiderAllPeds))
                {
                    Ped p = e as Ped;
                    if (p == null || !p.Exists() || p == me || PoliceCheck.IsCop(p)) continue;
                    Vehicle last = null;
                    try { last = p.LastVehicle; } catch { }
                    if (last == null || !last.Exists() || last != vehicle) continue;
                    if (PRBridge.IsPedStopped(p) || PRBridge.IsPedArrested(p)) return p;
                }
            }
            catch { }
            return null;
        }

        private static void Prune()
        {
            uint now = Game.GameTime;
            uint keep = (uint)Config.FieldTestMinutes * 60u * 1000u;
            Samples.RemoveAll(delegate(Sample s) { return unchecked(now - s.FoundAt) > keep; });
        }

        private static Vector3 CurrentPos(Sample s)
        {
            try { if (s.Source != null && s.Source.Exists()) return s.Source.Position; } catch { }
            return s.Where;
        }

        /// <summary>
        /// Untested finds still inside the time window whose spot - or whoever / whatever they came from, wherever
        /// it is now - is within range of the player. A suspect walked back to the car still counts.
        /// </summary>
        internal static List<Sample> Pending(Vector3 at, float range)
        {
            var list = new List<Sample>();
            lock (Sync)
            {
                Prune();
                foreach (Sample s in Samples)
                    if (!s.Tested && (s.Where.DistanceTo(at) <= range || CurrentPos(s).DistanceTo(at) <= range)) list.Add(s);
            }
            return list;
        }

        internal static int PendingCount(Vector3 at, float range) { return Pending(at, range).Count; }

        /// <summary>Decide positive / negative for one sample and publish it.</summary>
        internal static void Complete(Sample s)
        {
            int falseNeg = Config.FieldTestFalseNegativePercent;
            int positiveChance = s.PrDrug || NamedDrug(s.Item) ? 100 - falseNeg : 60;
            int roll;
            lock (Rng) roll = Rng.Next(100);
            s.Positive = roll < positiveChance;
            s.Tested = true;
            FieldTestApi.Publish(s);
            if (s.Positive) ChargeHook.TryAdd(s.Suspect, "Possession of a controlled substance (" + s.Item + ")");
        }

        internal static List<Sample> ResultsFor(Ped ped)
        {
            var list = new List<Sample>();
            if (ped == null) return list;
            lock (Sync)
                foreach (Sample s in Samples)
                    if (s.Tested && s.Suspect == ped) list.Add(s);
            return list;
        }

        internal static void Clear() { lock (Sync) Samples.Clear(); }
    }

    /// <summary>
    /// Picks up narcotics located through Policing Redefined's own search menu, which DELIB would otherwise never see.
    /// What PR exposes (checked in PolicingRedefined.dll):
    ///   - public EventsAPI.OnPedPatDown / OnDeadPedSearched, raised when its ped search finishes;
    ///   - public SearchItemsAPI.GetPedSearchItems / GetVehicleSearchItems for the contents;
    ///   - public PedAPI.GetPedHasBeenPatDown / VehicleAPI.GetHasVehicleBeenSearched flags.
    /// PR has NO event for vehicle searches, so vehicles are polled once a second via the flag, and only those PR already
    /// tracks (its public getters would create data for every car in the world).
    /// </summary>
    internal static class PrSearchWatch
    {
        private static GameFiber _fiber;
        private static bool _eventsHooked;
        private static readonly Dictionary<uint, Entity> SeenPeds = new Dictionary<uint, Entity>();
        private static readonly Dictionary<uint, Entity> SeenVehicles = new Dictionary<uint, Entity>();
        private static bool _loggedLayout;

        internal static void Start()
        {
            Stop();
            if (!Config.FieldTestWatchPR) return;
            _fiber = GameFiber.StartNew(Run, "DELIB_Interactions PR search watch");
        }

        internal static void Stop()
        {
            GameFiber f = _fiber;
            _fiber = null;
            try { if (f != null && f.IsAlive) f.Abort(); } catch { }
            if (_eventsHooked) { PRBridge.UnsubscribeSearchEvents(); _eventsHooked = false; }
            SeenPeds.Clear();
            SeenVehicles.Clear();
        }

        private static void Run()
        {
            while (true)
            {
                try
                {
                    if (PRBridge.IsLoaded())
                    {
                        if (!_eventsHooked)
                        {
                            _eventsHooked = PRBridge.SubscribeSearchEvents(OnPedSearched);
                            Game.LogTrivial("[DELIB_Interactions] field test: Policing Redefined search events hooked=" + _eventsHooked + ".");
                        }
                        Poll();
                    }
                }
                catch (System.Threading.ThreadAbortException) { throw; }
                catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] PR search watch error (kept alive): " + ex.Message); }
                GameFiber.Sleep(1000);
            }
        }

        /// <summary>PR's pat-down finished (runs on PR's fiber).</summary>
        private static void OnPedSearched(Ped ped)
        {
            try
            {
                if (ped == null || !ped.Exists()) return;
                SeenPeds[ped.Handle.Value] = ped;
                RecordPed(ped);
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] PR pat-down event handling failed: " + ex.Message); }
        }

        private static void RecordPed(Ped ped)
        {
            FieldTest.RecordSearch(ped, null, PRBridge.GetPedSearchItems(ped), "PR ped search");
        }

        private static void RecordVehicle(Vehicle vehicle)
        {
            FieldTest.RecordSearch(null, vehicle, PRBridge.GetVehicleSearchItems(vehicle), "PR vehicle search");
        }

        private static void Poll()
        {
            Prune(SeenPeds);
            Prune(SeenVehicles);

            // Vehicles: no event exists, so read PR's own searched flag on the cars it tracks.
            List<Entity> vehicles = PRBridge.PrTrackedEntities(true);
            if (vehicles != null)
            {
                foreach (Entity e in vehicles)
                {
                    Vehicle v = e as Vehicle;
                    if (v == null || !v.Exists() || SeenVehicles.ContainsKey(v.Handle.Value)) continue;
                    if (!PRBridge.HasVehicleBeenSearched(v)) continue;
                    SeenVehicles[v.Handle.Value] = v;
                    RecordVehicle(v);
                }
            }
            else
            {
                // PR's internals changed: fall back to the public flag on parked cars near the player only.
                if (!_loggedLayout) { _loggedLayout = true; Game.LogTrivial("[DELIB_Interactions] field test: PR runtime table not readable; polling parked cars near the player instead."); }
                Ped me = Game.LocalPlayer.Character;
                if (me != null && me.Exists())
                    foreach (Entity e in World.GetEntities(me.Position, 20f, GetEntitiesFlags.ConsiderAllVehicles))
                    {
                        Vehicle v = e as Vehicle;
                        if (v == null || !v.Exists() || SeenVehicles.ContainsKey(v.Handle.Value) || v.Speed > 0.5f || PoliceCheck.IsPoliceVehicle(v)) continue;
                        if (!PRBridge.HasVehicleBeenSearched(v)) continue;
                        SeenVehicles[v.Handle.Value] = v;
                        RecordVehicle(v);
                    }
            }

            // Peds: events normally cover this; the flag catches a pat-down finished before the events were hooked.
            List<Entity> peds = PRBridge.PrTrackedEntities(false);
            if (peds != null)
            {
                foreach (Entity e in peds)
                {
                    Ped p = e as Ped;
                    if (p == null || !p.Exists() || SeenPeds.ContainsKey(p.Handle.Value)) continue;
                    if (!PRBridge.HasPedBeenPatDown(p)) continue;
                    SeenPeds[p.Handle.Value] = p;
                    RecordPed(p);
                }
            }
        }

        private static void Prune(Dictionary<uint, Entity> seen)
        {
            if (seen.Count == 0) return;
            var gone = new List<uint>();
            foreach (KeyValuePair<uint, Entity> kv in seen)
            {
                bool exists = false;
                try { exists = kv.Value != null && kv.Value.Exists(); } catch { }
                if (!exists) gone.Add(kv.Key);
            }
            foreach (uint k in gone) seen.Remove(k);
        }
    }

    /// <summary>
    /// Read-only API for other DELIB mods (Police Computer charges, tablet logs). Use by reflection:
    /// type "DELIB_Interactions.FieldTestApi".
    /// </summary>
    public static class FieldTestApi
    {
        /// <summary>Raised after each field test: suspect (may be null), item name, positive.</summary>
        public static event Action<Ped, string, bool> ResultRecorded;

        /// <summary>"Item|POSITIVE" / "Item|NEGATIVE" for every test done on this ped this session.</summary>
        public static string[] GetResults(Ped ped)
        {
            List<FieldTest.Sample> list = FieldTest.ResultsFor(ped);
            var result = new string[list.Count];
            for (int i = 0; i < list.Count; i++) result[i] = list[i].Item + "|" + (list[i].Positive ? "POSITIVE" : "NEGATIVE");
            return result;
        }

        public static bool HasPositiveResult(Ped ped)
        {
            foreach (FieldTest.Sample s in FieldTest.ResultsFor(ped)) if (s.Positive) return true;
            return false;
        }

        internal static void Publish(FieldTest.Sample s)
        {
            Action<Ped, string, bool> h = ResultRecorded;
            if (h == null) return;
            try { h(s.Suspect, s.Item, s.Positive); }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] FieldTestApi subscriber failed: " + ex.Message); }
        }
    }

    /// <summary>
    /// Loose hook into whatever charge system is loaded: any public static AddCharge / SuggestCharge(Ped, string)
    /// on a type named *ChargesApi / *ChargeApi / PoliceComputerApi. Nothing loaded = no-op (logged once).
    /// </summary>
    internal static class ChargeHook
    {
        private static bool _loggedMissing;
        private static MethodInfo _method;

        internal static bool TryAdd(Ped suspect, string charge)
        {
            if (suspect == null || !suspect.Exists()) return false;
            try
            {
                if (_method == null) _method = Find(); // retried, so a later-loaded Police Computer is still found
                if (_method == null) return false;
                _method.Invoke(null, new object[] { suspect, charge });
                Game.LogTrivial("[DELIB_Interactions] field test: charge sent via " + _method.DeclaringType.FullName + "." + _method.Name + ".");
                return true;
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] field test: charge hook failed: " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        private static MethodInfo Find()
        {
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types; }
                catch { continue; }
                if (types == null) continue;
                foreach (Type t in types)
                {
                    if (t == null || !t.IsPublic) continue;
                    string n = t.Name;
                    if (!(n.EndsWith("ChargesApi") || n.EndsWith("ChargeApi") || n == "PoliceComputerApi")) continue;
                    foreach (string m in new[] { "AddCharge", "SuggestCharge" })
                    {
                        MethodInfo mi = t.GetMethod(m, BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Ped), typeof(string) }, null);
                        if (mi != null) return mi;
                    }
                }
            }
            if (!_loggedMissing) { _loggedMissing = true; Game.LogTrivial("[DELIB_Interactions] field test: no charge API loaded (results stay on FieldTestApi only)."); }
            return null;
        }
    }
}
