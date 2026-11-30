// Run half of RetailServerProbe: scenario script, traces and comparisons.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using DataHost.Oracle;
using MathCore;

partial class RetailServerProbe
{
    static readonly Dictionary<string, object> report = new Dictionary<string, object>();

    // every GameObjectId the core or client tracks (update lists, id collections)
    static HashSet<string> Objects()
    {
        var res = new HashSet<string>();
        foreach (var src in new[] { w.CoreT, w.ClientT })
            foreach (var f in src.GetFields(All).Where(f => f.DeclaringType == src && !f.IsStatic))
            {
                object v; try { v = f.GetValue(Core); } catch { continue; }
                var en = v as System.Collections.IEnumerable; if (en == null || v is string) continue;
                var it = f.FieldType.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>));
                if (it == null || it.GetGenericArguments()[0] != w.IdT) continue;
                try { foreach (var x in en) res.Add(x.ToString()); } catch { }
            }
        return res;
    }
    static object ParseId(string s, IEnumerable<object> pool) { return pool.FirstOrDefault(x => x.ToString() == s); }
    static List<object> ObjectIds()
    {
        var res = new List<object>();
        foreach (var src in new[] { w.CoreT, w.ClientT })
            foreach (var f in src.GetFields(All).Where(f => f.DeclaringType == src && !f.IsStatic))
            {
                object v; try { v = f.GetValue(Core); } catch { continue; }
                var en = v as System.Collections.IEnumerable; if (en == null || v is string) continue;
                var it = f.FieldType.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>));
                if (it == null || it.GetGenericArguments()[0] != w.IdT) continue;
                try { foreach (var x in en) if (!res.Any(r => r.ToString() == x.ToString())) res.Add(x); } catch { }
            }
        return res;
    }

    static object GroupTable(Champ c, object abilityTable)
    {
        int g = TGet<int>(abilityTable, "AbilityGroupIndex"); if (g < 0) return null;
        var groups = List(c.Ass, "AbilityGroups"); return g < groups.Count ? Table(groups[g]) : null;
    }
    static float CooldownEnd(Champ c, object t)
    {
        var g = GroupTable(c, t);
        return g != null && TGet<bool>(g, "ShareCooldown") ? TGet<float>(g, "CooldownEndTime") : TGet<float>(t, "CooldownEndTime");
    }
    static string Phase(Champ c) { return w.Get<bool>(c.Id, "CastingAbilityIsCasting") ? "CAST" : w.Get<bool>(c.Id, "CastingAbilityIsPostCasting") ? "POST" : "idle"; }
    static float Speed(object id) { var v = w.GetV(id, "Velocity"); return (float)Math.Sqrt(RetailWorld.X(v) * RetailWorld.X(v) + RetailWorld.Y(v) * RetailWorld.Y(v)); }

    sealed class Press { public int Frame, Slot = -1, Index = -1; public float Dx, Dy; }

    /// <summary>One retail server frame for champion c: movement command (+WantsToCast) through #E7b::#Ot, cast intake, ability update.</summary>
    static string ServerFrame(Champ c, float t, float dt, float dx, float dy, int wantSlot, int wantIndex = -1)
    {
        var oc = Command(c, t, dt, dx, dy, wantSlot);
        if (wantIndex >= 0)
        {   // ability without a slot (index into Abilities): patch the command's WantsToCastIndex/Slot
            var xd = ocT.GetFields(All).First(f => f.FieldType == xdT).GetValue(oc);
            var xi = RetailWorld.Fields(xdT, typeof(int)); c.Counter++; xi[0].SetValue(xd, wantIndex); xi[1].SetValue(xd, -1); xi[2].SetValue(xd, c.Counter);
            ocT.GetFields(All).First(f => f.FieldType == xdT).SetValue(oc, xd);
        }
        mOt.Invoke(null, new object[] { Core, oc, c.Id, true });
        var r = Intake(c);
        UpdateAbilitySystem(c, dt);
        c.Frame++;
        return r;
    }

    static void Run(string root, Assembly unity, string timelines)
    {
        w = new RetailWorld(root);
        if (w.Unity != unity) throw new Exception("RetailWorld bound to " + w.Unity.Location + ", not the patched copy");
        serverFlag = w.ClientT.GetField("RetailServerIsServer", BindingFlags.Public | BindingFlags.Static);
        if (serverFlag == null) throw new Exception("patched GameClient.RetailServerIsServer not found");
        Bind();
        O.WriteLine("== setup");
        O.WriteLine("patched MergedUnity: " + unity.Location);
        O.WriteLine("IsServer before flip: " + IsServer + "; after flip: " + (Flip(true)));
        w.LoadMap(root);
        // host glue: the core's world object id (#vNb.#b::#a, read for TimeScale by the server movement path and for GameMode by #aY)
        // must name a BaseHostData object; the client never had one because the server never sent it to a headless client.
        var worldField = w.CoreT.GetFields(All).Where(f => f.FieldType == w.IdT && !f.IsStatic && f.DeclaringType == w.CoreT).ToList();
        var host = w.Spawn("LiveHostData");
        foreach (var f in worldField.Where(f => f.Name == "#a")) f.SetValue(Core, host);
        O.WriteLine("world object: core GameObjectId fields [" + string.Join(",", worldField.Select(f => f.Name)) + "] -> #a = LiveHostData " + host + " (TimeScale " + F(w.Get<float>(host, "TimeScale")) + ")");

        var ashka = Setup("Igniter", 1, -6, 0);
        var foe = Setup("Swordmaster", 2, 4, 0);
        foreach (var c in new[] { ashka, foe })
        {
            var abs = Abilities(c); var slots = Slots(c);
            O.WriteLine(c.Type + ": retail server setup (#mY.#HX/#LX/#NX/#UX) built " + abs.Count + " ability tables, " + slots.Count + " slots, " + List(c.Ass, "AbilityGroups").Count +
                " groups; charge slots [" + string.Join(",", ChargeSlots(c).Select(i => Name(TableTypeId(abs[i])) + " " + TGet<int>(abs[i], "Charges") + "/" + TGet<int>(abs[i], "MaxCharges"))) + "]");
            O.WriteLine("  slots: " + string.Join(" | ", slots.Select((s, i) => { int id = TGet<int>(s, "SlotId"); return i + ":" + (id >= 0 ? Name(TableTypeId(abs[id])) : "-"); })));
        }
        var edc = Edc(ashka.Id);
        O.WriteLine("Igniter #Edc.IsLocalCharacter = " + edc.GetType().GetProperty("IsLocalCharacter", All).GetValue(edc, null) + " (true makes #JY.Update also run the client-local input/queue step #AY and the local interrupt check #yY)");
        report["setup"] = "ok";

        // ---------------- B. server cast timeline ----------------
        O.WriteLine();
        O.WriteLine("== B. Igniter, IsServer=true: casts through the retail ability state machine (30 Hz frames, Latency 0)");
        w.Set(ashka.Id, "Energy", 40f);
        float dt = 1f / 30, t0 = 100f, t = t0;
        var abl = Abilities(ashka);
        int rabbit = abl.FindIndex(x => Name(TableTypeId(x)) == "RabbitAttackAbility");
        var presses = new List<Press> {
            new Press { Frame = 3, Slot = 0 },  new Press { Frame = 6, Slot = 0 },          // Fireball, then a press during its windup
            new Press { Frame = 30, Slot = 1 }, new Press { Frame = 100, Slot = 1 },        // Fire Storm, then again while on cooldown
            new Press { Frame = 140, Index = rabbit }, new Press { Frame = 160, Index = rabbit }, new Press { Frame = 180, Index = rabbit }, new Press { Frame = 200, Index = rabbit }, // a 3-charge ability
        };
        var before = ObjectIds().Select(x => x.ToString()).ToHashSet();
        string lastPhase = "idle"; int castStart = -1;
        var timeline = new List<string>();
        var speeds = new List<string>();
        for (int f = 0; f < 420; f++)
        {
            w.SetTime(t);
            var p = presses.FirstOrDefault(x => x.Frame == f);
            float dx = f < 26 ? 1f : 0f;                              // walk +X through the Fireball cast: casting move fraction on the server path
            int errsBefore = w.RecentErrors(50).Count();
            var r = ServerFrame(ashka, t, dt, dx, 0, p != null ? p.Slot : -1, p != null ? p.Index : -1);
            if (r != null) timeline.Add("f" + f + " t=" + F(t - t0) + " " + r);
            string ph = Phase(ashka);
            if (ph != lastPhase)
            {
                int idx = w.Get<int>(ashka.Id, "CastingAbilityIndex");
                string ab = idx >= 0 && idx < abl.Count ? Name(TableTypeId(abl[idx])) : "-";
                if (ph == "CAST") castStart = f;
                var line = "f" + f + " " + lastPhase + "->" + ph + " " + ab;
                if (lastPhase == "CAST" && ph == "POST" && idx >= 0)
                {
                    var tb = abl[idx]; var cm = Cm(tb, ashka.Self);
                    float cdEnd = CooldownEnd(ashka, tb);
                    line += " | release after " + (f - castStart) + " updates; GCD " + F(w.Get<float>(ashka.Id, "GlobalCooldownLeft")) + "; CooldownEndTime-now " + F(cdEnd - t) +
                        "; Charges " + TGet<int>(tb, "Charges") + "/" + TGet<int>(tb, "MaxCharges") + (TGet<int>(tb, "MaxCharges") > 0 ? " ChargeCooldownEndTime-now " + F(TGet<float>(tb, "ChargeCooldownEndTime") - t) : "") +
                        "; Energy " + F(w.Get<float>(ashka.Id, "Energy")) + "; AbilityCastCount " + w.Get<int>(ashka.Id, "AbilityCastCount");
                    var now = ObjectIds(); var fresh = now.Where(x => !before.Contains(x.ToString())).ToList();
                    line += "; new objects: " + (fresh.Count == 0 ? "none" : string.Join(",", fresh.Select(x => Name(TypeIdOfObject(x)))));
                    foreach (var x in now) before.Add(x.ToString());
                    var errs = w.RecentErrors(50).Skip(errsBefore).ToList();
                    foreach (var e in w.RecentErrors(3)) line += "\n      retail log: " + e.Split('/').Skip(1).FirstOrDefault();
                }
                timeline.Add(line);
                lastPhase = ph;
            }
            if (f <= 26) speeds.Add(F(Speed(ashka.Id)));
            // charge returns
            if (rabbit >= 0 && f > 140)
            {
                var tb = abl[rabbit]; int ch = TGet<int>(tb, "Charges");
                if (f == 141 || ch != (int)(report.ContainsKey("rc") ? report["rc"] : ch)) timeline.Add("f" + f + " RabbitAttack charges " + ch + " (ChargeCooldownEndTime-now " + F(TGet<float>(tb, "ChargeCooldownEndTime") - t) + ")");
                report["rc"] = ch;
            }
            t += dt;
        }
        foreach (var l in timeline) O.WriteLine("  " + l);
        {   // cost of one server frame for one champion through this reflection harness (Invoke + per-call lookups, no delegate caching)
            var sw = System.Diagnostics.Stopwatch.StartNew(); int n = 300;
            for (int k = 0; k < n; k++) { w.SetTime(t); ServerFrame(ashka, t, dt, k % 40 < 20 ? 1f : -1f, 0, -1); t += dt; }
            O.WriteLine("  timing: " + F(sw.Elapsed.TotalMilliseconds / n) + " ms per champion server frame (movement command + intake + ability update) in this uncached reflection harness");
        }
        O.WriteLine("  |v| while walking +X, f0..f26 (Fireball pressed f3; MoveSpeedFractionCasting 0.35, in 0.1, dur 0.35, out 0.1): " + string.Join(" ", speeds));

        // cast object check: does the server release spawn the CastObject in this headless core?
        O.WriteLine("  objects tracked after the casts: " + string.Join(", ", ObjectIds().Select(x => Name(TypeIdOfObject(x))).GroupBy(x => x).Select(g => g.Key + (g.Count() > 1 ? "x" + g.Count() : ""))));
        CastObjectProbe(ashka, t);

        // ---------------- C. movement ----------------
        O.WriteLine();
        O.WriteLine("== C. Swordmaster walking through the retail server command path (#E7b::#Ot, w7b=true -> #C7b speed from state) vs DataHost.Movement.Locomotion");
        MovementCompare(foe, ref t);

        // ---------------- D. ticks ----------------
        O.WriteLine();
        O.WriteLine("== D. Ticks: registered Ticks Update dispatched on a server-side Ignite (world clock 34.1 ms) vs DataHost.Effects BuffInstance schedule");
        TicksCompare(ashka, foe, ref t);

        // ---------------- E. IsServer=false contrast ----------------
        O.WriteLine();
        O.WriteLine("== E. Same Fireball cast with IsServer=false (what the client ran: prediction only)");
        Flip(false);
        var ash2 = Setup("Igniter", 1, -6, 6);
        float t2 = t + 10;
        string last = "idle"; int start = -1;
        for (int f = 0; f < 30; f++)
        {
            w.SetTime(t2);
            if (f == 3)
            {   // the client path ignores the server-frame command (#fe.#Yd reads oc.#b == CurrentFrame), so start the cast as #JY.#DY does locally
                // as #JY.#DY: WantsToCastCounter++ and AbilityCastCounter = counter (otherwise the local-character #yY sees
                // ServerInterruptCounter == WantsToCastCounter and interrupts the predicted cast at once)
                w.Set(ash2.Id, "WantsToCastCounter", 1); w.Set(ash2.Id, "WantsToCastIndex", 0); w.Set(ash2.Id, "WantsToCastSlot", 0);
                var set = ofT.GetMethods(All).First(m => m.Name == "Set" && m.IsGenericMethod && m.GetParameters()[0].ParameterType == typeof(int)).MakeGenericMethod(typeof(int));
                var ps = new object[set.GetParameters().Length]; ps[0] = w.Hash("AbilityCastCounter"); ps[1] = 1; for (int i = 2; i < ps.Length; i++) ps[i] = set.GetParameters()[i].DefaultValue;
                set.Invoke(Abilities(ash2)[0], ps);
                var cm = Cm(Abilities(ash2)[0], ash2.Self); var args = new object[] { Core, ash2.Self, cm, null };
                var ky = mWX.Invoke(null, args);
                if (Convert.ToInt32(ky) == 0) mZX.Invoke(null, new[] { Core, ash2.Self, cm, (object)0, Activator.CreateInstance(w.IdT) });
                O.WriteLine("  f3 #WX " + ky + " -> #ZX FireballAbility");
            }
            ServerFrame(ash2, t2, dt, 0, 0, -1);
            if (f >= 3 && f <= 18) O.WriteLine("  f" + f + " CastingAbilityIsCasting " + w.Get<bool>(ash2.Id, "CastingAbilityIsCasting") + " IsPostCasting " + w.Get<bool>(ash2.Id, "CastingAbilityIsPostCasting") +
                " CastTime " + F(w.Get<float>(ash2.Id, "CastingAbilityCastTime")) + " SimulatedCastTime " + F(w.Get<float>(ash2.Id, "CastingAbilitySimulatedCastTime")) + " GCD " + F(w.Get<float>(ash2.Id, "GlobalCooldownLeft")) +
                " CooldownEnd-now " + F(CooldownEnd(ash2, Abilities(ash2)[0]) - t2) + " AbilityCastCount " + w.Get<int>(ash2.Id, "AbilityCastCount"));
            var ph = Phase(ash2);
            if (ph != last)
            {
                if (ph == "CAST") start = f;
                var tb = Abilities(ash2)[0];
                O.WriteLine("  f" + f + " " + last + "->" + ph + (last == "CAST" ? " after " + (f - start) + " updates; GCD " + F(w.Get<float>(ash2.Id, "GlobalCooldownLeft")) + "; CooldownEndTime-now " + F(CooldownEnd(ash2, tb) - t2) +
                    "; AbilityCastCount " + w.Get<int>(ash2.Id, "AbilityCastCount") : ""));
                last = ph;
            }
            t2 += dt;
        }
        O.WriteLine("  (client path: #WX check order, windup and post-cast run; the release block of #aY returns at 'if (!IsServer) return': no cooldown, charges, GCD, energy, cast count or CastObject spawn)");
        Flip(true);

        // ---------------- F. windup vs replays and our cast library ----------------
        O.WriteLine();
        O.WriteLine("== F. Fireball windup: retail server code (dt, Latency) vs v410 replays vs DataHost.Cast.AbilitySystem");
        WindupCompare(root, timelines, ref t);
        foreach (var e in w.RecentErrors(5)) O.WriteLine("retail log (last): " + e.Split('/').Skip(1).FirstOrDefault());
    }

    static bool Flip(bool v) { serverFlag.SetValue(null, v); return IsServer; }
}

static class Ext { public static HashSet<T> ToHashSet<T>(this IEnumerable<T> e) { return new HashSet<T>(e); } }
