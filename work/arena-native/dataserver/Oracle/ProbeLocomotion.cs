// ProbeLocomotion.exe <game root>
// Runs the retail per-command character integrator #vNb.#E7b::#Ot (the same function GameClient.SetInput / ExecuteCommand
// and the server run per client input command) on a real Character spawned in a headless retail GameClient, and compares it
// with (a) a C# transcription of the decompiled rule and (b) the movement spec's inferred "clampLen(target - v, (A-F)dt)" blend.
// No map is loaded, so the static slide pass is a no-op (map collision is already the proven SolveSlideCollision).
using System;
using System.Linq;
using System.Reflection;
using DataHost.Oracle;

class ProbeLocomotion
{
    static RetailWorld w; static object ch; static Type ocT, xdT; static MethodInfo step;
    static void Main(string[] a)
    {
        string root = a.Length > 0 ? a[0] : @"D:\Steam\steamapps\common\Battlerite";
        RetailWorld.InstallResolver(root);
        try { Run(root); } catch (Exception e) { RetailWorld.Out.WriteLine("FAIL " + RetailWorld.Unwrap(e)); Environment.Exit(1); }
    }

    static object Command(float t, float dt, float dx, float dy, float speed, float accel, bool impaired = false, float factor = 1f)
    {
        var xd = Activator.CreateInstance(xdT);
        RetailWorld.Fields(xdT, w.Vec2T)[0].SetValue(xd, w.V2(dx, dy));
        var xf = RetailWorld.Fields(xdT, typeof(float)); xf[0].SetValue(xd, speed); xf[1].SetValue(xd, factor); xf[2].SetValue(xd, 1f); // MovementSpeed, input factor, TimeScale
        RetailWorld.Fields(xdT, typeof(bool))[0].SetValue(xd, impaired);
        var oc = Activator.CreateInstance(ocT);
        var of = RetailWorld.Fields(ocT, typeof(float)); of[0].SetValue(oc, t); of[1].SetValue(oc, dt); of[2].SetValue(oc, accel);
        RetailWorld.Fields(ocT, typeof(int))[1].SetValue(oc, -1);   // frame != CurrentFrame: skip the ExecuteInputCommand scripts (cast fraction)
        ocT.GetFields(RetailWorld.All).First(f => f.FieldType == xdT).SetValue(oc, xd);
        return oc;
    }

    static float Speed() { var v = w.GetV(ch, "Velocity"); return (float)Math.Sqrt(RetailWorld.X(v) * RetailWorld.X(v) + RetailWorld.Y(v) * RetailWorld.Y(v)); }

    // transcription of #E7b.#y7b velocity rule (client path: speed/accel from the command, scaled by clamp(factor,0,1)).
    // Single precision like the retail code (MathCore.Vector2 is float; |v| a hair above the cap takes the overspeed branch).
    static void Rule(ref double dvx, ref double dvy, double ddx, double ddy, double dspeed, double daccel, double dfriction, double ddt)
    {
        float vx = (float)dvx, vy = (float)dvy, dx = (float)ddx, dy = (float)ddy, speed = (float)dspeed, accel = (float)daccel, friction = (float)dfriction, dt = (float)ddt;
        float v0 = (float)Math.Sqrt(vx * vx + vy * vy);
        float ax = dx * accel * dt, ay = dy * accel * dt; vx += ax; vy += ay;
        float v1 = (float)Math.Sqrt(vx * vx + vy * vy);
        if (v1 > 0f)
        {
            if (v1 > speed && v0 > speed) v1 = v0;
            v1 -= friction * dt;
            if (v1 > speed && v0 <= speed) v1 = speed; else if (v1 <= 0f) v1 = 0f;
            float n = (float)Math.Sqrt(vx * vx + vy * vy); float nx = vx / n, ny = vy / n; vx = nx * v1; vy = ny * v1;
        }
        dvx = vx; dvy = vy;
    }
    // movement.md section 8 inferred blend
    static void Spec(ref double vx, ref double vy, double dx, double dy, double speed, double accel, double friction, double dt)
    {
        if (dx == 0 && dy == 0) { double s = Math.Sqrt(vx * vx + vy * vy); if (s > 0) { double ns = Math.Max(0, s - friction * dt); vx *= ns / s; vy *= ns / s; } return; }
        double tx = dx * speed - vx, ty = dy * speed - vy, l = Math.Sqrt(tx * tx + ty * ty), m = (accel - friction) * dt;
        if (l > m) { tx *= m / l; ty *= m / l; }
        vx += tx; vy += ty;
    }

    static void Run(string root)
    {
        var O = RetailWorld.Out;
        w = new RetailWorld(root);
        ocT = w.Unity.GetType("#vNb.#E7b+#oc"); xdT = w.Unity.GetType("#vNb.#E7b+#Xd");
        step = w.Method("#vNb.#E7b", "#Ot", m => m.GetParameters()[1].ParameterType.IsByRef);
        w.LoadMap(root);
        ch = w.Spawn("Character");
        float speed = w.Get<float>(ch, "MovementSpeed"), accel = w.Get<float>(ch, "Acceleration"), fr = w.Get<float>(ch, "Friction");
        O.WriteLine("Character states from Gameplay.go.bin: MovementSpeed " + speed + ", Acceleration " + accel + ", Friction " + fr + ", MapCollisionRadius " + w.Get(ch, "MapCollisionRadius"));
        // script: 8 commands +X, 6 commands +Y (90 deg turn), 6 commands no input; dt = 1/30 and 0.0341 alternately
        var plan = Enumerable.Range(0, 20).Select(i => new { dx = i < 8 ? 1f : i < 14 ? 0f : 0f, dy = i < 8 ? 0f : i < 14 ? 1f : 0f, dt = i % 2 == 0 ? 1f / 30 : 0.0341f }).ToArray();
        double rx = 0, ry = 0, sx = 0, sy = 0, px = 0, py = 0; double maxRule = 0, maxSpec = 0; float t = 0;
        O.WriteLine("cmd  input   dt      retail |v|  (vx,vy)              rule |v|   spec |v|   retail pos");
        for (int i = 0; i < plan.Length; i++)
        {
            var p = plan[i];
            var oc = Command(t, p.dt, p.dx, p.dy, speed, accel);
            step.Invoke(null, new object[] { w.Client, oc, ch, false });
            t += p.dt;
            Rule(ref rx, ref ry, p.dx, p.dy, speed, accel, fr, p.dt); px += rx * p.dt; py += ry * p.dt;
            Spec(ref sx, ref sy, p.dx, p.dy, speed, accel, fr, p.dt);
            var v = w.GetV(ch, "Velocity"); var pos = w.GetV(ch, "Position");
            double dRule = Math.Abs(RetailWorld.X(v) - rx) + Math.Abs(RetailWorld.Y(v) - ry), dSpec = Math.Abs(RetailWorld.X(v) - sx) + Math.Abs(RetailWorld.Y(v) - sy);
            maxRule = Math.Max(maxRule, dRule); maxSpec = Math.Max(maxSpec, dSpec);
            O.WriteLine(string.Format("{0,3}  ({1},{2})  {3:0.0000}  {4,8:0.0000}  ({5,8:0.0000},{6,8:0.0000})  {7,8:0.0000}  {8,8:0.0000}   ({9:0.0000},{10:0.0000})",
                i, p.dx, p.dy, p.dt, Speed(), RetailWorld.X(v), RetailWorld.Y(v), Math.Sqrt(rx * rx + ry * ry), Math.Sqrt(sx * sx + sy * sy), RetailWorld.X(pos), RetailWorld.Y(pos)));
        }
        O.WriteLine("max |retail - transcribed rule| (velocity L1) = " + maxRule.ToString("0.000000") + "; max |retail - spec blend| = " + maxSpec.ToString("0.0000"));
        // haste above cap: speed 5.2 then drop to 3.75 while running: rule keeps |v| (above-cap velocity only decays by friction)
        w.Set(ch, "Velocity", w.V2(5.2f, 0)); var o2 = Command(t, 1f / 30, 1, 0, 3.75f, accel); step.Invoke(null, new object[] { w.Client, o2, ch, false });
        O.WriteLine("overspeed: |v| 5.2 with cap 3.75 and input along v -> " + Speed().ToString("0.0000") + " (5.2 - Friction*dt = " + (5.2 - fr / 30.0).ToString("0.0000") + ")");
        // impaired command: input and accel zeroed, friction only
        w.Set(ch, "Velocity", w.V2(3f, 0)); var o3 = Command(t, 1f / 30, 1, 0, 3.75f, accel, impaired: true); step.Invoke(null, new object[] { w.Client, o3, ch, false });
        O.WriteLine("IsMovementImpaired command: |v| 3 -> " + Speed().ToString("0.0000") + " (friction only: " + (3 - fr / 30.0).ToString("0.0000") + ")");
        // dt cap: SetInput clamps a command's dt to 0.3 s (rest carried into start time); here a 0.5 s command integrates fully
        foreach (var e in w.RecentErrors(3)) if (e.Contains("E7b") || e.Contains("Movement")) O.WriteLine("retail log: " + e);
        O.WriteLine(maxRule < 1e-4 ? "RESULT locomotion rule reproduced exactly by the transcription" : "RESULT transcription differs");
    }
}
