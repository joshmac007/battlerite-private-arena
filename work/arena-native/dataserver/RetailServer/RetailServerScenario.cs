// Scenario half of RetailServerProbe: champion setup through the retail server setup functions, the server cast intake and the
// per-frame retail updates. Reflection helpers are in RetailServerProbe.cs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using DataHost.Oracle;

partial class RetailServerProbe
{
    sealed class Champ
    {
        public string Type; public object Id, Ass, Self; public int Started, Counter, Frame;
        public List<string> Log = new List<string>();
    }

    static object DataTypeId(string typeName, string constName)
    {
        var get = w.CoreT.GetMethods(All).First(m => m.Name == "GetData" && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == w.TypeIdT && m.GetParameters()[1].ParameterType == typeof(int) && m.ReturnType == w.GameValueT);
        var gv = get.Invoke(Core, new[] { w.TypeId(typeName), (object)w.Hash(constName) });
        var conv = w.GameValueT.GetMethods(All).First(m => (m.Name == "op_Implicit" || m.Name == "op_Explicit") && m.ReturnType == w.TypeIdT && m.GetParameters()[0].ParameterType == w.GameValueT);
        return conv.Invoke(null, new[] { gv });
    }

    static Champ Setup(string type, int team, float x, float y)
    {
        var c = new Champ { Type = type };
        c.Id = w.SpawnWith(type, "Position", w.V2(x, y));
        w.Set(c.Id, "Team", team);
        w.Set(c.Id, "Position", w.V2(x, y));
        w.Set(c.Id, "CastingAbilityIndex", -1);
        try { w.Set(c.Id, "Health", DataValue<float>(w.TypeId(type), "MaxHealth")); } catch { }   // host glue: the server's spawn sets Health
        c.Ass = w.SpawnWith("AbilityStateSystem", "Owner", c.Id);
        w.Set(c.Ass, "Owner", c.Id);
        w.Set(c.Id, "AbilityStateSystem", c.Ass);
        c.Self = w.Handle(c.Ass);
        // retail server ability setup (no client caller): abilities from Ability1..8/Mount/Taunt/Consumables/LimitBreak + referenced
        // abilities (#HX -> #IX -> #Sk.#Jj), slots (#LX), ability groups (#NX), EX flags (#UX)
        mHX.Invoke(null, new[] { Core, c.Self });
        mLX.Invoke(null, new[] { Core, c.Self, DataTypeId("AbilityStateSystem", "AbilitySlotType") });
        mNX.Invoke(null, new[] { Core, c.Self, DataTypeId("AbilityStateSystem", "AbilityGroup") });
        mUX.Invoke(null, new[] { Core, c.Self });
        return c;
    }

    static int CurrentFrame() { return Convert.ToInt32(w.CoreT.GetProperty("CurrentFrame", All).GetValue(Core, null)); }
    static List<object> Abilities(Champ c) { return List(c.Ass, "Abilities").Select(Table).ToList(); }
    static List<object> Slots(Champ c) { return List(c.Ass, "AbilitySlots").Select(Table).ToList(); }

    static void DumpAbilities(Champ c)
    {
        var abs = Abilities(c); var slots = Slots(c);
        O.WriteLine(c.Type + ": " + abs.Count + " ability tables, " + slots.Count + " slots, " + List(c.Ass, "AbilityGroups").Count + " groups, charge slots [" +
            string.Join(",", ChargeSlots(c)) + "]");
        for (int i = 0; i < abs.Count; i++)
        {
            var t = abs[i];
            O.WriteLine(string.Format("  ability[{0}] {1,-28} idx {2} Cooldown {3} MaxCharges {4} Charges {5} Group {6}", i, Name(TableTypeId(t)), TGet<int>(t, "AbilityIndex"),
                F(TGet<float>(t, "Cooldown")), TGet<int>(t, "MaxCharges"), TGet<int>(t, "Charges"), TGet<int>(t, "AbilityGroupIndex")));
        }
        O.WriteLine("  slots -> SlotId: " + string.Join(" ", slots.Select((s, i) => i + ":" + TGet<int>(s, "SlotId"))));
    }
    static List<int> ChargeSlots(Champ c)
    {
        var getList = w.CoreT.GetMethods(All).First(m => m.Name == "GetList" && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == w.IdT && m.GetParameters()[1].ParameterType == typeof(int));
        var l = getList.Invoke(Core, new object[] { c.Ass, w.Hash("ChargeAbilitySlots") });
        var res = new List<int>(); var en = l.GetType().GetMethod("GetEnumerator").Invoke(l, null);
        var mn = en.GetType().GetMethod("MoveNext"); var cur = en.GetType().GetProperty("Current");
        while ((bool)mn.Invoke(en, null)) { var gv = cur.GetValue(en, null); res.Add((int)w.GameValueT.GetMethods(All).First(m => m.Name == "op_Implicit" && m.ReturnType == typeof(int) && m.GetParameters()[0].ParameterType == w.GameValueT).Invoke(null, new[] { gv })); }
        return res;
    }

    // ---------- movement command (server path of #E7b::#Ot) ----------
    static object Command(Champ c, float t, float dt, float dx, float dy, int wantSlot)
    {
        var xd = Activator.CreateInstance(xdT);
        RetailWorld.Fields(xdT, w.Vec2T)[0].SetValue(xd, w.V2(dx, dy));
        var xf = RetailWorld.Fields(xdT, typeof(float)); xf[0].SetValue(xd, w.Get<float>(c.Id, "MovementSpeed")); xf[1].SetValue(xd, 1f); xf[2].SetValue(xd, 1f);
        var xi = RetailWorld.Fields(xdT, typeof(int)); // WantsToCastIndex, WantsToCastSlot, WantsToCastCounter, release counter, current release counter, client interrupt counter
        if (wantSlot >= 0)
        {
            c.Counter++;
            var slot = Slots(c)[wantSlot];
            xi[0].SetValue(xd, TGet<int>(slot, "SlotId")); xi[1].SetValue(xd, wantSlot);
        }
        else { xi[0].SetValue(xd, w.Get<int>(c.Id, "WantsToCastIndex")); xi[1].SetValue(xd, w.Get<int>(c.Id, "WantsToCastSlot")); }
        xi[2].SetValue(xd, c.Counter);
        var oc = Activator.CreateInstance(ocT);
        var of = RetailWorld.Fields(ocT, typeof(float)); of[0].SetValue(oc, t); of[1].SetValue(oc, dt); of[2].SetValue(oc, w.Get<float>(c.Id, "Acceleration"));
        // server frame of the command: the server path reads TimeScale/MovementSpeed "at that frame" from the core's state history
        // (#N3b(id, hash, frame, default)); headless, the history only holds the core's CurrentFrame, so stamp commands with it.
        var oi = RetailWorld.Fields(ocT, typeof(int)); oi[0].SetValue(oc, CurrentFrame()); oi[1].SetValue(oc, -1);
        ocT.GetFields(All).First(f => f.FieldType == xdT).SetValue(oc, xd);
        return oc;
    }

    // ---------- the server's missing cast intake (mirrors the shared sequence in the client-local #JY::#DY) ----------
    static string Intake(Champ c)
    {
        int wtc = w.Get<int>(c.Id, "WantsToCastCounter");
        if (wtc <= c.Started) return null;
        c.Started = wtc;
        int idx = w.Get<int>(c.Id, "WantsToCastIndex"), slot = w.Get<int>(c.Id, "WantsToCastSlot");
        var table = Abilities(c)[idx]; var cm = Cm(table, c.Self);
        var args = new object[] { Core, c.Self, cm, null };
        var ky = mWX.Invoke(null, args);
        if (Convert.ToInt32(ky) != 0) return "rejected " + Name(TableTypeId(table)) + " (#WX " + ky + ")";
        var set = ofT.GetMethods(All).First(m => m.Name == "Set" && m.IsGenericMethod && m.GetParameters()[0].ParameterType == typeof(int)).MakeGenericMethod(typeof(int));
        var ps = new object[set.GetParameters().Length]; ps[0] = w.Hash("AbilityCastCounter"); ps[1] = wtc; for (int i = 2; i < ps.Length; i++) ps[i] = set.GetParameters()[i].DefaultValue;
        set.Invoke(table, ps);
        mZX.Invoke(null, new[] { Core, c.Self, cm, (object)slot, Activator.CreateInstance(w.IdT) });
        return "start " + Name(TableTypeId(table)) + " slot " + slot;
    }

    static bool useJY = true;
    static void UpdateAbilitySystem(Champ c, float dt)
    {
        if (useJY)
        {
            try { var args = new object[] { Core, Edc(c.Ass), dt }; mJYUpdate.Invoke(null, args); return; }
            catch (Exception e) { O.WriteLine("  #JY.Update threw (" + RetailWorld.Unwrap(e) + "); switching to the shared calls without the presentation step #HY"); useJY = false; }
        }
        mVX.Invoke(null, new object[] { Core, c.Self, dt });
        var abs = Abilities(c);
        foreach (int i in ChargeSlots(c))
        {
            if (i >= abs.Count || TGet<int>(abs[i], "MaxCharges") <= 0) continue;
            var a = new object[] { Core, c.Self, Cm(abs[i], c.Self), dt }; mGY.Invoke(null, a);
        }
        var a7 = new object[] { Core, c.Self, dt, null }; m7X.Invoke(null, a7);
        mIY.Invoke(null, new object[] { Core, c.Self, dt });
    }
}
