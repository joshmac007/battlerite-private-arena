// ProbeAbilityTimers.exe <game root>
// Runs the retail ability-timer code on a real SunlightAbility state table (StateSystem.#WYb) owned by an AbilityStateSystem object
// in a headless retail GameClient, with the game clock driven by the probe:
//   #f.#mY::#gY  per-frame charge recharge (AbilityStateSystem.UpdateAbilities)
//   #f.#mY::#VX  per-frame GlobalCooldownLeft countdown
//   #f.#Sk::#Ak  "reduce cooldown by seconds" and #f.#Sk::#yk "reduce cooldown by fraction" (server-only callers; CooldownBooster candidates)
// The release-side block of #f.#mY::#aY is IsServer-gated (the headless client returns false), so the probe applies its charge lines
// through the retail accessors (#cm.Charges, #cm.#nf): "if Charges >= MaxCharges: ChargeCooldownEndTime = now + Cooldown*CooldownModifier
// (+ FFA tier + CDR terms, 0 in arena); Charges--".
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DataHost.Oracle;

class ProbeAbilityTimers
{
    static RetailWorld w; static object table, self, cm; static Type cmT; static MethodInfo gY, vx, ak, yk, nf, qf;
    static void Main(string[] a)
    {
        string root = a.Length > 0 ? a[0] : @"D:\Steam\steamapps\common\Battlerite";
        RetailWorld.InstallResolver(root);
        try { Run(root); } catch (Exception e) { RetailWorld.Out.WriteLine("FAIL " + RetailWorld.Unwrap(e)); foreach (var x in w.RecentErrors(4)) RetailWorld.Out.WriteLine("  log " + x); Environment.Exit(1); }
    }
    static int Charges() { return (int)cmT.GetProperty("Charges").GetValue(cm, null); }
    static void SetCharges(int c) { cmT.GetProperty("Charges").SetValue(cm, c, null); }
    static float ChargeLeft() { return (float)qf.Invoke(cm, new object[] { false }); }
    static void TableSet(string n, object v) { var s = table.GetType().GetMethods(RetailWorld.All).First(m => m.Name == "Set" && m.IsGenericMethod && m.GetParameters()[0].ParameterType == typeof(int)).MakeGenericMethod(v.GetType()); var ps = new object[s.GetParameters().Length]; ps[0] = w.Hash(n); ps[1] = v; for (int i = 2; i < ps.Length; i++) ps[i] = s.GetParameters()[i].DefaultValue; s.Invoke(table, ps); }

    static void Release(float now)
    {
        // #mY.#aY, charge branch (server): start the single recharge timer only when spending from full, then spend
        int max = (int)cmT.GetProperty("MaxCharges").GetValue(cm, null);
        float cd = (float)cmT.GetProperty("Cooldown").GetValue(cm, null);
        if (cd > 0 && Charges() >= max) nf.Invoke(cm, new object[] { cd * 1f });
        if (Charges() > 0) SetCharges(Charges() - 1);
    }

    static void Run(string root)
    {
        var O = RetailWorld.Out;
        w = new RetailWorld(root);
        var owner = w.Spawn("Character");
        var ass = w.SpawnWith("AbilityStateSystem", "Owner", owner);
        w.Set(ass, "Owner", owner);
        w.Set(owner, "CastingAbilityIndex", -1);
        self = w.Handle(ass);
        var stateSystem = w.CoreT.GetProperty("StateSystem", RetailWorld.All).GetValue(w.Client, null);
        table = stateSystem.GetType().GetMethods(RetailWorld.All).First(m => m.Name == "#WYb" && m.GetParameters().Length == 1).Invoke(stateSystem, new[] { w.TypeId("SunlightAbility") });
        TableSet("Owner", owner); TableSet("AbilityIndex", 0); TableSet("AbilityGroupIndex", -1);
        TableSet("Cooldown", 5.5f); TableSet("MaxCharges", 3); TableSet("Charges", 3);
        cmT = w.Unity.GetType("#f.#cm");
        cm = cmT.GetConstructors(RetailWorld.All).First().Invoke(new[] { table, self });
        gY = w.Method("#f.#mY", "#gY"); vx = w.Method("#f.#mY", "#VX");
        ak = w.Method("#f.#Sk", "#Ak"); yk = w.Method("#f.#Sk", "#yk");
        nf = cmT.GetMethod("#nf", RetailWorld.All); qf = cmT.GetMethod("#qf", RetailWorld.All);
        O.WriteLine("SunlightAbility: Cooldown " + cmT.GetProperty("Cooldown").GetValue(cm, null) + ", MaxCharges " + cmT.GetProperty("MaxCharges").GetValue(cm, null) + ", Charges " + Charges());

        foreach (var scenario in new[] { "plain", "booster #Ak 0.8 s per hit", "booster #yk 0.8 fraction" })
        {
            SetCharges(3); nf.Invoke(cm, new object[] { 0f });
            float dt = 1f / 30; var log = new List<string>(); var casts = new[] { 0, 27, 54 }; // three back-to-back releases (27 ticks apart, cast gate min span)
            int prev = 3;
            for (int n = 0; n <= 600; n++)
            {
                float now = n * dt; w.SetTime(now);
                if (casts.Contains(n)) { Release(now); log.Add("t" + n + ":cast->" + Charges()); }
                if (scenario != "plain" && (n == 10 || n == 37 || n == 64)) // one heal hit after each cast
                {
                    if (scenario.Contains("#Ak")) ak.Invoke(null, new object[] { w.Client, table, 0.8f }); else yk.Invoke(null, new object[] { w.Client, table, 0.8f });
                    log.Add("t" + n + ":hit left=" + ChargeLeft().ToString("0.00"));
                }
                var args = new object[] { w.Client, self, cm, dt };
                gY.Invoke(null, args); cm = args[2];
                if (Charges() != prev && !casts.Contains(n)) log.Add("t" + n + ":+charge->" + Charges());
                prev = Charges();
            }
            O.WriteLine(scenario + ": " + string.Join("  ", log));
        }
        O.WriteLine("model check: parallel timers would return charges at ticks 165,192,219 (plain); the retail rule returns them one Cooldown apart (single timer restarted on each return).");

        // GCD countdown on the owner
        w.Set(owner, "GlobalCooldownLeft", 0.2f);
        int k = 0; while (w.Get<float>(owner, "GlobalCooldownLeft") > 0 && k < 20) { vx.Invoke(null, new object[] { w.Client, self, 1f / 30 }); k++; }
        O.WriteLine("GlobalCooldownLeft 0.2 reaches 0 after " + k + " AbilityStateSystem updates of 1/30 s (#mY.#VX: left -= dt, floor 0)");
        // #Ak clamp: reducing more than what is left leaves 0.1 s
        SetCharges(2); nf.Invoke(cm, new object[] { 0.5f }); ak.Invoke(null, new object[] { w.Client, table, 0.8f });
        O.WriteLine("#Ak on a charge timer with 0.5 s left and 0.8 s boost -> left " + ChargeLeft().ToString("0.000") + " (clamped to keep 0.1 s; no carry-over)");
    }
}
