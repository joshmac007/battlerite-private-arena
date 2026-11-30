// Comparison half of RetailServerProbe: cast object spawn, movement vs DataHost.Movement, ticks vs DataHost.Effects,
// Fireball windup vs v410 replays and DataHost.Cast.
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
    // Inspect the CastObject that the release block of #aY spawned (core.#x1b(typeId, "CastObject", owner).Set(...).Spawn()).
    static void CastObjectProbe(Champ c, float t)
    {
        var fb = ObjectIds().FirstOrDefault(x => Name(TypeIdOfObject(x)) == "Fireball");
        if (fb == null) { O.WriteLine("  no Fireball object spawned"); return; }
        Func<string> st = () => "Position " + w.GetV(fb, "Position") + " Direction " + SafeV(fb, "Direction") + " Owner " + w.Get(fb, "Owner") + " Team " + w.Get(fb, "Team") + " AbilityType " + w.Get(fb, "AbilityType") + " Age " + F(w.Get<float>(fb, "Age"));
        O.WriteLine("  Fireball spawned by #aY (owner at " + w.GetV(c.Id, "Position") + "): " + st());
        int errs = w.RecentErrors(200).Count();
        if (mZRb != null) for (int k = 0; k < 5; k++) { w.SetTime(t + k / 30f); mZRb.Invoke(Core, new object[] { fb, 1f / 30 }); }
        O.WriteLine("  after 5 registered Updates (core #ZRb): " + st());
        O.WriteLine("  (#aY sets only AbilityType/Owner/Team/ChargeupFraction; Position, Direction, Speed, range and hit handling come from the cast object's server Spawn script, which is not shipped)");
    }
    static string SafeV(object id, string s) { try { return w.GetV(id, s).ToString(); } catch { return "-"; } }

    static void MovementCompare(Champ c, ref float t)
    {
        float speed = w.Get<float>(c.Id, "MovementSpeed"), accel = w.Get<float>(c.Id, "Acceleration"), fr = w.Get<float>(c.Id, "Friction");
        O.WriteLine("  Swordmaster states: MovementSpeed " + F(speed) + " Acceleration " + F(accel) + " Friction " + F(fr));
        var plan = Enumerable.Range(0, 24).Select(i => new { dx = i < 8 ? 1f : 0f, dy = i >= 8 && i < 15 ? 1f : 0f, dt = i % 2 == 0 ? 1f / 30 : 0.0341f }).ToList();
        var ours = new Vector2(0, 0); var oursSpec = new Vector2(0, 0);
        w.Set(c.Id, "Velocity", w.V2(0, 0));
        double maxA = 0, maxB = 0; var rows = new List<string>();
        for (int i = 0; i < plan.Count; i++)
        {
            var p = plan[i];
            w.SetTime(t);
            var oc = Command(c, t, p.dt, p.dx, p.dy, -1);
            mOt.Invoke(null, new object[] { Core, oc, c.Id, true });
            c.Frame++; t += p.dt;
            var v = w.GetV(c.Id, "Velocity"); var rv = new Vector2(RetailWorld.X(v), RetailWorld.Y(v));
            DataHost.Movement.Locomotion.Blend = DataHost.Movement.VelocityBlend.AccelerateThenFriction;
            ours = DataHost.Movement.Locomotion.NextVelocity(ours, new Vector2(p.dx, p.dy), speed, accel, fr, p.dt);
            DataHost.Movement.Locomotion.Blend = (DataHost.Movement.VelocityBlend)1;
            oursSpec = DataHost.Movement.Locomotion.NextVelocity(oursSpec, new Vector2(p.dx, p.dy), speed, accel, fr, p.dt);
            double da = Math.Abs(rv.X - ours.X) + Math.Abs(rv.Y - ours.Y), db = Math.Abs(rv.X - oursSpec.X) + Math.Abs(rv.Y - oursSpec.Y);
            maxA = Math.Max(maxA, da); maxB = Math.Max(maxB, db);
            if (i < 3 || i == 8 || i == 9 || i == 10 || i == 15 || i == 16 || i == 23)
                rows.Add(string.Format(CultureInfo.InvariantCulture, "cmd{0,2} in({1},{2}) dt {3:0.0000}: retail v({4:0.000},{5:0.000}) | ours AccelerateThenFriction ({6:0.000},{7:0.000}) | ours {8} ({9:0.000},{10:0.000})",
                    i, p.dx, p.dy, p.dt, rv.X, rv.Y, ours.X, ours.Y, (DataHost.Movement.VelocityBlend)1, oursSpec.X, oursSpec.Y));
        }
        DataHost.Movement.Locomotion.Blend = DataHost.Movement.VelocityBlend.AccelerateThenFriction;
        foreach (var r in rows) O.WriteLine("  " + r);
        O.WriteLine("  max |retail - ours| velocity L1: AccelerateThenFriction " + F(maxA) + ", " + (DataHost.Movement.VelocityBlend)1 + " " + F(maxB));
        // overspeed (haste ended): retail keeps |v| and decays by Friction*dt; check ours
        w.Set(c.Id, "Velocity", w.V2(5.2f, 0)); var o2 = Command(c, t, 1f / 30, 1, 0, -1); mOt.Invoke(null, new object[] { Core, o2, c.Id, true }); t += 1f / 30;
        var ov = DataHost.Movement.Locomotion.NextVelocity(new Vector2(5.2f, 0), new Vector2(1, 0), speed, accel, fr, 1f / 30);
        O.WriteLine("  overspeed |v| 5.2, cap " + F(speed) + ", input along v: retail " + F(Speed(c.Id)) + " | ours " + F(ov.X));
        // server-only: speed comes from the MovementSpeed STATE at command time (#C7b), not from the command; impaired zeroes it
        w.Set(c.Id, "Velocity", w.V2(0, 0)); w.Set(c.Id, "MovementSpeed", 2f);
        var o3 = Command(c, t, 1f / 30, 1, 0, -1); RetailWorld.Fields(xdT, typeof(float))[0].SetValue(ocT.GetFields(All).First(f => f.FieldType == xdT).GetValue(o3), 9f);
        var xd3 = ocT.GetFields(All).First(f => f.FieldType == xdT).GetValue(o3); RetailWorld.Fields(xdT, typeof(float))[0].SetValue(xd3, 9f); ocT.GetFields(All).First(f => f.FieldType == xdT).SetValue(o3, xd3);
        for (int k = 0; k < 10; k++) { mOt.Invoke(null, new object[] { Core, o3, c.Id, true }); t += 1f / 30; }
        float sState = Speed(c.Id);
        Flip(false); w.Set(c.Id, "Velocity", w.V2(0, 0));
        for (int k = 0; k < 10; k++) { mOt.Invoke(null, new object[] { Core, o3, c.Id, true }); t += 1f / 30; }
        float sClient = Speed(c.Id); Flip(true); w.Set(c.Id, "MovementSpeed", speed);
        O.WriteLine("  command says MovementSpeed 9, state says 2: IsServer=true settles at |v| " + F(sState) + " (state), IsServer=false at " + F(sClient) + " (command)");
    }

    static void TicksCompare(Champ owner, Champ target, ref float t)
    {
        var wb = w.Method("#f.#Wb", "Update");
        foreach (var name in new[] { "Ignite", "Barbs" })
        {
            float dt = 0.0341f;
            w.SetTime(t);   // Age is derived from the world clock and the spawn time, so spawn at frame 0 of this run
            var id = w.SpawnWith(name, "Owner", owner.Id, "Target", target.Id, "Position", w.GetV(target.Id, "Position"));
            var tid = w.TypeId(name);
            float dur = DataValue<float>(tid, "Duration"); w.Set(id, "Duration", dur);
            int count = DataValue<int>(tid, "TickCount"); bool onImpact = DataValue<bool>(tid, "TickOnImpact");
            O.WriteLine("  " + name + ": dispatch via " + (mZRb != null ? "core #ZRb (registered Update functions of the type)" : "#f.#Wb.Update"));
            float hp0 = w.Get<float>(target.Id, "Health");
            var frames = new List<int>(); int done = w.Get<int>(id, "TicksDone"); var trace = new List<string>();
            for (int n = 0; n < 200 && frames.Count < count; n++)
            {
                w.SetTime(t + n * dt);
                float a0 = w.Get<float>(id, "Age");
                if (mZRb != null) mZRb.Invoke(Core, new object[] { id, dt });   // all registered Updates of the type (Age component included)
                else { var a = new object[] { Core, Edc(id), dt }; wb.Invoke(null, a); }
                if (n < 2) trace.Add("n" + n + " Age " + F(a0) + "->" + F(w.Get<float>(id, "Age")) + " TicksDone " + w.Get<int>(id, "TicksDone"));
                int d = w.Get<int>(id, "TicksDone"); while (done < d) { frames.Add(n); done++; }
            }
            O.WriteLine("    " + string.Join("; ", trace));
            float hp1 = w.Get<float>(target.Id, "Health");
            // ours: DataHost.Effects.BuffInstance schedule with the same look-ahead (ageNext = age + dt)
            var def = new DataHost.Effects.BuffDef { Name = name, Duration = dur, HasTicks = true, TickCount = count, TickOnImpact = onImpact, TickCurve = null };
            var bi = new DataHost.Effects.BuffInstance { Def = def, CreateTime = 0, Duration = dur };
            var ours = new List<int>();
            for (int n = 0; n < 200 && bi.TicksDone < count; n++) { double ageNext = bi.TickClock(n * dt + dt); while (bi.TicksDone < count && ageNext >= bi.TickTime(bi.TicksDone) - DataHost.Effects.BuffInstance.Eps) { ours.Add(n); bi.TicksDone++; } }
            O.WriteLine("  " + name + " (Duration " + F(dur) + ", TickCount " + count + (onImpact ? ", TickOnImpact" : "") + ", dt " + dt + "): retail dispatch tick frames [" + string.Join(",", frames) + "] | ours [" + string.Join(",", ours) + "]" +
                (frames.SequenceEqual(ours) ? " EQUAL" : " DIFFER") + "; target Health " + F(hp0) + " -> " + F(hp1) + " (tick event fired, no shipped handler applies damage)");
            t += 10;
        }
    }

    // ---------------- F ----------------
    static int RetailWindup(float dt, float latency, out float firstCt, out int post)
    {
        var c = Setup("Igniter", 1, 0, 8);
        w.Set(c.Id, "Latency", latency);
        float t = 500f; int start = -1, rel = -1; firstCt = 0; post = 0; string last = "idle";
        for (int f = 0; f < 60; f++)
        {
            w.SetTime(t);
            ServerFrame(c, t, dt, 0, 0, f == 2 ? 0 : -1);
            var ph = Phase(c);
            if (ph == "CAST" && last != "CAST") { start = f; firstCt = w.Get<float>(c.Id, "CastingAbilityCastTime"); }
            if (ph == "POST" && last == "CAST") rel = f;
            if (ph == "idle" && last == "POST") { post = f - rel; break; }
            last = ph; t += dt;
        }
        return rel - start;
    }

    static void WindupCompare(string root, string timelines, ref float t)
    {
        O.WriteLine("  retail #ZX..#aY (frames from the cast-start frame to the release frame; first-frame CastingAbilityCastTime; post-cast frames):");
        foreach (var dt in new[] { 1f / 30, 0.0341f })
            foreach (var lat in new[] { 0f, 0.03f, 0.05f, 0.06f, 0.07f, 0.08f, 0.1f, 0.15f })
            {
                float ct; int post; int n = RetailWindup(dt, lat, out ct, out post);
                O.WriteLine(string.Format(CultureInfo.InvariantCulture, "    dt {0:0.0000} Latency {1:0.00}: release after {2} frames, first CastTime {3:0.0000}, post {4} frames", dt, lat, n, ct, post));
            }

        // replays
        var cat = DataHost.RetailCatalog.Load(root);
        var fb = cat.Types.First(x => x.Name == "FireballAbility").Id;
        var wire = new Dictionary<int, int>(); var hist = new SortedDictionary<int, int>(); var first = new SortedDictionary<string, int>(); var postHist = new SortedDictionary<int, int>();
        double msSum = 0; int msN = 0; int releases = 0;
        if (File.Exists(timelines))
        {
            // per recording: per owner tick -> state; releases
            string rec = null; var st = new Dictionary<string, SortedDictionary<int, string[]>>(); var rel = new List<KeyValuePair<string, int>>(); var ms = new Dictionary<int, long>();
            Action flush = () =>
            {
                foreach (var r in rel)
                {
                    SortedDictionary<int, string[]> d; if (!st.TryGetValue(r.Key, out d)) continue;
                    // replay owner state per tick
                    var casting = new SortedDictionary<int, Tuple<bool, bool, int, double>>(); bool ic = false, ip = false; int ty = 0; double clk = 0;
                    int lo = r.Value - 60, hi = r.Value + 20;
                    foreach (var kv in d)
                    {
                        if (kv.Key > hi) break;
                        foreach (var e in kv.Value)
                        {
                            int i = e.IndexOf('='); var k = e.Substring(0, i); var v = e.Substring(i + 1);
                            if (k == "CastingAbilityIsCasting") ic = v == "True"; else if (k == "CastingAbilityIsPostCasting") ip = v == "True";
                            else if (k == "CastingAbilityType") { int wi = int.Parse(v); int id; ty = wi == 0 ? 0 : wire.TryGetValue(wi, out id) ? id : -1; }
                            else if (k == "CastingAbilityCastTime") clk = double.Parse(v, CultureInfo.InvariantCulture);
                        }
                        if (kv.Key >= lo) casting[kv.Key] = Tuple.Create(ic, ip, ty, clk);
                    }
                    Func<int, Tuple<bool, bool, int, double>> at = tk => { Tuple<bool, bool, int, double> s = null; foreach (var kv in casting) { if (kv.Key > tk) break; s = kv.Value; } return s; };
                    int n = 0; while (n < 40) { var s = at(r.Value - 1 - n); if (s == null || !(s.Item1 && s.Item3 == fb)) break; n++; }
                    if (n == 0 || n >= 40) continue;
                    releases++;
                    int c0; hist.TryGetValue(n, out c0); hist[n] = c0 + 1;
                    var s0 = at(r.Value - n); var key = s0.Item4.ToString("0.000", CultureInfo.InvariantCulture); first.TryGetValue(key, out c0); first[key] = c0 + 1;
                    int pn = 0; while (pn < 20) { var s = at(r.Value + pn); if (s == null || !s.Item2) break; pn++; }
                    postHist.TryGetValue(pn, out c0); postHist[pn] = c0 + 1;
                    long a, b; if (ms.TryGetValue(r.Value - n, out a) && ms.TryGetValue(r.Value, out b)) { msSum += (b - a) / (double)n; msN++; }
                }
                st.Clear(); rel.Clear(); ms.Clear();
            };
            using (var gz = new GZipStream(File.OpenRead(timelines), CompressionMode.Decompress))
            using (var rd = new StreamReader(gz, Encoding.UTF8))
            {
                string line;
                while ((line = rd.ReadLine()) != null)
                {
                    var p = line.Split('\t');
                    switch (p[0])
                    {
                        case "W": wire[int.Parse(p[1])] = int.Parse(p[2]); break;
                        case "REC": flush(); rec = p[1]; break;
                        case "T": ms[int.Parse(p[1])] = long.Parse(p[2]); break;
                        case "E": { var key = p[2] + "/" + p[3]; SortedDictionary<int, string[]> d; if (!st.TryGetValue(key, out d)) st[key] = d = new SortedDictionary<int, string[]>(); d[int.Parse(p[1])] = p[5].Split('\x1f'); break; }
                        case "R": if (int.Parse(p[5]) == fb) rel.Add(new KeyValuePair<string, int>(p[2] + "/" + p[3], int.Parse(p[1]))); break;
                    }
                }
            }
            flush();
        }
        O.WriteLine("  v410 replays, " + releases + " Fireball releases (ticks with CastingAbilityIsCasting before the release tick): " + string.Join(" ", hist.Select(kv => kv.Key + "t:" + kv.Value)) +
            "; mean ms/tick over the windup " + (msN > 0 ? F(msSum / msN) : "-"));
        O.WriteLine("    first observed CastingAbilityCastTime: " + string.Join(" ", first.OrderByDescending(kv => kv.Value).Take(6).Select(kv => kv.Key + ":" + kv.Value)));
        O.WriteLine("    post-cast ticks (CastingAbilityIsPostCasting from the release tick): " + string.Join(" ", postHist.Select(kv => kv.Key + "t:" + kv.Value)));

        // ours
        var lib = new DataHost.Cast.AbilityLibrary(cat);
        var igniter = cat.Types.First(x => x.Name == "Igniter").Id;
        var sys = DataHost.Cast.AbilitySystem.ForCharacter(lib, igniter);
        sys.Press(1, 10);
        for (int tick = 10; tick < 40; tick++) sys.Step(tick, DataHost.Cast.StatusFlags.Free(100));
        O.WriteLine("  DataHost.Cast.AbilitySystem (default CastModel, LatencyCompTicks " + sys.Model.LatencyCompTicks + "): " + string.Join(", ", sys.Events.Take(4).Select(e => e.Kind + "@" + e.Tick)));
    }
}
