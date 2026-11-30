// ProbeFormulas.exe <game root>
// Calls retail gameplay helpers directly in a headless retail GameClient:
//  1. #f.#fe::#9d   casting movement fraction (MoveSpeedFractionCasting / In / Duration / Out), used by ExecuteInputCommand
//  2. MathCore.MathHelper.RotateTowards  as used by the Channeling script (#f.#Rb) to turn beams at ChannelRotationSpeed
//  3. #f.#dc::#ac   knockback input influence on a real Knockback object (TargetPosition += InputDirection * g, clamped)
//  4. #f.#pp        query filter: team mask (#6o) and the per-candidate filter (#Dp.#xp) incl. DefaultCategoryFilter
using System;
using System.Linq;
using System.Reflection;
using DataHost.Oracle;

class ProbeFormulas
{
    static RetailWorld w;
    static void Main(string[] a)
    {
        string root = a.Length > 0 ? a[0] : @"D:\Steam\steamapps\common\Battlerite";
        RetailWorld.InstallResolver(root);
        try { Run(root); } catch (Exception e) { RetailWorld.Out.WriteLine("FAIL " + RetailWorld.Unwrap(e)); if (w != null) foreach (var x in w.RecentErrors(4)) RetailWorld.Out.WriteLine("  log " + x); Environment.Exit(1); }
    }

    static void Run(string root)
    {
        var O = RetailWorld.Out;
        w = new RetailWorld(root);
        var cat = DataHost.RetailCatalog.Load(root);
        w.LoadMap(root);

        // 1. cast movement fraction
        var f9d = w.Method("#f.#fe", "#9d");
        O.WriteLine("== 1. Casting movement fraction #fe.#9d(prev, t, frac, in, dur, out)");
        foreach (var ab in new[] { "FireballAbility", "EvilClutchAbility", "AstralBeamAbility" })
        {
            var t = cat.Types.FirstOrDefault(x => x.Name == ab); if (t == null) continue;
            float frac = t.Single("MoveSpeedFractionCasting"), fin = t.Single("MoveSpeedFractionInDuration"), fdur = t.Single("MoveSpeedFractionDuration"), fout = t.Single("MoveSpeedFractionOutDuration"), ct = t.Single("CastTime");
            if (fdur == 0) fdur = ct - fin;
            O.Write(string.Format("  {0}: CanMoveWhileCasting {1} MoveSpeedFractionCasting {2} In {3} Dur {4} Out {5} CastTime {6}; fraction at t=", ab, t.Bool("CanMoveWhileCasting"), frac, fin, fdur, fout, ct));
            float prev = 1f;
            foreach (var tt in new[] { 0f, 0.05f, 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.8f })
            {
                if (tt > fin + fdur + fout) { O.Write(" " + tt + ":1(off)"); continue; }
                float v = (float)f9d.Invoke(null, new object[] { prev, tt, frac, fin, fdur, fout }); prev = v;
                O.Write(" " + tt + ":" + v.ToString("0.###"));
            }
            O.WriteLine();
        }

        // 2. beam turning
        O.WriteLine("== 2. Channel turning: Direction = MathHelper.RotateTowards(Direction, owner AimDirectionOffset, dt*ChannelRotationSpeed, 0.025)");
        var mh = w.Shared.GetType("MathCore.MathHelper");
        var rot = mh.GetMethods(RetailWorld.All).First(m => m.Name == "RotateTowards" && m.GetParameters().Length == 4 && m.GetParameters()[0].ParameterType == w.Vec2T);
        object dir = w.V2(1, 0), aim = w.V2(0, 1); int frames = 0; float speed = 1.35f, dtb = 1f / 30;
        var trace = new System.Collections.Generic.List<string>();
        while (frames < 200)
        {
            dir = rot.Invoke(null, new object[] { dir, aim, dtb * speed, 0.025f }); frames++;
            double ang = Math.Atan2(RetailWorld.Y(dir), RetailWorld.X(dir)) * 180 / Math.PI;
            if (frames <= 3 || frames % 10 == 0) trace.Add(frames + ":" + ang.ToString("0.00"));
            if (Math.Abs(ang - 90) < 1e-4) break;
        }
        O.WriteLine("  AstralBeamBuff ChannelRotationSpeed 1.35 rad/s, aim 90 deg away, dt 1/30: deg per frame " + (dtb * speed * 180 / Math.PI).ToString("0.000") + "; reaches aim after " + frames + " frames; trace " + string.Join(" ", trace));
        object d2 = rot.Invoke(null, new object[] { w.V2(1, 0), w.V2((float)Math.Cos(0.02), (float)Math.Sin(0.02)), 0.001f, 0.025f });
        O.WriteLine("  snap: aim 0.02 rad away with step 0.001 -> angle " + Math.Atan2(RetailWorld.Y(d2), RetailWorld.X(d2)).ToString("0.0000") + " rad (0.025 is the snap threshold)");

        // 3. knockback input influence
        O.WriteLine("== 3. Knockback input influence #dc.#ac(game, knockback, factor, distance)");
        var ac = w.Method("#f.#dc", "#ac");
        var victim = w.Spawn("Character");
        foreach (var c in new[] { new { input = new[] { 0f, 1f }, ms = 3.75f, dur = 0.3f, f = 1f, d = 2.4f }, new { input = new[] { 0f, 1f }, ms = 3.75f, dur = 0.55f, f = 1f, d = 5f }, new { input = new[] { 1f, 0f }, ms = 5.2f, dur = 1.6f, f = 1f, d = 2f }, new { input = new[] { 0f, 1f }, ms = 3.75f, dur = 0.3f, f = 0f, d = 2.4f } })
        {
            var kb = w.SpawnWith("Knockback", "Owner", victim, "Target", victim);
            w.Set(kb, "Target", victim); w.Set(kb, "Owner", victim);
            w.Set(kb, "TargetPosition", w.V2(c.d, 0)); w.Set(kb, "Duration", c.dur);
            w.Set(victim, "InputDirection", w.V2(c.input[0], c.input[1])); w.Set(victim, "MovementSpeed", c.ms);
            var hk = w.Handle(kb);
            var tgt = hk.GetType().GetProperty("Target").GetValue(hk, null);
            var tgtId = RetailWorld.Fields(tgt.GetType(), w.IdT)[0].GetValue(tgt);
            var cz = w.CoreT.GetMethods(RetailWorld.All).First(m => m.Name == "#cZb" && m.GetParameters().Length == 2 && m.GetParameters()[1].ParameterType == typeof(int));
            if (c.f == 1f && c.d == 2.4f) O.WriteLine("  diag: kb Target state " + w.GetAs(kb, "Target", w.IdT) + ", handle Target id " + tgtId + ", has InputDirection " + cz.Invoke(w.Client, new object[] { tgtId, w.Hash("InputDirection") }) + ", has MovementSpeed " + cz.Invoke(w.Client, new object[] { tgtId, w.Hash("MovementSpeed") }));
            ac.Invoke(null, new object[] { w.Client, hk, c.f, c.d });
            var tp = w.GetV(kb, "TargetPosition");
            double g = (c.ms * c.dur * 0.4 + c.d * 0.15) * c.f, cap = c.d * 0.5;
            O.WriteLine(string.Format("  input ({0},{1}) MovementSpeed {2} Duration {3} factor {4} distance {5}: TargetPosition ({6:0.000},0) -> ({7:0.0000},{8:0.0000}); formula offset min({9:0.0000}, cap {10:0.00})",
                c.input[0], c.input[1], c.ms, c.dur, c.f, c.d, c.d, RetailWorld.X(tp), RetailWorld.Y(tp), g, cap));
        }

        // 4. query filters
        O.WriteLine("== 4. Query filter (#pp): team mask #6o and candidate filter #Dp.#xp");
        var pp = w.Unity.GetType("#f.#pp"); var dp = w.Unity.GetType("#f.#pp+#Dp"); var fT = w.Unity.GetType("#f.#9n");
        var m6o = pp.GetMethod("#6o", RetailWorld.All);
        var create = dp.GetMethod("Create", RetailWorld.All); var xp = dp.GetMethod("#xp", RetailWorld.All);
        var enumT = w.Unity.GetType("Gameplay.EnumValue");
        var a1 = w.Spawn("Character"); var a2 = w.Spawn("Character"); var e1 = w.Spawn("Character");
        w.Set(a1, "Team", 1); w.Set(a2, "Team", 1); w.Set(e1, "Team", 2);
        foreach (var fl in new[] { 0x20, 0x40, 0x60, 0 })
            O.WriteLine(string.Format("  team mask for owner team 1, filter 0x{0:x}: 0x{1:x16}", fl, (long)m6o.Invoke(null, new object[] { w.Client, a1, Enum.ToObject(fT, fl) })));
        Func<int, object, object, bool> pass = (fl, owner, cand) =>
        {
            var ev = Activator.CreateInstance(enumT);
            var en = create.Invoke(null, new object[] { w.Client, owner, w.V2(0, 0), Enum.ToObject(fT, fl), ev, null });
            return (bool)xp.Invoke(en, new[] { cand });
        };
        O.WriteLine("  Character (DefaultCategoryFilter " + cat.Types.First(t => t.Name == "Character").Enum("DefaultCategoryFilter").Value + ") querying: self " + pass(0, a1, a1) + ", self with CanBeOwner(8) " + pass(8, a1, a1) + ", ally " + pass(0, a1, a2) + ", enemy " + pass(0, a1, e1));
        w.Set(e1, "IsUnHitable", true);
        O.WriteLine("  enemy IsUnHitable: default " + pass(0, a1, e1) + ", IncludeUnHitable(0x2000) " + pass(0x2000, a1, e1));
        w.Set(e1, "IsUnHitable", false); w.Set(e1, "IsImmaterial", true);
        O.WriteLine("  enemy IsImmaterial: default " + pass(0, a1, e1) + ", IgnoreImmaterial(0x20000) " + pass(0x20000, a1, e1));
        w.Set(e1, "IsImmaterial", false);
        // DefaultCategoryFilter vs SpellCollisionCategory: projectile owner with category filter 5 (Character|Breakable) against a Forcefield-category object
        var shield = cat.Types.Where(t => t.HasConst("SpellCollisionCategory") && (t.Enum("SpellCollisionCategory").Value & 16) != 0 && !t.IsCharacterPath).Select(t => t.Name).FirstOrDefault()
                     ?? cat.Types.Where(t => t.HasConst("SpellCollisionCategory") && (t.Enum("SpellCollisionCategory").Value & 16) != 0).Select(t => t.Name).FirstOrDefault();
        O.WriteLine("  first type with SpellCollisionCategory Forcefield(16): " + (shield ?? "none"));
        object ff = null;
        try { if (shield != null) { ff = w.SpawnWith(shield, "Owner", e1); w.Set(ff, "Team", 2); } } catch (Exception ex) { O.WriteLine("  (spawn " + shield + " failed: " + ex.Message.Split('\n')[0] + ")"); }
        var proj = w.SpawnWith("DivineShieldProjectile", "Owner", a1);
        O.WriteLine("  DivineShieldProjectile (DefaultCategoryFilter " + cat.Types.First(t => t.Name == "DivineShieldProjectile").Enum("DefaultCategoryFilter").Value + ") vs Character (category 1): " + pass(0, proj, e1)
            + (ff != null ? "; vs " + shield + " (category 16, Forcefield): " + pass(0, proj, ff) : ""));
    }
}
