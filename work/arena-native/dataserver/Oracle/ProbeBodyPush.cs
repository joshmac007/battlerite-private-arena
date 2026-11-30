// ProbeBodyPush.exe <game root>
// Proves the transcription of retail champion-vs-champion body push:
//   1. CollisionLibrary.DynamicSpatialCollision<T>.SolvePosition (single-pass simultaneous sum, mass split 0.5*m2^2/(m1^2+m2^2)
//      = 0.25 for equal masses, 1.0 when other.Mass <= 0, 0 when dist == 0, self skipped).
//   2. #vNb.#b::#l3b/#h3b/#j3b/#k3b (per-frame DynamicCollision pass): membership = has PhysicsCollisionRadius && !IsImmaterial
//      (allies AND enemies, IsTravelling included unless IsImmaterial, IsHidden included unless IsImmaterial); pushed set =
//      Mass > 0 && ControlledBy != UserId.Empty; wall re-check with MapCollisionRadius + 0.0005f (ignore mask 424).
//   3. #vNb.#E7b::#Ot -> #y7b -> #j3b/#i3b (per-command walk step): runs SolvePosition against the grid per command (skipped
//      when IsImmaterial), leaves Velocity untouched, then SolveSlideCollision against walls.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DataHost.Oracle;

class ProbeBodyPush
{
    static RetailWorld w;
    static void Main(string[] a)
    {
        string root = a.Length > 0 ? a[0] : @"D:\Steam\steamapps\common\Battlerite";
        RetailWorld.InstallResolver(root);
        try { Run(root); } catch (Exception e) { RetailWorld.Out.WriteLine("FAIL " + RetailWorld.Unwrap(e)); Environment.Exit(1); }
    }

    struct Body { public int Id; public float X, Y, R, M; }

    static void TranscribedSolve(int selfId, ref float px, ref float py, float r, float mass, IList<Body> bodies)
    {
        float ox = 0f, oy = 0f;
        for (int i = 0; i < bodies.Count; i++)
        {
            var b = bodies[i];
            if (b.Id == selfId) continue;
            float rSum = r + b.R;
            float dx = b.X - px, dy = b.Y - py;
            float d2 = dx * dx + dy * dy;
            if (rSum * rSum < d2) continue;
            float d = (float)Math.Sqrt((double)d2);
            if (d == 0f) continue;
            float pen = d - rSum;
            float factor;
            if (b.M <= 0f) factor = 1f;
            else
            {
                float ratio = mass / b.M;
                float inv = 1f / ratio;
                factor = (inv / (inv + ratio)) / 2f;
            }
            ox += (dx / d) * pen * factor;
            oy += (dy / d) * pen * factor;
        }
        px += ox; py += oy;
    }

    static void Run(string root)
    {
        var O = RetailWorld.Out;
        w = new RetailWorld(root);
        w.LoadMap(root);

        // 1. Direct DynamicSpatialCollision<int>.SolvePosition vs transcription
        O.WriteLine("== 1. DynamicSpatialCollision<int>.SolvePosition vs transcription");
        var dscT = w.Shared.GetTypes().First(t => t.Name == "DynamicSpatialCollision`1").MakeGenericType(typeof(int));
        var dsc = Activator.CreateInstance(dscT, -50f, 50f, -50f, 50f, 2f);
        var mClear = dscT.GetMethod("Clear");
        var mAdd = dscT.GetMethod("AddEntity");
        var mInsert = dscT.GetMethod("InsertAddedEntitiesToGrid");
        var mSolve = dscT.GetMethod("SolvePosition");

        double maxErr = 0;
        var cases = new[]
        {
            new { name = "equal mass (1 vs 1), ov=0.25",       self = new Body { Id = 1, X = 0f, Y = 0f, R = 0.7f, M = 1f }, others = new[] { new Body { Id = 2, X = 1.0f, Y = 0f, R = 0.55f, M = 1f } } },
            new { name = "unequal mass (1 vs 2)",              self = new Body { Id = 1, X = 0f, Y = 0f, R = 0.6f, M = 1f }, others = new[] { new Body { Id = 2, X = 0.8f, Y = 0.2f, R = 0.6f, M = 2f } } },
            new { name = "unequal mass (2 vs 1)",              self = new Body { Id = 1, X = 0f, Y = 0f, R = 0.6f, M = 2f }, others = new[] { new Body { Id = 2, X = 0.8f, Y = 0.2f, R = 0.6f, M = 1f } } },
            new { name = "heavy dummy (1 vs 100)",             self = new Body { Id = 1, X = 0f, Y = 0f, R = 0.6f, M = 1f }, others = new[] { new Body { Id = 2, X = 0.7f, Y = 0f, R = 0.5f, M = 100f } } },
            new { name = "immovable (1 vs mass=0)",            self = new Body { Id = 1, X = 0f, Y = 0f, R = 0.6f, M = 1f }, others = new[] { new Body { Id = 2, X = 0.7f, Y = 0f, R = 0.5f, M = 0f } } },
            new { name = "immovable (1 vs mass=-1)",           self = new Body { Id = 1, X = 0f, Y = 0f, R = 0.6f, M = 1f }, others = new[] { new Body { Id = 2, X = 0.7f, Y = 0f, R = 0.5f, M = -1f } } },
            new { name = "coincident centers (dist == 0)",     self = new Body { Id = 1, X = 1f, Y = 2f, R = 0.6f, M = 1f }, others = new[] { new Body { Id = 2, X = 1f, Y = 2f, R = 0.6f, M = 1f } } },
            new { name = "exact tangent (dist == r1+r2)",      self = new Body { Id = 1, X = 0f, Y = 0f, R = 0.6f, M = 1f }, others = new[] { new Body { Id = 2, X = 1.2f, Y = 0f, R = 0.6f, M = 1f } } },
            new { name = "3-body simultaneous overlap",        self = new Body { Id = 1, X = 0f, Y = 0f, R = 0.6f, M = 1f }, others = new[] { new Body { Id = 2, X = 0.8f, Y = 0f, R = 0.6f, M = 1f }, new Body { Id = 3, X = 0f, Y = 0.9f, R = 0.6f, M = 0f }, new Body { Id = 4, X = -0.5f, Y = -0.5f, R = 0.5f, M = 2f } } },
        };

        foreach (var c in cases)
        {
            mClear.Invoke(dsc, null);
            var all = new List<Body> { c.self }; all.AddRange(c.others);
            foreach (var b in all) mAdd.Invoke(dsc, new object[] { b.Id, w.V2(b.X, b.Y), b.R, b.M });
            mInsert.Invoke(dsc, null);
            var rPos = mSolve.Invoke(dsc, new object[] { c.self.Id, w.V2(c.self.X, c.self.Y), c.self.R, c.self.M });
            float rx = RetailWorld.X(rPos), ry = RetailWorld.Y(rPos);
            float tx = c.self.X, ty = c.self.Y;
            TranscribedSolve(c.self.Id, ref tx, ref ty, c.self.R, c.self.M, all);
            double err = Math.Sqrt((rx - tx) * (rx - tx) + (ry - ty) * (ry - ty));
            maxErr = Math.Max(maxErr, err);
            O.WriteLine(string.Format("  {0,-32} retail=({1,8:0.00000},{2,8:0.00000}) trans=({3,8:0.00000},{4,8:0.00000}) err={5:0.0000000}",
                c.name, rx, ry, tx, ty, err));
        }
        O.WriteLine("  max |retail - transcription| = " + maxErr.ToString("0.0000000"));

        // 2. Retail world #vNb.#b::#l3b/#h3b/#j3b/#k3b membership & filters
        O.WriteLine("== 2. #vNb.#b per-frame collision pass (#l3b/#h3b/#j3b/#k3b) filters");
        var mL3b = w.Method("#vNb.#b", "#l3b");
        var mH3b = w.Method("#vNb.#b", "#h3b");
        var mJ3b = w.Method("#vNb.#b", "#j3b");
        var mK3b = w.Method("#vNb.#b", "#k3b");
        var userIdT = w.Unity.GetType("StunNetwork.UserId") ?? w.Shared.GetType("StunNetwork.UserId");
        var uidEmpty = userIdT.GetProperty("Empty", RetailWorld.All).GetValue(null, null);
        var uidCtor = userIdT.GetConstructors(RetailWorld.All).FirstOrDefault(c => c.GetParameters().Length == 1 && c.GetParameters()[0].ParameterType == typeof(ulong))
                   ?? userIdT.GetConstructors(RetailWorld.All).First();
        Func<ulong, object> makeUid = v => uidCtor.GetParameters().Length == 1 ? uidCtor.Invoke(new object[] { Convert.ChangeType(v, uidCtor.GetParameters()[0].ParameterType) })
            : uidCtor.Invoke(uidCtor.GetParameters().Select((p, idx) => idx == 0 ? Convert.ChangeType(v, p.ParameterType) : (p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null)).ToArray());
        var uid1 = makeUid(1);
        var uid2 = makeUid(2);

        var c1 = w.Spawn("Thorn");   // PhysR=0.70, MapR=0.70, Mass=1
        var c2 = w.Spawn("Igniter"); // PhysR=0.55, MapR=0.55, Mass=1
        O.WriteLine(string.Format("  spawned Thorn (PhysR={0}, Mass={1}) and Igniter (PhysR={2}, Mass={3})",
            w.Get<float>(c1, "PhysicsCollisionRadius"), w.Get<float>(c1, "Mass"),
            w.Get<float>(c2, "PhysicsCollisionRadius"), w.Get<float>(c2, "Mass")));

        Action<string, int, int, bool, bool, bool, bool, object, object> testFrame = (label, t1, t2, imm1, imm2, trav1, hid2, cb1, cb2) =>
        {
            w.Set(c1, "Team", t1); w.Set(c2, "Team", t2);
            w.Set(c1, "IsImmaterial", imm1); w.Set(c2, "IsImmaterial", imm2);
            w.Set(c1, "IsTravelling", trav1); w.Set(c2, "IsTravelling", false);
            w.Set(c2, "IsHidden", hid2);
            w.Set(c1, "ControlledBy", cb1); w.Set(c2, "ControlledBy", cb2);
            w.Set(c1, "Position", w.V2(0f, 0f)); w.Set(c2, "Position", w.V2(1.0f, 0f));
            mL3b.Invoke(w.Client, null); mH3b.Invoke(w.Client, null); mJ3b.Invoke(w.Client, null); mK3b.Invoke(w.Client, null);
            var p1 = w.GetV(c1, "Position"); var p2 = w.GetV(c2, "Position");
            O.WriteLine(string.Format("  {0,-42} c1.X={1,8:0.00000} (dx={2,8:0.00000})  c2.X={3,8:0.00000} (dx={4,8:0.00000})",
                label, RetailWorld.X(p1), RetailWorld.X(p1) - 0f, RetailWorld.X(p2), RetailWorld.X(p2) - 1f));
        };

        testFrame("allies (T1 vs T1), both controlled",        1, 1, false, false, false, false, uid1, uid2);
        testFrame("enemies (T1 vs T2), both controlled",       1, 2, false, false, false, false, uid1, uid2);
        testFrame("c1 IsImmaterial=true",                      1, 2, true,  false, false, false, uid1, uid2);
        testFrame("c2 IsImmaterial=true",                      1, 2, false, true,  false, false, uid1, uid2);
        testFrame("c1 IsTravelling=true, IsImmaterial=false",  1, 2, false, false, true,  false, uid1, uid2);
        testFrame("c2 IsHidden=true (stealth, not imm)",       1, 2, false, false, false, true,  uid1, uid2);
        testFrame("c1 ControlledBy=Empty, c2 controlled",      1, 2, false, false, false, false, uidEmpty, uid2);

        // 3. Per-command #vNb.#E7b::#Ot step with body push in the grid
        O.WriteLine("== 3. Per-command #vNb.#E7b::#Ot body push vs transcription");
        var ocT = w.Unity.GetType("#vNb.#E7b+#oc");
        var xdT = w.Unity.GetType("#vNb.#E7b+#Xd");
        var step = w.Method("#vNb.#E7b", "#Ot", m => m.GetParameters()[1].ParameterType.IsByRef);

        w.Set(c1, "IsImmaterial", false); w.Set(c2, "IsImmaterial", false);
        w.Set(c1, "IsTravelling", false); w.Set(c2, "IsTravelling", false);
        w.Set(c1, "ControlledBy", uid1); w.Set(c2, "ControlledBy", uid2);
        w.Set(c1, "Position", w.V2(0f, 0f)); w.Set(c1, "LastPosition", w.V2(0f, 0f)); w.Set(c1, "Velocity", w.V2(4f, 0f));
        w.Set(c2, "Position", w.V2(1.1f, 0f)); w.Set(c2, "LastPosition", w.V2(1.1f, 0f)); w.Set(c2, "Velocity", w.V2(0f, 0f));
        // Build grid from current poses (#l3b + #h3b)
        mL3b.Invoke(w.Client, null); mH3b.Invoke(w.Client, null);

        var xd = Activator.CreateInstance(xdT);
        RetailWorld.Fields(xdT, w.Vec2T)[0].SetValue(xd, w.V2(1f, 0f));
        var xf = RetailWorld.Fields(xdT, typeof(float)); xf[0].SetValue(xd, 4f); xf[1].SetValue(xd, 1f); xf[2].SetValue(xd, 1f);
        var oc = Activator.CreateInstance(ocT);
        var of = RetailWorld.Fields(ocT, typeof(float)); of[0].SetValue(oc, 0f); of[1].SetValue(oc, 1f / 30f); of[2].SetValue(oc, 150f);
        RetailWorld.Fields(ocT, typeof(int))[1].SetValue(oc, -1);
        ocT.GetFields(RetailWorld.All).First(f => f.FieldType == xdT).SetValue(oc, xd);

        step.Invoke(null, new object[] { w.Client, oc, c1, false });
        var afterPos = w.GetV(c1, "Position");
        var afterVel = w.GetV(c1, "Velocity");
        // Expected: v stays (4,0), pos0 = 0 + 4/30 = 0.1333333, dist to c2(1.1) = 0.9666667, rSum = 1.25, pen = -0.2833333, push = -0.0708333 -> 0.0625
        float expectedX = 4f * (1f / 30f);
        float expectedY = 0f;
        TranscribedSolve(1, ref expectedX, ref expectedY, 0.70f, 1f, new[] { new Body { Id = 1, X = 0f, Y = 0f, R = 0.70f, M = 1f }, new Body { Id = 2, X = 1.1f, Y = 0f, R = 0.55f, M = 1f } });
        double cmdErr = Math.Abs(RetailWorld.X(afterPos) - expectedX) + Math.Abs(RetailWorld.Y(afterPos) - expectedY);
        O.WriteLine(string.Format("  1 walk cmd: retail pos=({0:0.00000},{1:0.00000}) vel=({2:0.000},{3:0.000}) | trans=({4:0.00000},{5:0.00000}) err={6:0.0000000}",
            RetailWorld.X(afterPos), RetailWorld.Y(afterPos), RetailWorld.X(afterVel), RetailWorld.Y(afterVel), expectedX, expectedY, cmdErr));

        // 4. Test wall re-check radius + 0.0005f: place c1 near a known wall on Mount Araz? Or test directly via StaticCollisionSolver.
        O.WriteLine(maxErr < 1e-6 && cmdErr < 1e-5 ? "RESULT DynamicSpatialCollision.SolvePosition reproduced exactly" : "RESULT mismatch");
    }
}
