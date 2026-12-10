using System;
using System.Collections.Generic;
using Rage;

namespace DELIB_Interactions
{
    /// <summary>Normal options run an action; More and Back only page or leave a sub-menu in the radial.</summary>
    internal enum OptionKind { Normal, More, Back }

    internal sealed class InteractionOption
    {
        internal InteractionOption(string label, Action execute) : this(label, execute, OptionKind.Normal) { }

        internal InteractionOption(string label, Action execute, OptionKind kind)
        {
            Label = label;
            Execute = execute;
            Kind = kind;
        }

        internal OptionKind Kind { get; private set; }

        internal string Label { get; private set; }
        internal Action Execute { get; private set; }
    }

    /// <summary>
    /// Public registration API so other RPH/LSPDFR plugins can add their own
    /// hold-to-interact options to DELIB_Interactions.
    /// </summary>
    public static class InteractionApi
    {
        private sealed class PedEntry
        {
            internal Guid Id;
            internal string Label;
            internal Func<Ped, bool> Eligible;
            internal Action<Ped> OnSelected;
        }

        private sealed class VehicleEntry
        {
            internal Guid Id;
            internal string Label;
            internal Func<Vehicle, bool> Eligible;
            internal Action<Vehicle> OnSelected;
        }

        private static readonly object Sync = new object();
        private static readonly List<PedEntry> PedEntries = new List<PedEntry>();
        private static readonly List<VehicleEntry> VehicleEntries = new List<VehicleEntry>();

        /// <summary>
        /// Registers a ped interaction. <paramref name="isEligible"/> may be null to
        /// offer the option on every ped. Returns an id usable with <see cref="Unregister"/>.
        /// </summary>
        public static Guid RegisterPedInteraction(string label, Func<Ped, bool> isEligible, Action<Ped> onSelected)
        {
            if (string.IsNullOrEmpty(label)) throw new ArgumentException("label is required", "label");
            if (onSelected == null) throw new ArgumentNullException("onSelected");
            var entry = new PedEntry { Id = Guid.NewGuid(), Label = label, Eligible = isEligible, OnSelected = onSelected };
            lock (Sync) PedEntries.Add(entry);
            return entry.Id;
        }

        /// <summary>
        /// Registers a vehicle interaction. <paramref name="isEligible"/> may be null to
        /// offer the option on every vehicle. Returns an id usable with <see cref="Unregister"/>.
        /// </summary>
        public static Guid RegisterVehicleInteraction(string label, Func<Vehicle, bool> isEligible, Action<Vehicle> onSelected)
        {
            if (string.IsNullOrEmpty(label)) throw new ArgumentException("label is required", "label");
            if (onSelected == null) throw new ArgumentNullException("onSelected");
            var entry = new VehicleEntry { Id = Guid.NewGuid(), Label = label, Eligible = isEligible, OnSelected = onSelected };
            lock (Sync) VehicleEntries.Add(entry);
            return entry.Id;
        }

        /// <summary>Removes a previously registered interaction.</summary>
        public static bool Unregister(Guid id)
        {
            lock (Sync)
            {
                for (int i = 0; i < PedEntries.Count; i++)
                {
                    if (PedEntries[i].Id == id) { PedEntries.RemoveAt(i); return true; }
                }
                for (int i = 0; i < VehicleEntries.Count; i++)
                {
                    if (VehicleEntries[i].Id == id) { VehicleEntries.RemoveAt(i); return true; }
                }
            }
            return false;
        }

        /// <summary>Drops every registered option so a later Initialize() can register again without duplicates.</summary>
        internal static void ClearAll()
        {
            lock (Sync)
            {
                PedEntries.Clear();
                VehicleEntries.Clear();
            }
        }

        internal static List<InteractionOption> GetPedOptions(Ped ped)
        {
            var result = new List<InteractionOption>();
            PedEntry[] entries;
            lock (Sync) entries = PedEntries.ToArray();
            foreach (PedEntry entry in entries)
            {
                bool eligible = true;
                try { if (entry.Eligible != null) eligible = entry.Eligible(ped); }
                catch (Exception ex)
                {
                    Game.LogTrivial("[DELIB_Interactions] eligibility check for '" + entry.Label + "' failed: " + ex);
                    eligible = false;
                }
                if (!eligible) continue;
                PedEntry captured = entry;
                result.Add(new InteractionOption(entry.Label, delegate { captured.OnSelected(ped); }));
            }
            return result;
        }

        internal static List<InteractionOption> GetVehicleOptions(Vehicle vehicle)
        {
            var result = new List<InteractionOption>();
            VehicleEntry[] entries;
            lock (Sync) entries = VehicleEntries.ToArray();
            foreach (VehicleEntry entry in entries)
            {
                bool eligible = true;
                try { if (entry.Eligible != null) eligible = entry.Eligible(vehicle); }
                catch (Exception ex)
                {
                    Game.LogTrivial("[DELIB_Interactions] eligibility check for '" + entry.Label + "' failed: " + ex);
                    eligible = false;
                }
                if (!eligible) continue;
                VehicleEntry captured = entry;
                result.Add(new InteractionOption(entry.Label, delegate { captured.OnSelected(vehicle); }));
            }
            return result;
        }
    }
}
