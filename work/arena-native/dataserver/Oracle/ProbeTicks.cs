// ProbeTicks.exe <game root>
// Runs the retail Ticks component rule #f.#Vb::#Tb (called in a loop by the registered Ticks Update #f.#Wb) on real Barbs and
// Ignite objects spawned in a headless retail GameClient, stepping Age per frame, and prints the frame index of each tick.
// Compared with effects-and-buffs.md B7 (measured: Barbs offsets 29,58,88,117 ticks; Ignite 0-1,44,88,132).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DataHost.Oracle;

class ProbeTicks
{
    static void Main(string[] a)
    {
        string root = a.Length > 0 ? a[0] : @"D:\Steam\steamapps\common\Battlerite";
        RetailWorld.InstallResolver(root);
        try { Run(root); } catch (Exception e) { RetailWorld.Out.WriteLine("FAIL " + RetailWorld.Unwrap(e)); Environment.Exit(1); }
    }

    static void Run(string root)
    {
        var O = RetailWorld.Out;
        var w = new RetailWorld(root);
        var tb = w.Method("#f.#Vb", "#Tb");
        var victim = w.Spawn("Character");
        foreach (var name in new[] { "Barbs", "Ignite" })
            foreach (var dt in new[] { 1f / 30, 0.0341f })
            {
                var id = w.SpawnWith(name, "Owner", victim, "Target", victim);
                var cat = DataHost.RetailCatalog.Load(root);
                float dur = (float)cat.Types.First(t => t.Name == name).Float("Duration");
                w.Set(id, "Duration", dur);
                w.Set(id, "TicksDone", 0);
                var h = w.Handle(id);
                var ticks = new List<string>();
                for (int n = 0; n < 200 && w.Get<int>(id, "TicksDone") < 4; n++)
                {
                    w.Set(id, "Age", n * dt);              // Age before this frame's update (spawn frame n = 0)
                    while (true)
                    {
                        var args = new object[] { w.Client, h, dt, false };
                        if (!(bool)tb.Invoke(null, args)) break;
                        ticks.Add(n + (string.Format(" (TriggerValue {0:0.0000} >= {1:0.0000})", w.Get<float>(id, "TriggerValue"), w.Get<float>(id, "CurrentTriggerValue"))));
                    }
                }
                O.WriteLine(string.Format("{0} Duration {1} TickCount 4 dt {2:0.0000}: tick frames {3}", name, dur, dt, string.Join(", ", ticks)));
                break; // one catalog load per type is enough for the table; the loop over dt continues below
            }
        // second pass for the other clock without reloading the catalog
        foreach (var name in new[] { "Barbs", "Ignite" })
        {
            float dur = name == "Barbs" ? 4f : 4.5f;
            foreach (var dt in new[] { 1f / 30, 0.0341f })
            {
                var id = w.SpawnWith(name, "Owner", victim, "Target", victim); w.Set(id, "Duration", dur); var h = w.Handle(id);
                var frames = new List<int>();
                for (int n = 0; n < 200 && frames.Count < 4; n++)
                {
                    w.Set(id, "Age", n * dt);
                    while ((bool)tb.Invoke(null, new object[] { w.Client, h, dt, false })) frames.Add(n);
                }
                // closed form from the decompiled rule: tick k (0-based) fires on the first frame n with Sample((n*dt + dt)/Duration) >= threshold_k
                O.WriteLine(string.Format("{0,-7} dt {1:0.0000}: retail frames [{2}]", name, dt, string.Join(",", frames)));
            }
        }
        O.WriteLine("measured (effects spec B7): Barbs 29,58,88,117; Ignite 0-1,44,88,132");
    }
}
