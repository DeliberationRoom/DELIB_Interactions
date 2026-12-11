using System;
using System.Collections.Generic;

namespace DELIB_Interactions.Core
{
    /// <summary>What a backup wheel slice does when clicked.</summary>
    public enum BackupKind
    {
        Menu,       // opens a page of more slices
        CodePicker, // opens the Code 1 / Code 2 / Code 3 slices for one unit type
        Immediate,  // dispatches straight away (one response only)
        Code        // a response-code slice: dispatches its parent unit with this code
    }

    /// <summary>One slice of the self-menu Backup tree.</summary>
    public sealed class BackupNode
    {
        public string Id;     // page path, e.g. "backup/patrol/local"
        public string Label;  // short slice text
        public BackupKind Kind;
        public string Unit;   // dispatch key (see BackupUnits) for CodePicker / Immediate / Code
        public int Code;      // 1..3 for Kind == Code
        public List<BackupNode> Children = new List<BackupNode>();
    }

    /// <summary>Dispatch keys, mapped to Policing Redefined's BackupDispatchAPI by PRBridge.</summary>
    public static class BackupUnits
    {
        public const string LocalPatrol = "LocalPatrol", StatePatrol = "StatePatrol",
            LocalFemalePatrol = "LocalFemalePatrol", StateFemalePatrol = "StateFemalePatrol",
            LocalK9 = "LocalK9", StateK9 = "StateK9", LocalSWAT = "LocalSWAT", NooseSWAT = "NooseSWAT",
            EMS = "EMS", Fire = "Fire",
            Group = "Group", Transport = "Transport", Tow = "Tow", Coroner = "Coroner", AnimalControl = "AnimalControl",
            Panic = "Panic", OfficerDown = "OfficerDown", Pursuit = "Pursuit", LocalAir = "LocalAir", NooseAir = "NooseAir",
            SpikeStrips = "SpikeStrips", FelonyStop = "FelonyStop";
    }

    /// <summary>
    /// Pure (game-free, unit-tested) Backup tree for the self wheel. Every page fits in 8 slices
    /// including its Back slice, so the wheel never pages. Units PR offers Code 1/2/3 for open a
    /// response-code page; single-response units dispatch on click.
    /// </summary>
    public static class BackupMenu
    {
        public const string RootId = "backup";
        public const int MaxSlices = 8;
        private static BackupNode _root;
        private static Dictionary<string, BackupNode> _byId;

        public static BackupNode Root { get { Build(); return _root; } }

        private static BackupNode Menu(string id, string label, params BackupNode[] kids)
        {
            var n = new BackupNode { Id = id, Label = label, Kind = BackupKind.Menu };
            n.Children.AddRange(kids);
            return n;
        }

        private static BackupNode Codes(string id, string label, string unit)
        {
            var n = new BackupNode { Id = id, Label = label, Kind = BackupKind.CodePicker, Unit = unit };
            for (int c = 1; c <= 3; c++)
                n.Children.Add(new BackupNode { Id = id + "/code" + c, Label = "Code " + c, Kind = BackupKind.Code, Unit = unit, Code = c });
            return n;
        }

        private static BackupNode Now(string id, string label, string unit)
        {
            return new BackupNode { Id = id, Label = label, Kind = BackupKind.Immediate, Unit = unit };
        }

        private static void Build()
        {
            if (_root != null) return;
            const string r = RootId;
            var root = Menu(r, "Backup",
                Menu(r + "/patrol", "Patrol",
                    Codes(r + "/patrol/local", "Local", BackupUnits.LocalPatrol),
                    Codes(r + "/patrol/state", "State", BackupUnits.StatePatrol),
                    Codes(r + "/patrol/localf", "Local Female", BackupUnits.LocalFemalePatrol),
                    Codes(r + "/patrol/statef", "State Female", BackupUnits.StateFemalePatrol),
                    Now(r + "/patrol/group", "Group", BackupUnits.Group)),
                Menu(r + "/k9", "K9",
                    Codes(r + "/k9/local", "Local K9", BackupUnits.LocalK9),
                    Codes(r + "/k9/state", "State K9", BackupUnits.StateK9)),
                Menu(r + "/swat", "SWAT",
                    Codes(r + "/swat/local", "Local SWAT", BackupUnits.LocalSWAT),
                    Codes(r + "/swat/noose", "NOOSE", BackupUnits.NooseSWAT)),
                Codes(r + "/ems", "EMS", BackupUnits.EMS),
                Codes(r + "/fire", "Fire", BackupUnits.Fire),
                Menu(r + "/support", "Support",
                    Now(r + "/support/transport", "Transport", BackupUnits.Transport),
                    Now(r + "/support/tow", "Tow", BackupUnits.Tow),
                    Now(r + "/support/coroner", "Coroner", BackupUnits.Coroner),
                    Now(r + "/support/animal", "Animal Control", BackupUnits.AnimalControl)),
                Menu(r + "/emergency", "Emergency",
                    Now(r + "/emergency/panic", "Panic", BackupUnits.Panic),
                    Now(r + "/emergency/down", "Officer Down", BackupUnits.OfficerDown),
                    Now(r + "/emergency/pursuit", "Pursuit", BackupUnits.Pursuit),
                    Now(r + "/emergency/air", "Air Unit", BackupUnits.LocalAir),
                    Now(r + "/emergency/nooseair", "NOOSE Air", BackupUnits.NooseAir),
                    Now(r + "/emergency/spikes", "Spike Strips", BackupUnits.SpikeStrips),
                    Now(r + "/emergency/felony", "Felony Stop", BackupUnits.FelonyStop)));
            var map = new Dictionary<string, BackupNode>(StringComparer.Ordinal);
            Index(root, map);
            _byId = map;
            _root = root;
        }

        private static void Index(BackupNode n, Dictionary<string, BackupNode> map)
        {
            map[n.Id] = n;
            foreach (BackupNode c in n.Children) Index(c, map);
        }

        public static bool IsBackupPage(string id)
        {
            return id != null && (id == RootId || id.StartsWith(RootId + "/", StringComparison.Ordinal));
        }

        /// <summary>The node for a page id, or null.</summary>
        public static BackupNode Find(string id)
        {
            Build();
            BackupNode n;
            return id != null && _byId.TryGetValue(id, out n) ? n : null;
        }

        /// <summary>Parent page id ("backup/patrol" -> "backup"); null for the Backup root (go to the self root).</summary>
        public static string Parent(string id)
        {
            if (id == null || id == RootId) return null;
            int i = id.LastIndexOf('/');
            return i <= 0 ? null : id.Substring(0, i);
        }

        /// <summary>True when clicking this node sends a unit (no further page).</summary>
        public static bool Dispatches(BackupNode n)
        {
            return n != null && (n.Kind == BackupKind.Immediate || n.Kind == BackupKind.Code);
        }
    }
}
