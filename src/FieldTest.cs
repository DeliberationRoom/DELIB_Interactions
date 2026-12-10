using System;
using System.Collections.Generic;
using System.Reflection;
using Rage;

namespace DELIB_Interactions
{
    /// <summary>
    /// DLMT-40 narcotics field test. Drugs found by a DELIB search (Left Alt > Search / Search Vehicle) are
    /// remembered here; the trunk menu tests them. Results are published on <see cref="FieldTestApi"/> and,
    /// if another DELIB mod exposes a charge hook, sent there by loose reflection.
    /// </summary>
    internal static class FieldTest
    {
        internal sealed class Sample
        {
            internal Ped Suspect;       // null for a vehicle find with nobody linked
            internal Vehicle Vehicle;
            internal string Item;
            internal bool PrDrug;
            internal Vector3 Where;
            internal uint FoundAt;
            internal bool Tested;
            internal bool Positive;
        }

        private static readonly object Sync = new object();
        private static readonly List<Sample> Samples = new List<Sample>();
        private const uint KeepMs = 45u * 60u * 1000u;
        private static readonly Random Rng = new Random();

        private static readonly string[] DrugWords =
        {
            "cocaine", "coke", "crack", "meth", "heroin", "fentanyl", "weed", "marijuana", "cannabis", "joint", "blunt",
            "mdma", "ecstasy", "molly", "lsd", "acid", "oxy", "xanax", "percocet", "opioid", "opiate", "narcotic", "drug",
            "pcp", "ketamine", "shrooms", "mushroom", "spice", "kush"
        };
        private static readonly string[] VagueWords =
        {
            "powder", "pill", "tablet", "capsule", "substance", "residue", "baggie", "bag of", "crystal", "syringe", "unknown", "white", "rock"
        };

        internal static bool LooksLikeDrug(PRBridge.FoundItem item)
        {
            if (item.IsWeapon) return false;
            if (item.IsDrug) return true;
            string n = (item.Name ?? "").ToLowerInvariant();
            foreach (string w in DrugWords) if (n.Contains(w)) return true;
            foreach (string w in VagueWords) if (n.Contains(w)) return true;
            return false;
        }

        private static bool NamedDrug(string name)
        {
            string n = (name ?? "").ToLowerInvariant();
            foreach (string w in DrugWords) if (n.Contains(w)) return true;
            return false;
        }

        internal static void RecordSearch(Ped ped, Vehicle vehicle, List<PRBridge.FoundItem> items)
        {
            if (items == null) return;
            try
            {
                Ped suspect = ped;
                if (suspect == null && vehicle != null && vehicle.Exists())
                {
                    try { Ped d = vehicle.Driver; if (d != null && d.Exists() && d != Game.LocalPlayer.Character) suspect = d; } catch { }
                }
                Vector3 where = ped != null && ped.Exists() ? ped.Position : (vehicle != null && vehicle.Exists() ? vehicle.Position : Game.LocalPlayer.Character.Position);
                int added = 0;
                lock (Sync)
                {
                    Prune();
                    foreach (PRBridge.FoundItem item in items)
                    {
                        if (!LooksLikeDrug(item)) continue;
                        bool dup = false;
                        foreach (Sample s in Samples)
                            if (s.Item == item.Name && ((ped != null && s.Suspect == ped) || (vehicle != null && s.Vehicle == vehicle))) { dup = true; break; }
                        if (dup) continue;
                        Samples.Add(new Sample { Suspect = suspect, Vehicle = vehicle, Item = item.Name, PrDrug = item.IsDrug, Where = where, FoundAt = Game.GameTime });
                        added++;
                    }
                }
                if (added > 0)
                {
                    Game.LogTrivial("[DELIB_Interactions] field test: " + added + " suspected narcotic item(s) logged from the search.");
                    Game.DisplayNotification("~b~DELIB Interactions~w~: " + added + " suspected narcotic item(s) bagged. Field test them at your ~y~trunk~w~.");
                }
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] field test record failed: " + ex.Message); }
        }

        private static void Prune()
        {
            uint now = Game.GameTime;
            Samples.RemoveAll(delegate(Sample s) { return unchecked(now - s.FoundAt) > KeepMs; });
        }

        /// <summary>Untested samples from searches within range of the player.</summary>
        internal static List<Sample> Pending(Vector3 at, float range)
        {
            var list = new List<Sample>();
            lock (Sync)
            {
                Prune();
                foreach (Sample s in Samples)
                    if (!s.Tested && s.Where.DistanceTo(at) <= range) list.Add(s);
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
