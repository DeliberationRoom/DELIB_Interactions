using System;
using DELIB_Interactions.Core;

internal static class Program
{
    private static int _pass, _fail;

    private static void Check(bool ok, string name)
    {
        if (ok) _pass++; else { _fail++; Console.WriteLine("FAIL: " + name); }
    }

    private static bool Near(double a, double b, double eps = 1e-3) { return Math.Abs(a - b) <= eps; }

    private static int Main()
    {
        Hit();
        Wrap();
        Layout();
        Backup();
        Console.WriteLine("passed " + _pass + ", failed " + _fail);
        return _fail == 0 ? 0 : 1;
    }

    private static void Hit()
    {
        // 4 slices: 0 top, 1 right, 2 bottom, 3 left (screen y grows downward)
        Check(RadialLayout.HitSlice(0f, -60f, 4, 26f, 106f) == 0, "top = slice 0");
        Check(RadialLayout.HitSlice(60f, 0f, 4, 26f, 106f) == 1, "right = slice 1");
        Check(RadialLayout.HitSlice(0f, 60f, 4, 26f, 106f) == 2, "bottom = slice 2");
        Check(RadialLayout.HitSlice(-60f, 0f, 4, 26f, 106f) == 3, "left = slice 3");
        Check(RadialLayout.HitSlice(0f, -10f, 4, 26f, 106f) == -1, "inside the hub = none");
        Check(RadialLayout.HitSlice(0f, -200f, 4, 26f, 106f) == -1, "outside the ring = none");
        Check(RadialLayout.HitSlice(0f, -60f, 0, 26f, 106f) == -1, "no slices = none");
        Check(RadialLayout.HitSlice(0f, -60f, 1, 26f, 106f) == 0, "single slice");
        for (int n = 2; n <= 8; n++)
            for (int i = 0; i < n; i++)
            {
                double a = -Math.PI / 2.0 + i * 2.0 * Math.PI / n;
                int hit = RadialLayout.HitSlice((float)(Math.Cos(a) * 63), (float)(Math.Sin(a) * 63), n, 26f, 106f);
                Check(hit == i, "slice centre " + i + " of " + n);
            }
    }

    private static void Wrap()
    {
        Check(RadialLayout.WrapLabel("Search").Length == 1, "short label one line");
        Check(RadialLayout.WrapLabel(null)[0] == "", "null label");
        string[] two = RadialLayout.WrapLabel("Hand Citation");
        Check(two.Length == 2 && two[0] == "Hand" && two[1] == "Citation", "split at the space");
        string[] colon = RadialLayout.WrapLabel("Trunk: Spike strip");
        Check(colon.Length == 2 && !colon[0].EndsWith(":"), "trailing colon trimmed");
        Check(RadialLayout.WrapLabel("Supercalifragilistic").Length == 1, "no space = one line");
        string[] mid = RadialLayout.WrapLabel("Place in back seat");
        Check(mid.Length == 2 && Math.Abs(mid[0].Length - mid[1].Length) <= 4, "split near the middle");
        Check(RadialLayout.LabelSize(4) > RadialLayout.LabelSize(8), "crowded radial uses smaller labels");
    }

    private static void Walk(BackupNode n, System.Collections.Generic.List<BackupNode> all)
    {
        all.Add(n);
        foreach (BackupNode c in n.Children) Walk(c, all);
    }

    private static void Backup()
    {
        BackupNode root = BackupMenu.Root;
        Check(root != null && root.Id == BackupMenu.RootId && root.Kind == BackupKind.Menu, "backup root is a menu");
        var all = new System.Collections.Generic.List<BackupNode>();
        Walk(root, all);
        var ids = new System.Collections.Generic.HashSet<string>();
        foreach (BackupNode n in all)
        {
            Check(ids.Add(n.Id), "unique id " + n.Id);
            Check(!string.IsNullOrEmpty(n.Label) && n.Label.Length <= 14, "short label " + n.Label);
            Check(BackupMenu.Find(n.Id) == n, "find " + n.Id);
            Check(BackupMenu.IsBackupPage(n.Id), "is backup page " + n.Id);
            if (n.Kind == BackupKind.Menu || n.Kind == BackupKind.CodePicker)
            {
                Check(n.Children.Count > 0, "page has slices " + n.Id);
                Check(n.Children.Count + 1 <= BackupMenu.MaxSlices, "page + Back fits one ring " + n.Id);
                Check(!BackupMenu.Dispatches(n), "page does not dispatch " + n.Id);
            }
            if (n.Kind == BackupKind.Immediate)
                Check(n.Children.Count == 0 && n.Unit != null && BackupMenu.Dispatches(n), "immediate leaf " + n.Id);
            if (n.Kind == BackupKind.CodePicker)
            {
                Check(n.Children.Count == 3, "three codes " + n.Id);
                for (int c = 0; c < n.Children.Count; c++)
                {
                    BackupNode k = n.Children[c];
                    Check(k.Kind == BackupKind.Code && k.Code == c + 1 && k.Unit == n.Unit && k.Label == "Code " + (c + 1), "code slice " + k.Id);
                    Check(BackupMenu.Parent(k.Id) == n.Id, "code parent " + k.Id);
                }
            }
            if (n.Kind == BackupKind.Code) Check(n.Children.Count == 0 && BackupMenu.Dispatches(n), "code is a leaf " + n.Id);
            if (n != root) Check(BackupMenu.Find(BackupMenu.Parent(n.Id)).Children.Contains(n), "parent owns " + n.Id);
        }
        Check(BackupMenu.Parent(BackupMenu.RootId) == null, "root parent -> self root");
        Check(!BackupMenu.IsBackupPage("root") && !BackupMenu.IsBackupPage("backupx") && !BackupMenu.IsBackupPage(null), "not backup pages");
        Check(BackupMenu.Find("nope") == null && BackupMenu.Find(null) == null, "unknown page");

        // Coded units open a response-code page; single-response units send on click.
        string[] coded = { BackupUnits.LocalPatrol, BackupUnits.StatePatrol, BackupUnits.LocalFemalePatrol, BackupUnits.StateFemalePatrol,
            BackupUnits.LocalK9, BackupUnits.StateK9, BackupUnits.LocalSWAT, BackupUnits.NooseSWAT, BackupUnits.EMS, BackupUnits.Fire };
        string[] now = { BackupUnits.Group, BackupUnits.Transport, BackupUnits.Tow, BackupUnits.Coroner, BackupUnits.AnimalControl,
            BackupUnits.Panic, BackupUnits.OfficerDown, BackupUnits.Pursuit, BackupUnits.LocalAir, BackupUnits.NooseAir,
            BackupUnits.SpikeStrips, BackupUnits.FelonyStop };
        foreach (string u in coded)
            Check(all.Exists(n => n.Kind == BackupKind.CodePicker && n.Unit == u), "code picker for " + u);
        foreach (string u in now)
            Check(all.Exists(n => n.Kind == BackupKind.Immediate && n.Unit == u) && !all.Exists(n => n.Kind == BackupKind.CodePicker && n.Unit == u), "immediate for " + u);

        // Example paths.
        Check(BackupMenu.Find("backup/patrol/local/code3").Code == 3, "Patrol > Local > Code 3");
        Check(BackupMenu.Find("backup/ems").Kind == BackupKind.CodePicker, "EMS opens codes from the top page");
        Check(BackupMenu.Find("backup/support/tow").Kind == BackupKind.Immediate, "Tow sends straight away");
        Check(BackupMenu.Parent("backup/patrol/local") == "backup/patrol", "back from Local to Patrol");
        Check(root.Children.Count == 7, "seven groups on the Backup page");
    }

    private static void Layout()
    {
        Check(Near(RadialLayout.CenterTextY(100f, 40f, 20f), 110f), "centre text");
        Check(Near(RadialLayout.BlockTop(200f, 1, 15f, 16f), 192f), "one-line block centred");
        Check(Near(RadialLayout.BlockTop(200f, 2, 15f, 16f), 184.5f, 0.51), "two-line block centred");
        float[] r = RadialLayout.HintBar(1920f, 1080f, 400f, 18f, 1f);
        Check(Near(r[0] + r[2] / 2f, 960f, 1.01), "hint centred");
        Check(r[4] + 400f <= r[0] + r[2] + 0.01f, "hint text inside");
        Check(r[1] + r[3] <= 1080f - 40f, "hint above the bottom margin");
        float[] wide = RadialLayout.HintBar(640f, 480f, 4000f, 18f, 1f);
        Check(wide[0] >= 0f && wide[0] + wide[2] <= 640f, "hint clamped");
        Check(Near(RadialLayout.Scale(2160f), 2f), "4K scale");
        Check(Near(RadialLayout.Scale(200f), 0.6f), "scale floor");
        Check(RadialLayout.FadeIn(255, 0f, 120f) == 0, "fade starts at 0");
        Check(RadialLayout.FadeIn(255, 500f, 120f) == 255, "fade ends at 255");
        Check(RadialLayout.FadeIn(400, 500f, 120f) == 255, "fade clamps base alpha");
        int a1 = RadialLayout.FadeIn(255, 30f, 120f), a2 = RadialLayout.FadeIn(255, 60f, 120f);
        Check(a1 > 0 && a2 > a1 && a2 < 255, "fade monotonic");
    }
}

