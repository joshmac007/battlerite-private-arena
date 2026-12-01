// Drill matrix: one isolated scenario per (champion, ability item, battlerite variant, target placement, precondition).
//
// Items per champion (retail catalog, Characters\<Name>): every slot Ability1..8 with its AbilityNext chain links, the EX variant
// (Ability<i>EX / EXAbility) and its chain, ultimates (IsUltimateAbility, energy gate), recasts (cast object RecastAbility), the
// ChargedAbility variant (Rage=1), and every battlerite of the champion as a variant of the ability it modifies (replacement ability,
// rite-granted recast, numeric modifiers seen through RiteLoadout.Effective, triggers observed only).
// Placement: caster at a fixed open map site facing +X; an enemy TutorialDummy (Character with no abilities, never given input) at
// family-specific distances (in range center, edge, out of range, behind a wall for projectiles), an ally dummy for heals/shields,
// self for self buffs / channels / dashes. Preconditions: energy = cost (EX/ultimate; one cost-1 rejection drill each), Rage=1
// (charged variant) / 0 (base), Rage = MaxRage (rage champions), target buffs the cast object references (chilled/ignited/static...).
//
// Expected outcomes (Expect) are derived from retail data plus the measured rules in specs/*.md, never by running the sim:
//   release tick    cast-pipeline R2 + gate: press on tick a (virtual start a-1), windup ceil(30*CT) - c, c = min(2, max(0, g)) with g =
//                   idle ticks since the previous cast ended (first cast: c = 2); CastTime through the rite loadout.
//   energy          R10: cost (EnergyCost, ultimates 100) on the release tick when SubtractEnergy; EnergyGain on a damaging enemy hit / ally heal.
//   cast object     Ability.CastObject spawns on the release tick (projectile.md s2, melee-throw-area.md M1).
//   hit / miss      projectile.md s3-s5 (swept segment, Radius state + SpellCollisionRadius, range end = Range from the owner), melee
//                   Radius/Range + target radius, throw/area/AOE landing Radius + target radius, PBAoE Radius + target radius.
//   hit tick        projectile: first tick k > spawn with travel(age_k) >= D - offset - (r_p + r_t), age on the 34 ms world clock; melee:
//                   spawn tick; PBAoE: spawn + ceil(ImpactDelay/34 ms); throw: spawn + ceil(duration/34 ms) (+-1).
//   amounts         Damage / Healing / SelfHealing / ShieldAmount / EnergyGain constants through RiteLoadout.Effective.
//   buffs           Effects buff application table (recipient, trigger, duration constant: effects-and-buffs.md s2.1), durations
//                   through the loadout; removal on the first tick with world age >= Duration (README: world clock).
//   knockback       KnockbackRange|KnockbackDistance / KnockbackDuration constants of the cast object (movement.md s6).
//   removal         projectile hit/range end tick, melee M9 (first k > S with age >= MeleeLifeTime), buffs world age, channel buff
//                   ChannelTicks (R11).
// Where no rule exists the expectation is Unknown and only the observation is reported.
// Replay corrections (2026-11-29): expectations proven wrong by replays (library / kit / newer-kits fixers, kit gate measured rules) are fixed by
// generic rules (walls: contacts resolve before walls within one tick; recasts pressed after the source travel; every chain link pressed;
// ImpactDamage / DamageList / MinDamage; UseKnockback False; *Consume buffs) and per-object rules in Correct(); each names its evidence.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Cast;
using DataHost.Components;
using DataHost.Effects;
using DataHost.Movement;
using DataHost.Rites;
using DataHost.Strikes;
using MathCore;

namespace DataHost.Drills
{
    public enum TargetKind { EnemyCenter, EnemyEdge, EnemyOut, EnemyBehindWall, EnemyNear, Ally, Self }

    public sealed class DrillPress
    {
        public int Tick, Slot, ForceAbility; public bool Ex; public float AimX = 1, AimY = 0; public float? CursorX, CursorY; public string Why;
    }

    public sealed class DrillPre
    {
        public string Kind;      // energy | charged | rage | buff | health
        public string Who;       // caster | enemy | ally
        public int TypeId; public string Name; public double Value;
        public override string ToString() { return Kind + ":" + Who + (Name != null ? ":" + Name : "") + (Value != 0 ? "=" + Value : ""); }
    }

    /// <summary>One expected outcome. Unknown = no rule; the runner records the observation only.</summary>
    public sealed class Expect
    {
        public string Check;          // cast.started, cast.release, energy.release, spawn.castObject, hit, hit.tick, damage, heal, shield, energy.final, buff:X, duration:X, knockback, knockback.distance, remove:X, caster.displacement, cast.rejected
        public string Seat;           // caster | enemy | ally
        public bool? Bool; public double? Num; public double Tol; public int? Tick; public int TickTol; public string Text;
        public bool Unknown; public string Rule; public string Owner;
        public string Show() { if (Unknown) return "unknown"; if (Bool.HasValue) return Bool.Value ? "yes" : "no"; if (Tick.HasValue) return "t" + Tick + (TickTol > 0 ? "+-" + TickTol : ""); if (Num.HasValue) return Num.Value.ToString("0.###") + (Tol > 0 ? "+-" + Tol : ""); return Text ?? "?"; }
    }

    public sealed class DrillScenario
    {
        public string Id, Champion, ChampionType; public int ChampionId;
        public int Slot; public bool Ex; public string Variant;          // base | chain2.. | ex | ex-chain2 | ultimate | recast | charged | uncharged | energy-short | rage | prebuff:X | rite
        public int AbilityId; public string Ability; public int RiteId; public string Rite; public string RiteClass;
        public string Family; public int CastObjectId; public string CastObject; public bool KitScripted; public string KitOwner;
        public TargetKind Target; public float Distance;
        public Vector2 CasterPos, EnemyPos, AllyPos; public bool HasEnemy, HasAlly;
        public double CasterEnergy = 0; public bool Charged; public int Rage; public double? CasterHealth, AllyHealth;
        public readonly List<int> Rites = new List<int>();
        public readonly List<DrillPre> Pre = new List<DrillPre>();
        public readonly List<DrillPress> Presses = new List<DrillPress>();
        public int Ticks = 120;
        public readonly List<Expect> Expected = new List<Expect>();
        public string Notes;
        public readonly List<string> PrefixObjects = new List<string>();
        public string ItemKey;      // champion|item (coverage row): ability name or rite name
        public string Group;        // ability | rite
        public double ExpCost; public int MinTicks;      // energy cost on the release tick (for corrected energy.final)
        public readonly List<string> Corrections = new List<string>();   // replay-evidence corrections applied to the constants-only expectations
    }

    /// <summary>One ability item of a champion kit (slot press that casts AbilityId).</summary>
    public sealed class KitItem
    {
        public int Slot; public bool Ex; public string Variant; public AbilityDef A; public AbilityDef Prefix; public AbilityDef Prefix2; public bool Charged;
        public RecastSpec Recast;   // recast item: window spec (prefix = source)
        public List<AbilityDef> Chain;   // every prefix link in press order (chain3+ need all of them; library fixer: Jamila AssassinsCutFourth needs 4 presses)
        public override string ToString() { return "slot" + Slot + (Ex ? "EX" : "") + " " + Variant + " " + A.Name; }
    }

    public sealed class DrillMatrix
    {
        public const int MsPerTick = 34, PressTick = 5, DummyType = 1233344932;
        /// <summary>Client -> server send delay of a press (ticks). Live harness: 267 of 293 single-press live drills started 2 ticks after
        /// the client press. DrillRunner delivers each client-sent press this many ticks later; expectations count from the arrival.
        /// Env DRILL_SEND_DELAY overrides (0 = the press tick is the server tick, as before 2026-11-30).</summary>
        public static int SendDelayTicks = ReadDelay();
        static int ReadDelay() { int d; return int.TryParse(Environment.GetEnvironmentVariable("DRILL_SEND_DELAY"), out d) ? d : 2; }
        public readonly RetailCatalog Cat; public readonly AbilityLibrary Lib; public readonly BuffCatalog Buffs; public readonly RiteCatalog Rites;
        public readonly MapGeometry Map;
        public Vector2 Site, WallSite; public float WallDistance = -1; public bool HasWallSite;
        public float DummyRadius = 0.6f;
        public readonly List<DrillScenario> Scenarios = new List<DrillScenario>();
        public readonly SortedDictionary<string, string> KitOwnerByType = new SortedDictionary<string, string>(StringComparer.Ordinal);
        public readonly Dictionary<int, string> ScriptOwner = new Dictionary<int, string>();
        public readonly List<string> Log = new List<string>();
        readonly HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);

        public DrillMatrix(RetailCatalog cat, BuffCatalog buffs, RiteCatalog rites, MapGeometry map)
        {
            Cat = cat; Lib = new AbilityLibrary(cat); Buffs = buffs; Rites = rites; Map = map;
            RetailType dt; if (cat.TryGet(DummyType, out dt)) { RetailState s; if (dt.TryState("SpellCollisionRadius", out s)) try { DummyRadius = (float)s.DefaultFloat; } catch { } }
            FindSites();
        }

        // ------------------------------------------------------------------ map sites
        void FindSites()
        {
            MapHit h; bool found = false;
            for (int r = 0; r <= 24 && !found; r++)
                for (int x = -r; x <= r && !found; x++)
                    for (int y = -r; y <= r && !found; y++)
                    {
                        if (Math.Max(Math.Abs(x), Math.Abs(y)) != r) continue;
                        var p = new Vector2(x - 8, y);
                        bool clear = !Map.Sweep(p, p + new Vector2(15, 0), 0.7f, 0xFF, out h) && !Map.Sweep(p, p + new Vector2(-3, 0), 0.7f, 0xFF, out h);
                        if (clear) { Site = p; found = true; }
                    }
            if (!found) { Site = new Vector2(-6, 0); Log.Add("no fully open 17 m lane found; using (-6,0)"); }
            // wall site: a projectile-blocking wall (CollisionFlags 71) 2.5..4.5 m ahead of an open start, open floor 1.5 m behind it
            for (int x = -14; x <= 12 && !HasWallSite; x++)
                for (int y = -10; y <= 10 && !HasWallSite; y++)
                {
                    var p = new Vector2(x, y);
                    if (Map.Sweep(p, p + new Vector2(-1.5f, 0), 0.7f, 0xFF, out h)) continue;
                    if (!Map.Sweep(p, p + new Vector2(8, 0), 0.25f, 71, out h)) continue;
                    float d = h.Point.X - p.X; if (d < 2.5f || d > 4.5f) continue;
                    WallSite = p; WallDistance = d; HasWallSite = true;
                }
            Log.Add("site " + Site.X + "," + Site.Y + (HasWallSite ? "; wall site " + WallSite.X + "," + WallSite.Y + " wall at +" + WallDistance.ToString("0.00") : "; no wall site"));
        }

        // ------------------------------------------------------------------ kit items
        public List<KitItem> Items(RetailType ch)
        {
            var list = new List<KitItem>(); var seen = new HashSet<string>();
            Action<KitItem> add = it => { if (it.A != null && seen.Add(it.Slot + ":" + it.Ex + ":" + it.Variant + ":" + it.A.TypeId)) list.Add(it); };
            int chargedSlot = ch.Is("ChargedAbility") ? ch.Int("ChargedAbilitySlot") + 1 : -1;
            var charged = chargedSlot > 0 ? Lib.Get(ch.TypeId("ChargedAbilityType")) : null;
            for (int i = 1; i <= 8; i++)
            {
                var b = Lib.Get(ch.TypeId("Ability" + i)); if (b == null) continue;
                bool isCh = charged != null && i == chargedSlot;
                add(new KitItem { Slot = i, Variant = b.IsUltimate ? "ultimate" : isCh ? "uncharged" : "base", A = b });
                Chain(add, i, false, b, isCh ? "uncharged-" : "");
                var ex = Lib.Get(ch.TypeId("Ability" + i + "EX")) ?? Lib.Get(b.EXAbility);
                if (ex != null) { add(new KitItem { Slot = i, Ex = true, Variant = "ex", A = ex }); Chain(add, i, true, ex, "ex-"); }
                if (isCh) add(new KitItem { Slot = i, Variant = "charged", A = charged, Charged = true });
                foreach (var src in new[] { b, ex }) if (src != null && src.Recast != null && Lib.Get(src.Recast.RecastAbility) != null)
                    add(new KitItem { Slot = src.Recast.RecastSlotIndex > 0 ? src.Recast.RecastSlotIndex : i, Variant = "recast", A = Lib.Get(src.Recast.RecastAbility), Prefix = src, Recast = src.Recast, Ex = false });
            }
            return list;
        }
        void Chain(Action<KitItem> add, int slot, bool ex, AbilityDef root, string pfx)
        {
            var prev = root; var prev2 = (AbilityDef)null; int k = 2; var seen = new HashSet<int> { root.TypeId }; var links = new List<AbilityDef> { root };
            for (var d = Lib.Get(root.AbilityNext); d != null && seen.Add(d.TypeId) && k <= 5; d = Lib.Get(d.AbilityNext), k++)
            {
                add(new KitItem { Slot = slot, Ex = false, Variant = pfx + "chain" + k, A = d, Prefix = prev, Prefix2 = prev2, Charged = false, Chain = new List<AbilityDef>(links) });
                links.Add(d);
                if (ex && k == 2) { }   // EX chain links are cast by the plain slot press after the EX
                prev2 = prev; prev = d;
            }
        }

        // ------------------------------------------------------------------ geometry and families
        public static string FamilyOf(RetailType co)
        {
            if (co == null) return "none";
            if (ProjectileDef.IsProjectileFamily(co)) return ProjectileDef.For(co).Template == ProjectileTemplate.AOE ? "AOEProjectile" : ProjectileDef.For(co).Template == ProjectileTemplate.Projectile ? "Projectile" : "Projectile:" + ProjectileDef.For(co).Template;
            if (MeleeDef.IsMelee(co)) return "Melee";
            if (ThrowDef.IsThrow(co)) return "Throw";
            if (AreaDef.IsArea(co)) return "Area";
            if (PBAoEDef.IsPBAoE(co)) return "PBAoE";
            if (DisplacementDef.IsDisplacement(co) && !co.Is(DisplacementDef.KnockbackId)) return DisplacementDef.For(co).Kind == DisplacementKind.Dash ? "Dash" : "Travel";
            if (co.Is(BuffCatalog.BuffTemplateId)) return co.Is("Channeling") ? "Channel" : co.Is("RecastBuff") ? "RecastBuff" : "Buff";
            return "Generic";
        }
        static double SafeF(EffectiveType e, string n, double d) { try { return e.Float(n, d); } catch { return d; } }
        static float StateF(RetailType t, string n, float d) { RetailState s; if (t != null && t.TryState(n, out s)) try { return (float)s.DefaultFloat; } catch { } return d; }

        sealed class Rel { public bool Hostile, Friendly, SelfOnly, NoVocab; public double Damage, Heal, SelfHeal, Shield, Gain; }
        /// <summary>Direct-hit damage of a cast object [evidence: kit fixer, the drill read only Damage]: Damage, else ImpactDamage, else
        /// DamageList[index] (index = links of the same object before this cast), else MinDamage (lerp(Min, Max, ChargeupFraction) at fraction 0 for a tap;
        /// Destiny kit report: ChargedBolt 8, 9 with Power Attachment).</summary>
        static double DamageOf(RetailType co, EffectiveType eff, int index, out string src)
        {
            src = "Damage"; double d = SafeF(eff, "Damage", 0); if (d > 0) return d;
            if (co.HasConst("ImpactDamage")) { d = SafeF(eff, "ImpactDamage", 0); if (d > 0) { src = "ImpactDamage"; return d; } }
            if (co.HasConst("DamageList")) { var l = co.FloatList("DamageList").ToList(); if (l.Count > 1 && Math.Abs(l[0] - (l.Count - 1)) < 1e-6) l.RemoveAt(0); if (l.Count > 0) { int i = Math.Min(index, l.Count - 1); src = "DamageList[" + i + "]"; return l[i]; } }
            if (co.HasConst("MinDamage")) { d = SafeF(eff, "MinDamage", 0); if (d > 0) { src = "MinDamage (charge fraction 0)"; return d; } }
            return 0;
        }
        Rel Relation(RetailType co, EffectiveType eff, string fam)
        {
            string r0;
            var r = new Rel { Damage = DamageOf(co, eff, 0, out r0), Heal = SafeF(eff, "Healing", 0), Shield = SafeF(eff, "ShieldAmount", SafeF(eff, "ShieldValue", 0)), Gain = SafeF(eff, "EnergyGain", 0) };
            r.SelfHeal = co.HasConst("SelfHealing") ? SafeF(eff, "SelfHealing", 0) : r.Heal;
            var apps = Buffs.ApplicationsFor(co).Where(a => a.Applies && !a.IsKnockback).ToList();
            r.Hostile = r.Damage > 0 || apps.Any(a => a.Recipient == Recipient.HitTarget || a.Recipient == Recipient.AreaEnemies) || co.HasConst("KnockbackType") || co.HasConst("KnockbackRange");
            r.Friendly = r.Heal > 0 || r.Shield > 0 || apps.Any(a => a.Recipient == Recipient.HitAlly || a.Recipient == Recipient.AreaAllies || a.Recipient == Recipient.HitAllyAndOwner);
            r.SelfOnly = fam == "Buff" || fam == "Channel" || fam == "RecastBuff" || fam == "Dash" || fam == "Travel";
            if (!r.Hostile && !r.Friendly && !r.SelfOnly && fam != "Generic" && fam != "none") { r.Hostile = true; r.NoVocab = true; }   // a spell object with no vocabulary: treat as offensive, amounts 0
            return r;
        }

        /// <summary>Reach of the cast object along +X from the caster (for placements); also the hit radius around a landing point.</summary>
        sealed class Geo { public float Reach, LandRadius, MinReach; public bool Landing; public string Note; }
        Geo Geometry(RetailType co, EffectiveType eff, string fam)
        {
            var g = new Geo();
            switch (fam)
            {
                case "Projectile": case "Projectile:Bouncing": case "Projectile:Curve": case "Projectile:Curve2":
                    { var d = ProjectileDef.For(co); float range = (float)eff.Derived("Range", -d.SpawnOffset.Y) + d.SpawnOffset.Y; g.Reach = range; g.LandRadius = StateF(co, "Radius", 0.3f); break; }
                case "AOEProjectile": { g.Landing = true; g.Reach = (float)SafeF(eff, "MaxRange", SafeF(eff, "Range", 8)); g.LandRadius = (float)SafeF(eff, "Radius", 1); break; }
                case "Melee": { var d = MeleeDef.For(co); g.Reach = d.UseLineCollision ? d.Range : (float)SafeF(eff, "Radius", d.Radius); g.LandRadius = 0; break; }
                case "Throw": { var d = ThrowDef.For(co); g.Landing = true; g.Reach = d.MaxRange > 0 ? d.MaxRange : 8; g.MinReach = d.MinRange; g.LandRadius = (float)SafeF(eff, "Radius", d.Radius); break; }
                case "Area": { var d = AreaDef.For(co); g.Landing = true; g.Reach = (float)SafeF(eff, "MaxRange", SafeF(eff, "Range", 6)); if (g.Reach <= 0.5f) g.Reach = 6; g.LandRadius = (float)SafeF(eff, "Radius", d.Radius); if (d.IsLine) g.Note = "line area"; break; }
                case "PBAoE": { g.Reach = (float)SafeF(eff, "Radius", PBAoEDef.For(co).Radius); break; }
                case "Dash": case "Travel": { var d = DisplacementDef.For(co); g.Reach = d.MaxRange > 0 ? d.MaxRange : d.Range > 0 ? d.Range : 6; g.MinReach = d.MinRange; break; }
                default: g.Reach = 3; break;
            }
            if (g.Reach <= 0 || float.IsNaN(g.Reach)) g.Reach = 3;
            g.Reach = Math.Min(g.Reach, 16);
            return g;
        }

        /// <summary>Ticks from a source ability's release until the caster's own travel (its cast object, or a displacement the object spawns) ends:
        /// PreWaitTime + Duration + PostWaitTime on the world clock + 2 ticks margin. 0 when the source moves nobody.</summary>
        int TravelTicks(AbilityDef src, RiteLoadout lo, out string note)
        {
            note = null; RetailType pco; if (src == null || !Cat.TryGet(src.CastObject, out pco)) return 0;
            var cands = new List<RetailType> { pco };
            foreach (var c in pco.Consts.Values) if (c.ValueType == "GameObjectTypeId") { var r = pco.TypeRef(c.Name); if (r != null && r.Id != pco.Id) cands.Add(r); }
            foreach (var t in cands)
            {
                if (!DisplacementDef.IsDisplacement(t) || t.Is(DisplacementDef.KnockbackId)) continue;
                var d = DisplacementDef.For(t); double dur = SafeF(lo.Effective(t), "Duration", d.Duration);
                double total = d.PreWaitTime + Math.Max(dur, d.MinDuration) + d.PostWaitTime; if (total <= 0) continue;
                note = t.Name + " " + total.ToString("0.###") + " s";
                return AgeTicks(total) + 2;
            }
            return 0;
        }

        // ------------------------------------------------------------------ cast rule
        public static int CastTicksRaw(double ct) { return (int)Math.Ceiling(Math.Round(30 * ct, 6)); }
        public static int PostTicks(double post) { return Math.Max(1, (int)Math.Ceiling(Math.Round(30 * post, 6))); }
        /// <summary>cast-pipeline R2 + gate (L = 2): idle = ticks between the previous cast's end and the virtual start (int.MaxValue = none).</summary>
        public static int Windup(double ct, int idle) { int L = 2; int c = idle >= 100000 ? L : Math.Min(L, Math.Max(0, idle + L - 2)); return Math.Max(1, CastTicksRaw(ct) - c); }
        public static int AgeTicks(double seconds) { return Math.Max(1, (int)Math.Ceiling((seconds * 1000 - 0.5) / MsPerTick)); }

        double Ct(RiteLoadout lo, AbilityDef a) { return SafeF(lo.Effective(a.TypeId), "CastTime", a.CastTime); }
        double Post(RiteLoadout lo, AbilityDef a) { return SafeF(lo.Effective(a.TypeId), "PostCastTime", a.PostCastTime); }
        double GateCost(RiteLoadout lo, AbilityDef a) { double c = SafeF(lo.Effective(a.TypeId), "EnergyCost", a.EnergyCost); if (a.IsUltimate && c <= 0) c = 100; return c; }
        double Cost(RiteLoadout lo, AbilityDef a) { return a.SubtractEnergy ? GateCost(lo, a) : 0; }

        // ------------------------------------------------------------------ generation
        public void Generate(IList<KeyValuePair<string, int>> champions, Func<string, int, bool> evidence)
        {
            RetailType dummy; Cat.TryGet(DummyType, out dummy);
            foreach (var kv in champions)
            {
                RetailType ch; if (!Cat.TryGet(kv.Value, out ch)) { Log.Add("champion type missing " + kv.Key); continue; }
                int before = Scenarios.Count;
                var items = Items(ch);
                var noRites = new RiteLoadout(Rites, new int[0]);
                foreach (var it in items) ForItem(kv.Key, ch, it, noRites, null, "ability");
                // battlerites: each rite as a variant of the ability it modifies
                var rites = Rites.Rites.Where(r => r.Type.Path != null && r.Type.Path.StartsWith(ch.Path + "\\", StringComparison.Ordinal)).OrderBy(r => r.Type.Name).ToList();
                foreach (var ri in rites)
                {
                    var lo = new RiteLoadout(Rites, new[] { ri.Type.Id });
                    var rs = RecastSpec.FromRite(ri.Type, Lib);
                    KitItem target = null;
                    if (rs != null)
                    {
                        var src = Lib.Get(rs.SourceAbility); var rec = Lib.Get(rs.RecastAbility);
                        var srcItem = items.FirstOrDefault(i => i.A.TypeId == rs.SourceAbility);
                        if (src != null && rec != null && srcItem != null)
                            target = new KitItem { Slot = rs.RecastSlotIndex > 0 ? rs.RecastSlotIndex : srcItem.Slot, Variant = "rite-recast", A = rec, Prefix = src, Recast = rs };
                    }
                    if (target == null && ri.Ability != null)
                    {
                        var baseItem = items.FirstOrDefault(i => i.A.TypeId == ri.Ability.Id) ?? items.FirstOrDefault(i => ri.Ability.Is(i.A.TypeId));
                        if (baseItem != null)
                        {
                            int rep = lo.ResolveAbility(baseItem.A.TypeId);
                            var a = rep != baseItem.A.TypeId && Lib.Get(rep) != null ? Lib.Get(rep) : baseItem.A;
                            target = new KitItem { Slot = baseItem.Slot, Ex = baseItem.Ex, Variant = rep != baseItem.A.TypeId ? "rite-replace" : "rite", A = a, Prefix = baseItem.Prefix, Prefix2 = baseItem.Prefix2, Charged = baseItem.Charged, Recast = baseItem.Recast, Chain = baseItem.Chain };
                        }
                    }
                    if (target == null) { var m1 = items.FirstOrDefault(i => i.Slot == 1 && i.Variant == "base") ?? items.FirstOrDefault(); if (m1 == null) continue; target = new KitItem { Slot = m1.Slot, Variant = "rite-kitwide", A = m1.A }; }
                    ForItem(kv.Key, ch, target, lo, ri, "rite");
                }
                Log.Add(kv.Key + " (" + ch.Name + "): " + items.Count + " ability items, " + rites.Count + " rites, " + (Scenarios.Count - before) + " scenarios");
                            }
            if (evidence != null) { }
        }

        readonly Dictionary<int, bool> usesRage = new Dictionary<int, bool>();
        /// <summary>Champion objects read Rage (a Rage constant on any type under the champion folder: Swordmaster ledger, ...).</summary>
        bool UsesRage(RetailType ch) { bool b; if (usesRage.TryGetValue(ch.Id, out b)) return b; b = Cat.Types.Any(t => t.Path != null && t.Path.StartsWith(ch.Path + "\\", StringComparison.Ordinal) && t.OwnConsts != null && t.OwnConsts.Any(c => c.Name == "Rage" || c.Name == "RageCost" || c.Name == "MaxRage")); usesRage[ch.Id] = b; return b; }

        string Owner(int typeId, string fallback) { string o; return ScriptOwner.TryGetValue(typeId, out o) ? o : fallback; }

        void ForItem(string champ, RetailType ch, KitItem it, RiteLoadout lo, RiteInfo rite, string group)
        {
            var a = it.A; RetailType co; Cat.TryGet(a.CastObject, out co);
            string fam = FamilyOf(co);
            var eff = co != null ? lo.Effective(co) : null;
            var rel = co != null ? Relation(co, eff, fam) : new Rel { SelfOnly = true };
            var geo = co != null ? Geometry(co, eff, fam) : new Geo { Reach = 3 };
            var targets = new List<KeyValuePair<TargetKind, float>>();
            float rt = DummyRadius;
            bool riteRun = rite != null;
            if (rel.SelfOnly)
            {
                targets.Add(new KeyValuePair<TargetKind, float>(TargetKind.Self, fam == "Dash" || fam == "Travel" ? Math.Max(geo.MinReach + 0.5f, Math.Min(geo.Reach * 0.6f, geo.Reach - 0.3f)) : 0));
                if (!riteRun) targets.Add(new KeyValuePair<TargetKind, float>(TargetKind.EnemyNear, fam == "Dash" || fam == "Travel" ? Math.Max(geo.MinReach + 0.5f, Math.Min(geo.Reach * 0.6f, geo.Reach - 0.3f)) : 2f));
                if (rel.Friendly && !riteRun) targets.Add(new KeyValuePair<TargetKind, float>(TargetKind.Ally, 2f));
            }
            else
            {
                if (rel.Hostile || !rel.Friendly)
                {
                    float center = geo.Landing ? Math.Max(geo.MinReach + 0.5f, Math.Min(geo.Reach * 0.5f, geo.Reach - 0.5f)) : Math.Max(rt + 0.3f, geo.Reach * 0.5f);
                    targets.Add(new KeyValuePair<TargetKind, float>(TargetKind.EnemyCenter, center));
                    if (!riteRun)
                    {
                        targets.Add(new KeyValuePair<TargetKind, float>(TargetKind.EnemyEdge, geo.Landing ? center : geo.Reach + geo.LandRadius + rt - 0.15f));
                        targets.Add(new KeyValuePair<TargetKind, float>(TargetKind.EnemyOut, geo.Landing ? center : geo.Reach + geo.LandRadius + rt + 0.8f));
                        if (fam == "Projectile" && HasWallSite && geo.Reach > WallDistance + 2f) targets.Add(new KeyValuePair<TargetKind, float>(TargetKind.EnemyBehindWall, WallDistance + 1.4f));
                    }
                }
                if (rel.Friendly) targets.Add(new KeyValuePair<TargetKind, float>(TargetKind.Ally, geo.Landing ? Math.Max(geo.MinReach + 0.5f, Math.Min(geo.Reach * 0.5f, geo.Reach - 0.5f)) : Math.Max(rt + 0.3f, geo.Reach * 0.5f)));
            }
            var variants = new List<string> { it.Variant };
            if (!riteRun && (a.IsUltimate || it.Ex) && GateCost(lo, a) > 0) variants.Add("energy-short");
            RetailType dummy; Cat.TryGet(DummyType, out dummy);
            // preconditions: Rage (rage champions), target buffs referenced by the cast object without an unconditional application
            int maxRage = 0; { RetailState s; if (ch.TryState("MaxRage", out s)) try { maxRage = (int)s.DefaultFloat; } catch { } }
            if (maxRage > 0 && !UsesRage(ch)) maxRage = 0;
            var preBuffs = new List<RetailType>();
            if (co != null && !riteRun)
            {
                var uncond = new HashSet<int>(Buffs.ApplicationsFor(co).Where(x => x.Applies && x.Unconditional).Select(x => x.BuffType.Id));
                foreach (var c in co.Consts.Values)
                {
                    if (c.ValueType != "GameObjectTypeId" || !c.Owner.IsCharacterPath) continue;
                    var bt = co.TypeRef(c.Name); if (bt == null || !bt.Is(BuffCatalog.BuffTemplateId) || bt.Is("RecastBuff") || DisplacementDef.IsDisplacement(bt) || uncond.Contains(bt.Id)) continue;
                    var bd = Buffs.Get(bt.Id); if (bd == null || !Buffs.IsHostile(bd)) continue;
                    if (!preBuffs.Any(x => x.Id == bt.Id)) preBuffs.Add(bt);
                }
                foreach (var app in Buffs.ApplicationsFor(co).Where(x => x.Condition == ApplyCondition.TargetHasBuff && x.BuffType != null)) if (!preBuffs.Any(x => x.Id == app.BuffType.Id) && Buffs.Get(app.BuffType.Id) != null) preBuffs.Insert(0, app.BuffType);
            }
            foreach (var variant in variants)
                foreach (var tk in targets)
                {
                    if (variant == "energy-short" && tk.Key != targets[0].Key) continue;
                    Make(champ, ch, it, lo, rite, group, co, fam, eff, rel, geo, tk.Key, tk.Value, variant, null, 0);
                }
            if (!riteRun && targets.Count > 0)
            {
                var main = targets.FirstOrDefault(t => t.Key == TargetKind.EnemyCenter || t.Key == TargetKind.EnemyNear);
                if (main.Value > 0 || main.Key == TargetKind.EnemyCenter || main.Key == TargetKind.EnemyNear)
                {
                    if (maxRage > 0 && !ch.Is("ChargedAbility") && (main.Key == TargetKind.EnemyCenter || main.Key == TargetKind.EnemyNear)) Make(champ, ch, it, lo, rite, group, co, fam, eff, rel, geo, main.Key, main.Value, "rage", null, maxRage);
                    foreach (var pb in preBuffs.Take(2)) if (main.Key == TargetKind.EnemyCenter || main.Key == TargetKind.EnemyNear) Make(champ, ch, it, lo, rite, group, co, fam, eff, rel, geo, main.Key, main.Value, "prebuff:" + pb.Name, pb, 0);
                }
            }
        }

        void Make(string champ, RetailType ch, KitItem it, RiteLoadout lo, RiteInfo rite, string group, RetailType co, string fam, EffectiveType eff, Rel rel, Geo geo,
            TargetKind tk, float dist, string variant, RetailType preBuff, int rage)
        {
            var a = it.A;
            var s = new DrillScenario { Champion = champ, ChampionType = ch.Name, ChampionId = ch.Id, Slot = it.Slot, Ex = it.Ex, Variant = variant, AbilityId = a.TypeId, Ability = a.Name,
                Family = fam, CastObjectId = co == null ? 0 : co.Id, CastObject = co == null ? null : co.Name, Target = tk, Distance = dist, Group = group, Rage = rage };
            if (rite != null) { s.RiteId = rite.Type.Id; s.Rite = rite.Type.Name; s.RiteClass = string.Join("+", rite.Classes.Select(x => x.ToString()).OrderBy(x => x)); s.Rites.Add(rite.Type.Id); }
            s.ItemKey = champ + "|" + (rite != null ? rite.Type.Name : a.Name);
            s.KitScripted = co != null && ScriptOwner.ContainsKey(co.Id);
            s.KitOwner = co != null ? Owner(co.Id, null) : null;
            bool wall = tk == TargetKind.EnemyBehindWall;
            s.CasterPos = wall ? WallSite : Site;
            var fwd = new Vector2(1, 0);
            bool landing = geo.Landing;
            // targets
            if (tk == TargetKind.Self) { s.HasEnemy = false; }
            else if (tk == TargetKind.Ally) { s.HasAlly = true; s.AllyPos = s.CasterPos + fwd * dist; }
            else
            {
                s.HasEnemy = true;
                if (landing && tk == TargetKind.EnemyEdge) s.EnemyPos = s.CasterPos + fwd * dist + new Vector2(0, geo.LandRadius + DummyRadius - 0.15f);
                else if (landing && tk == TargetKind.EnemyOut) s.EnemyPos = s.CasterPos + fwd * dist + new Vector2(0, geo.LandRadius + DummyRadius + 1.0f);
                else s.EnemyPos = s.CasterPos + fwd * dist;
            }
            // cursor: landing objects aim at the distance point on the lane (edge/out offset the target, not the cursor)
            Vector2 cursor = s.CasterPos + fwd * Math.Max(0.5f, dist);
            if (tk == TargetKind.Self && (fam == "Buff" || fam == "Channel" || fam == "Generic" || fam == "none")) cursor = s.CasterPos + fwd * 3;
            // preconditions
            double cost = Cost(lo, a), gate = GateCost(lo, a); s.ExpCost = cost;
            s.Charged = it.Charged || it.Variant == "charged";
            if (s.Charged) s.Pre.Add(new DrillPre { Kind = "charged", Who = "caster", Value = 1 });
            else if (ch.Is("ChargedAbility")) s.Pre.Add(new DrillPre { Kind = "charged", Who = "caster", Value = 0 });
            s.CasterEnergy = variant == "energy-short" ? Math.Max(0, gate - 1) : gate;
            if (gate > 0) s.Pre.Add(new DrillPre { Kind = "energy", Who = "caster", Value = s.CasterEnergy });
            if (rage > 0) s.Pre.Add(new DrillPre { Kind = "rage", Who = "caster", Value = rage });
            if (preBuff != null) s.Pre.Add(new DrillPre { Kind = "buff", Who = "enemy", TypeId = preBuff.Id, Name = preBuff.Name, Value = 6 });
            if (tk == TargetKind.Ally && rel.Heal > 0) { s.AllyHealth = 20; s.Pre.Add(new DrillPre { Kind = "health", Who = "ally", Value = 20 }); }
            if (tk == TargetKind.Self && rel.SelfHeal > 0) { s.CasterHealth = -60; s.Pre.Add(new DrillPre { Kind = "health", Who = "caster", Value = -60 }); }   // negative = MaxHealth - 60
            // presses (prefix links / recast source first)
            int t = PressTick; int lastEnd = -1; int idle = int.MaxValue; int prefixRelease = -1;
            var chainList = new List<AbilityDef>(); if (it.Chain != null) chainList.AddRange(it.Chain); else { if (it.Prefix2 != null) chainList.Add(it.Prefix2); if (it.Prefix != null) chainList.Add(it.Prefix); }
            bool recastItem = it.Recast != null && (it.Variant == "recast" || it.Variant == "rite-recast");
            bool prefixOk = true, hitRecastTarget = false; string travelNote = null;
            int recastOpen = -1;
            foreach (var p in chainList)
            {
                int pSlot = recastItem ? (Slot(ch, p) > 0 ? Slot(ch, p) : it.Slot) : it.Slot;
                bool pEx = IsEx(ch, p);
                s.Presses.Add(new DrillPress { Tick = t, Slot = pSlot, Ex = pEx, AimX = 1, AimY = 0, CursorX = cursor.X, CursorY = cursor.Y, Why = "prefix " + p.Name });
                { RetailType pco; if (Cat.TryGet(p.CastObject, out pco) && (co == null || pco.Id != co.Id)) s.PrefixObjects.Add(pco.Name); }
                double pc = GateCost(lo, p); if (pc > 0) { s.CasterEnergy += Cost(lo, p); if (s.CasterEnergy < pc) s.CasterEnergy = pc; }
                int rel0 = t + SendDelayTicks - 1 + Windup(Ct(lo, p), idle);   // the press reaches the server SendDelayTicks after the client sends it
                prefixRelease = rel0;
                int post = PostTicks(Post(lo, p));
                int legal = rel0 + post; if (!p.IgnoreGlobalCooldown && a.IgnoreGlobalCooldown == false) legal = Math.Max(legal, rel0 + (int)Math.Round(30 * p.GlobalCooldown) + 1);
                if (!recastItem && p.Cooldown > 0) legal = Math.Max(legal, rel0 + (int)Math.Ceiling(Math.Round(30 * (Post(lo, p) + SafeF(lo.Effective(p.TypeId), "Cooldown", p.Cooldown)), 6)));   // shared slot cooldown: release + ceil(30*(PostCastTime + Cooldown)) (CastModel.CooldownSumsPostCast)
                if (recastItem) { string tn; int tt = TravelTicks(p, lo, out tn); if (tt > 0 && rel0 + tt > legal) { legal = rel0 + tt; travelNote = tn; } }
                lastEnd = rel0 + post;
                if (recastItem && it.Recast.Trigger == RecastTrigger.Hit) { recastOpen = -2; }
                if (recastItem && it.Recast.Trigger == RecastTrigger.Release) recastOpen = rel0;
                t = Math.Max(legal, t + 1);   // the client sends the next link once it is castable (server time; ClientIntake)
                idle = (t + SendDelayTicks - 1) - lastEnd + 1;
                if (pc > 0 && s.Pre.All(x => x.Kind != "energy")) s.Pre.Add(new DrillPre { Kind = "energy", Who = "caster", Value = s.CasterEnergy });
            }
            if (s.Pre.Any(x => x.Kind == "energy")) s.Pre.First(x => x.Kind == "energy").Value = s.CasterEnergy;
            if (recastItem && it.Recast.Trigger == RecastTrigger.Removal)
            {
                // Removal-triggered anchor projectiles (SpiritGuide, SoulTransfer): open when the projectile ends (hit or range end)
                RetailType pco = null; var src = chainList.LastOrDefault(); if (src != null) Cat.TryGet(src.CastObject, out pco);
                if (pco != null && ProjectileDef.IsProjectileFamily(pco))
                {
                    var ppd = ProjectileDef.For(pco);
                    float sp = (float)SafeF(lo.Effective(pco), "Speed", ppd.Speed);
                    float rdist = s.HasEnemy ? Math.Min(V2.Dist(s.EnemyPos, s.CasterPos), ppd.SyncedRange) : ppd.SyncedRange;
                    int fl = sp > 0 ? (int)Math.Ceiling(rdist / sp * 1000 / MsPerTick) + 2 : 10;
                    t = Math.Max(t, prefixRelease + fl);
                    idle = (t + SendDelayTicks - 1) - lastEnd + 1;
                }
            }
            if (recastItem && it.Recast.Trigger == RecastTrigger.TravelEnd && it.Recast.DynamicEnd)
            {
                // Dynamic-end piercing dash (ElusiveStrikeCharged + QuickStrikeUpgrade): opens at dash end only when it touched an enemy
                RetailType pco = null; var src = chainList.LastOrDefault(); if (src != null) Cat.TryGet(src.CastObject, out pco);
                if (!s.HasEnemy && pco != null && DisplacementDef.IsDisplacement(pco))
                {
                    var dd = DisplacementDef.For(pco);
                    s.HasEnemy = true; s.EnemyPos = s.CasterPos + fwd * Math.Max(1.5f, dd.Range * 0.5f);
                }
            }
            if (recastItem && it.Recast.Trigger == RecastTrigger.Counter)
            {
                // Counter / directional-shield recasts (TimeBenderBuff, Parry+Riposte, Bulwark+ShieldBash, Gust+Puff, ArcaneBarrier+ArcaneBarrage,
                // Sunrise+Daybreak, WujuReform+Return): open only when the buff negates an incoming attack. Trigger with an enemy projectile.
                if (!s.HasEnemy) { s.HasEnemy = true; s.EnemyPos = s.CasterPos + fwd * 15f; }
                s.Pre.Add(new DrillPre { Kind = "counterTrigger", Who = "enemy", Value = prefixRelease + 1 });
                t = Math.Max(t, prefixRelease + 4);
                idle = (t + SendDelayTicks - 1) - lastEnd + 1;
            }
            if (recastItem && it.Recast.Trigger == RecastTrigger.Hit)
            {
                // a Hit-triggered recast opens only when the source object hits someone (kit fixers: Raigon AerialStrike, ShenRao Relocate, Jamila
                // QuickStrikeUpgradeOld, Jumong BlackArrow): Self scenarios get an enemy on the source's path; press after the source's flight
                prefixOk = false;
                RetailType pco = null; var src = chainList.LastOrDefault(); if (src != null) Cat.TryGet(src.CastObject, out pco);
                if (pco != null)
                {
                    string pf = FamilyOf(pco); var pg = Geometry(pco, lo.Effective(pco), pf);
                    float pd = pg.Landing ? Math.Max(pg.MinReach + 0.5f, Math.Min(pg.Reach * 0.5f, pg.Reach - 0.5f)) : Math.Max(DummyRadius + 0.3f, pg.Reach * 0.5f);
                    if (tk == TargetKind.Self) { s.HasEnemy = true; s.EnemyPos = s.CasterPos + fwd * pd; }
                    float ed = s.HasEnemy ? V2.Dist(s.EnemyPos, s.CasterPos) : pd;
                    int fl = 6;
                    if (pf.StartsWith("Projectile")) { var ppd = ProjectileDef.For(pco); float sp = (float)SafeF(lo.Effective(pco), "Speed", ppd.Speed); if (sp > 0) fl = (int)Math.Ceiling(ed / sp * 1000 / MsPerTick) + 3; }
                    else if (pf == "Throw") fl = AgeTicks(ThrowDef.For(pco).DurationFor(Math.Max(0.5f, ed))) + 3;
                    // scripted hand (Thorn EvilClutch: waits PreWaitTime at the cursor, returns at Speed): bound the flight by PreWaitTime + Range/Speed
                    else if (pco.HasConst("PreWaitTime") && pco.HasConst("Speed") && pco.Float("Speed") > 0)
                        fl = (int)Math.Ceiling((pco.Float("PreWaitTime") + Math.Max(ed, pco.Float("Range", ed)) / pco.Float("Speed")) * 1000 / MsPerTick) + 3;
                    hitRecastTarget = s.HasEnemy;
                    t = Math.Max(t, prefixRelease + fl);
                }
                else t += 6;
                idle = (t + SendDelayTicks - 1) - lastEnd + 1;
            }
            int pressTick = t;
            s.Presses.Add(new DrillPress { Tick = pressTick, Slot = it.Slot, Ex = it.Ex, AimX = 1, AimY = 0, CursorX = cursor.X, CursorY = cursor.Y, Why = "cast " + a.Name });
            // ---------------------------------------------------------- expectations
            string castOwner = "Cast";
            bool shortE = variant == "energy-short";
            if (shortE)
            {
                s.Expected.Add(new Expect { Check = "cast.started", Bool = false, Rule = "R10: energy below the cost gates the cast start", Owner = castOwner });
                s.Expected.Add(new Expect { Check = "cast.rejected", Text = "energy", Rule = "R10", Owner = castOwner });
                s.Ticks = pressTick + 20; Finish(s); return;
            }
            s.Expected.Add(new Expect { Check = "cast.started", Bool = true, Rule = (recastItem ? "R11: recast press inside the RecastBuff window" : it.Variant.Contains("chain") ? "R7: linked press inside AbilityResetTime" : "R1")
                + (travelNote != null ? "; pressed after the source travel ends (" + travelNote + ") [evidence: library fixer, recasts are never started during the caster's own travel: 0/202 FrogLeapRecast, 0/238 DisplaceRecast, 0/66 JetPackUTurn, 0/48 LastMinute, 0/52 InstinctRecast, 0/41 DragonPalmRecast, 0/77 QuickStrike]" : "")
                + (hitRecastTarget ? "; Hit-triggered window: enemy placed on the source's path, pressed after its flight (window opening not modelled: unknown) [evidence: newer-kits fixer, recasts needing a prior hit need a target]" : "")
                + (chainList.Count > 2 && !recastItem ? "; all " + chainList.Count + " prefix links pressed [evidence: library fixer, AssassinsCutFourth needs 4 presses]" : ""), Owner = castOwner, Unknown = !prefixOk });
            int release = pressTick + SendDelayTicks - 1 + Windup(Ct(lo, a), idle);
            s.Expected.Add(new Expect { Check = "cast.release", Tick = release, Rule = "R2+gate: ceil(30*CastTime)-c (c=min(2,idle)); CastTime " + Ct(lo, a).ToString("0.###") + (idle >= 100000 ? ", first cast" : ", idle " + idle), Owner = castOwner, Unknown = !prefixOk });
            s.Expected.Add(new Expect { Check = "energy.release", Num = -cost, Tol = 0.01, Rule = "R10: cost on the release tick" + (a.IsUltimate ? " (ultimate 100 when EnergyCost 0)" : ""), Owner = castOwner, Unknown = !prefixOk });
            int post0 = PostTicks(Post(lo, a));
            if (co == null) { s.Expected.Add(new Expect { Check = "spawn.castObject", Unknown = true, Rule = "ability without CastObject" }); s.Ticks = release + post0 + 20; Finish(s); return; }
            string famOwner = FamOwner(fam);
            string objOwner = Owner(co.Id, famOwner);
            if (fam != "RecastBuff") s.Expected.Add(new Expect { Check = "spawn.castObject", Tick = release, Text = co.Name, Rule = "CastObject spawns on the release tick", Owner = co.Is(BuffCatalog.BuffTemplateId) ? Owner(co.Id, "Effects/Sim routing") : Owner(co.Id, "Sim routing (" + fam + ")"), Unknown = !prefixOk || fam == "Generic" });
            // ---- hit model
            bool hitExpected; int? hitTick = null; int hitTol = 0; int? removeTick = null; string removeRule = null; bool hitKnown = true; string hitRule;
            Vector2 tpos = tk == TargetKind.Ally ? s.AllyPos : s.EnemyPos;
            float D = V2.Dist(tpos, s.CasterPos);
            float rt = DummyRadius;
            switch (fam)
            {
                case "Projectile": case "Projectile:Bouncing":
                    {
                        var pd = ProjectileDef.For(co);
                        float offY = pd.SpawnOffset.Y; float travelLen = (float)eff.Derived("Range", -offY);
                        float speed = (float)SafeF(eff, "Speed", pd.Speed); float rp = StateF(co, "Radius", 0.3f);
                        double dur = speed > 0 ? travelLen / speed : 1;
                        var curve = Curve(co);
                        // first tick k > spawn with travel(age_k) >= D - offY - (rp + rt)  (target on the aim line, pose static)
                        double need = D - offY - (rp + rt);
                        int endK = release + Math.Max(1, (int)Math.Ceiling((dur * 1000 - 1e-6) / MsPerTick));
                        int k = release + 1; int contact = -1;
                        for (; k <= endK; k++)
                        {
                            double age = (k - release) * MsPerTick / 1000.0; double u = Math.Min(1, age / dur);
                            double trav = travelLen * (curve != null ? curve.Evaluate(u) : u);
                            if (trav >= need - 1e-4) { contact = k; break; }
                        }
                        bool blockedByWall = false; string wallNote = "";
                        if (wall)
                        {
                            // contacts resolve before walls within one tick (library fixer, retail SoulBolt): the target behind the wall is hit when the
                            // tick whose swept segment first reaches the wall also reaches the target contact; blocked only when the wall tick ends short
                            MapHit wh; float mr = StateF(co, "MapCollisionRadius", 0.1f); int fl = (int)StateF(co, "CollisionFlags", 71); var st = s.CasterPos + new Vector2(offY, 0);
                            if (Map.Sweep(st, s.EnemyPos, mr, fl, out wh) && wh.Point.X - mr - st.X < need + 0.01f)
                            {
                                double wallStop = wh.Point.X - mr - st.X; int wallK = -1;   // CollisionPoint is on the wall surface (projectile.md: wall point = centre + dir*d - normal*MapCollisionRadius)
                                // the wall tick is the first tick whose swept segment the retail MovingCircleInCollision reports (the same call the
                                // Projectile component makes); the analytic stop (wall point - MapCollisionRadius) is up to ~1 cm early: Lucie ToxicBolt
                                // at the wall site reaches 3.400 m vs stop 3.392 on t19 and retail reports no contact until t20 (map probe)
                                double prevTrav = 0;
                                for (int q = release + 1; q <= endK; q++)
                                {
                                    double age = (q - release) * MsPerTick / 1000.0; double u = Math.Min(1, age / dur); double trav = travelLen * (curve != null ? curve.Evaluate(u) : u);
                                    MapHit sh; if (trav >= wallStop - 0.05 && Map.Sweep(st + new Vector2((float)prevTrav, 0), st + new Vector2((float)trav, 0), mr, fl, out sh)) { wallK = q; break; }
                                    prevTrav = trav;
                                }
                                if (wallK < 0) for (int q = release + 1; q <= endK; q++) { double age = (q - release) * MsPerTick / 1000.0; double u = Math.Min(1, age / dur); double trav = travelLen * (curve != null ? curve.Evaluate(u) : u); if (trav >= wallStop - 1e-4) { wallK = q; break; } }
                                blockedByWall = !(contact >= 0 && wallK >= 0 && contact <= wallK);
                                wallNote = ", wall at +" + (wh.Point.X - s.CasterPos.X).ToString("0.00") + " reached on t" + wallK + (blockedByWall ? " before the contact tick: blocked" : ", same tick as the contact: contacts resolve before walls [evidence: library fixer, retail SoulBolt]") + " (CollisionFlags " + fl + ", MapCollisionRadius " + mr + ")";
                            }
                            else wallNote = ", passes the wall (CollisionFlags " + fl + ")";
                        }
                        bool targetEnemy = tk != TargetKind.Ally;
                        bool ally = tk == TargetKind.Ally;
                        bool canHitAlly = ally && pd.PriorityCollision;
                        hitExpected = contact >= 0 && !blockedByWall && (targetEnemy || canHitAlly);
                        if (ally && !pd.PriorityCollision) { hitExpected = false; }
                        hitTick = hitExpected ? contact : (int?)null; hitTol = 1;
                        removeTick = hitExpected && !pd.Piercing ? contact : blockedByWall ? (int?)null : endK; removeRule = hitExpected && !pd.Piercing ? "projectile.md s5: removed on the contact tick" : blockedByWall ? null : "projectile.md s4: first tick with age >= Range/Speed";
                        if (fam == "Projectile:Bouncing") { hitKnown = tk == TargetKind.EnemyCenter; removeTick = null; }
                        hitRule = "projectile.md s3-s5: travel " + travelLen.ToString("0.00") + " m at " + speed.ToString("0.##") + " m/s, contact radius " + (rp + rt).ToString("0.00") + (curve != null ? ", PositionCurve" : "") + wallNote;
                        if (pd.Piercing) removeTick = endK;
                        break;
                    }
                case "Melee":
                    {
                        var md = MeleeDef.For(co);
                        float R = geo.Reach;
                        bool enemy = tk != TargetKind.Ally;
                        hitExpected = D <= R + rt + 1e-3 && (enemy ? md.CollideWithEnemies : md.CollideWithAllies);
                        if (Math.Abs(D - (R + rt)) < 0.3f) hitTol = 0;
                        hitTick = hitExpected ? release : (int?)null;
                        removeTick = release + AgeTicks(SafeF(eff, "MeleeLifeTime", md.LifeTime) <= 0 ? 0.001 : SafeF(eff, "MeleeLifeTime", md.LifeTime)); removeRule = "melee-throw-area M9: first k > S with age >= MeleeLifeTime";
                        hitRule = "melee: distance " + D.ToString("0.00") + " vs " + (md.UseLineCollision ? "Range " : "Radius ") + R.ToString("0.00") + " + target radius " + rt.ToString("0.00") + (md.UseLineCollision ? " (line)" : ", cone " + md.AngleDeg + " deg");
                        hitKnown = !md.UseLineCollision || tk == TargetKind.EnemyCenter;
                        break;
                    }
                case "PBAoE":
                    {
                        var pd = PBAoEDef.For(co); float R = geo.Reach;
                        hitExpected = D <= R + rt + 1e-3 && (tk != TargetKind.Ally || rel.Friendly);
                        hitTick = hitExpected ? release + (pd.ImpactDelay > 0 ? AgeTicks(pd.ImpactDelay) : 0) : (int?)null; hitTol = 1;
                        hitRule = "PBAoE: distance " + D.ToString("0.00") + " vs Radius " + R.ToString("0.00") + " + target radius; impact after ImpactDelay " + pd.ImpactDelay;
                        break;
                    }
                case "Throw": case "AOEProjectile": case "Area":
                    {
                        float lateral = Math.Abs(tpos.Y - s.CasterPos.Y);
                        hitExpected = lateral <= geo.LandRadius + rt + 1e-3 && (tk != TargetKind.Ally || rel.Friendly);
                        if (fam == "Throw") { var td = ThrowDef.For(co); double tdur = td.DurationFor(Math.Max(0.5f, D)); hitTick = hitExpected ? release + AgeTicks(tdur) : (int?)null; hitTol = 1; removeTick = release + AgeTicks(tdur); removeRule = "throw lands after its synced Duration (TimeUntilHit)"; }
                        else { hitTick = null; hitTol = 0; }
                        hitRule = fam + ": landing at the cursor, target " + lateral.ToString("0.00") + " m off the landing point vs Radius " + geo.LandRadius.ToString("0.00") + " + target radius";
                        if (fam == "Area" && geo.Note != null) hitKnown = false;
                        break;
                    }
                case "Buff": case "Channel":
                    {
                        hitExpected = false; hitKnown = false; hitRule = "self buff / channel: pulses and auras are object specific";
                        var bd = Buffs.Get(co.Id);
                        double dur = bd != null ? SafeF(lo.Effective(co), "Duration", bd.Duration) : 0;
                        if (fam == "Channel")
                        {
                            bool afterTicks = co.Is("Ticks") && co.Bool("DestroyAfterTicks");
                            double cd = SafeF(lo.Effective(co), "Duration", co.Float("Duration", 1));
                            removeTick = release + Math.Max(1, AgeTicks(cd - 0.0005) - (afterTicks ? 1 : 0)); removeRule = "R11 on the world clock (README): channel buff ends at world age >= Duration " + cd + (afterTicks ? ", one tick earlier with DestroyAfterTicks" : "") + " (R11 tick form round(30*D)" + (afterTicks ? "-1" : "") + " assumes 33.3 ms ticks)";
                        }
                        else if (bd != null && bd.DestroyAfterDuration && dur > 0) { bool at = co.Is("Ticks") && co.Bool("DestroyAfterTicks"); removeTick = release + Math.Max(1, AgeTicks(dur - 0.0005) - (at ? 1 : 0)); removeRule = "buff removed on the first tick with world age >= Duration " + dur.ToString("0.###") + (at ? ", one tick earlier with DestroyAfterTicks (last Ticks event)" : ""); }
                        if (bd != null && dur > 0) s.Expected.Add(new Expect { Check = "duration:" + co.Name, Seat = "caster", Num = dur, Tol = 0.011, Rule = "cast-object buff Duration through the loadout", Owner = Owner(co.Id, "Effects") });
                        break;
                    }
                case "Dash": case "Travel":
                    {
                        hitExpected = false; hitKnown = false; hitRule = "displacement contact effects are object specific";
                        var dd = DisplacementDef.For(co);
                        if (tk == TargetKind.Self)
                        {
                            float want; string wr;
                            if (fam == "Dash") { if (dd.UseMinRange) { want = Math.Max(dd.DashMinRange, Math.Min(dist, dd.Range)); wr = "movement.md s4.1: UseMinRange: clamp(cursor, DashMinRange, Range)"; } else { want = dd.Range; wr = "movement.md s4.1: fixed distance = Range " + dd.Range; } }
                            else { want = dd.MaxRange <= 0 ? 0 : Math.Max(dd.MinRange, Math.Min(dist, dd.MaxRange)); wr = "movement.md s5.1: clamp(cursor, MinRange, MaxRange)"; }
                            s.Expected.Add(new Expect { Check = "caster.displacement", Num = want, Tol = 0.35, Rule = wr + (hitRecastTarget ? "; Hit-triggered recast: the end point depends on the source hit (unknown)" : ""), Owner = Owner(co.Id, "Movement"), Unknown = dd.Rule != null || (recastItem && it.Recast.Trigger == RecastTrigger.Hit) });
                        }
                        break;
                    }
                default:
                    hitExpected = false; hitKnown = false; hitRule = "generic object: no component rule"; break;
            }
            if (!prefixOk) hitKnown = false;
            string tseat = tk == TargetKind.Ally ? "ally" : tk == TargetKind.Self ? "caster" : "enemy";
            bool damaging = tk != TargetKind.Ally && tk != TargetKind.Self;
            bool stateDependent = rage > 0 || preBuff != null;
            if (tk != TargetKind.Self)
            {
                s.Expected.Add(new Expect { Check = "hit", Seat = tseat, Bool = hitExpected, Unknown = !hitKnown || rel.NoVocab, Rule = hitRule, Owner = Owner(co.Id, famOwner) });
                if (hitKnown && !rel.NoVocab && hitExpected && hitTick.HasValue) s.Expected.Add(new Expect { Check = "hit.tick", Seat = tseat, Tick = hitTick, TickTol = hitTol, Rule = hitRule, Owner = Owner(co.Id, famOwner) });
                string dmgSrc; var dl = co.HasConst("DamageList") ? co.FloatList("DamageList") : null;
                int dIdx = chainList.Count(p => { RetailType q; return p.CastObject == co.Id || (dl != null && Cat.TryGet(p.CastObject, out q) && q.HasConst("DamageList") && q.FloatList("DamageList").SequenceEqual(dl)); }); double dmg0 = DamageOf(co, eff, dIdx, out dmgSrc);
                double dmg = damaging ? dmg0 : 0, heal = !damaging ? rel.Heal : 0, sh = !damaging ? rel.Shield : 0;
                bool amountsKnown = hitKnown && !stateDependent && fam != "Area" && fam != "Generic";
                if (damaging) s.Expected.Add(new Expect { Check = "damage", Seat = tseat, Num = hitExpected ? dmg : 0, Tol = 0.51, Unknown = !(hitKnown && (!hitExpected || amountsKnown)), Rule = dmgSrc + " constant of " + co.Name + (rite != null && eff.IsModified("Damage") ? " (rite-modified)" : "") + "; direct hit only" + (dmgSrc != "Damage" ? " [evidence: kit fixer, ImpactDamage/DamageList/MinDamage]" : ""), Owner = Owner(co.Id, eff.IsModified("Damage") ? "Rites" : "Vitals/Sim hit routing") });
                if (!damaging && heal > 0) s.Expected.Add(new Expect { Check = "heal", Seat = tseat, Num = hitExpected ? heal : 0, Tol = 0.51, Unknown = !(hitKnown && (!hitExpected || amountsKnown)), Rule = "Healing constant of " + co.Name, Owner = Owner(co.Id, eff.IsModified("Healing") ? "Rites" : "Vitals/Sim hit routing") });
                if (!damaging && sh > 0) s.Expected.Add(new Expect { Check = "shield", Seat = tseat, Num = hitExpected ? sh : 0, Tol = 0.51, Unknown = !(hitKnown && (!hitExpected || amountsKnown)), Rule = "ShieldAmount constant of " + co.Name, Owner = Owner(co.Id, "Vitals/Sim hit routing") });
                double gain = hitExpected && (damaging || rel.Heal > 0) ? rel.Gain : 0;
                double final = Math.Max(0, Math.Min(100, s.CasterEnergy - cost + gain));
                s.Expected.Add(new Expect { Check = "energy.final", Seat = "caster", Num = final, Tol = 0.51, Unknown = s.PrefixObjects.Count > 0 || chainList.Count > 0 && s.HasEnemy || !(hitKnown && (!hitExpected || amountsKnown)) || fam == "Area", Rule = "start " + s.CasterEnergy + " - cost " + cost + " + EnergyGain " + gain + " (R10)", Owner = Owner(co.Id, "Vitals/Cast") });
                // knockback
                double kr = co.HasConst("KnockbackRange") ? SafeF(eff, "KnockbackRange", 0) : co.HasConst("KnockbackDistance") ? SafeF(eff, "KnockbackDistance", 0) : 0;
                double kd = co.HasConst("KnockbackDuration") ? SafeF(eff, "KnockbackDuration", 0) : 0;
                bool kb = (co.HasConst("KnockbackType") || kr > 0) && damaging;
                if (kb && co.HasConst("UseKnockback") && !co.Bool("UseKnockback"))
                {
                    s.Expected.Add(new Expect { Check = "knockback", Seat = tseat, Bool = false, Unknown = !hitKnown, Rule = "UseKnockback False on " + co.Name + ": the knockback constants are used only by a scripted branch [evidence: kit fixer, Thorn RootClaw pulls only on grip]", Owner = Owner(co.Id, "Movement") });
                    kb = false;
                }
                if (kb)
                {
                    s.Expected.Add(new Expect { Check = "knockback", Seat = tseat, Bool = hitExpected, Unknown = !hitKnown || stateDependent || kr <= 0, Rule = (kr > 0 ? "KnockbackRange " + kr + " on " : "KnockbackType only (no range constant: conditional or scripted) on ") + co.Name, Owner = Owner(co.Id, "Movement") });
                    if (hitExpected && kr > 0) s.Expected.Add(new Expect { Check = "knockback.distance", Seat = tseat, Num = kr, Tol = 0.35, Unknown = !hitKnown || stateDependent, Rule = "movement.md s6: displacement = KnockbackRange " + kr + " over KnockbackDuration " + kd, Owner = Owner(co.Id, "Movement") });
                }
            }
            // buffs from the application table
            var buffsExpected = new HashSet<string>();
            foreach (var app in Buffs.ApplicationsFor(co))
            {
                if (!app.Applies || app.IsKnockback || app.BuffType == null) continue;
                if (app.BuffType.Is("RecastBuff") || DisplacementDef.IsDisplacement(app.BuffType)) continue;
                if (app.Trigger == ApplyTrigger.OnCast || app.Trigger == ApplyTrigger.OnTargetCast || app.Trigger == ApplyTrigger.OnExpire || app.Trigger == ApplyTrigger.OnThreshold) continue;
                bool conditional = !(app.Unconditional || app.Condition == ApplyCondition.TargetHasBuff);
                if (app.Condition == ApplyCondition.TargetHasBuff && (preBuff == null || preBuff.Id != app.BuffType.Id)) continue;
                string seat; bool expectPresent;
                if (app.Recipient == Recipient.Owner) { seat = "caster"; expectPresent = hitExpected || app.Trigger == ApplyTrigger.OnSpawn; }
                else if (app.Recipient == Recipient.HitTarget || app.Recipient == Recipient.AreaEnemies || app.Recipient == Recipient.CarrierTarget) { if (!damaging) continue; seat = "enemy"; expectPresent = hitExpected; }
                else if (app.Recipient == Recipient.HitAlly || app.Recipient == Recipient.AreaAllies || app.Recipient == Recipient.HitAllyAndOwner) { if (tk != TargetKind.Ally) continue; seat = "ally"; expectPresent = hitExpected; }
                else continue;
                string key = seat + ":" + app.BuffType.Name; if (!buffsExpected.Add(key)) continue;
                var bd = Buffs.Get(app.BuffType.Id); if (bd == null) continue;
                double dur; string src;
                if (app.DurationFrom == DurationFrom.SourceConst && app.DurationConst != null) { dur = SafeF(eff, app.DurationConst, app.Duration); src = co.Name + "." + app.DurationConst; }
                else if (app.DurationFrom == DurationFrom.BuffDuration) { dur = SafeF(lo.Effective(app.BuffType), "Duration", bd.Duration); src = app.BuffType.Name + ".Duration"; }
                else { dur = Buffs.ResolveDuration(app, null, out src); }
                bool known = hitKnown && !conditional && !(stateDependent && seat != "enemy") && fam != "Area" && fam != "Generic";
                if (app.ConstName != null && app.ConstName.IndexOf("Consume", StringComparison.Ordinal) >= 0)
                {
                    // *Consume constants name a buff the object removes from the target, not one it applies [evidence: kit fixer, Oldur BuffTypeConsume; newer-kits fixer, Jumong SeekersMarkBuff only from GuidedArrow 14/14 and RainOfArrows 121/123]
                    s.Expected.Add(new Expect { Check = "buff:" + app.BuffType.Name, Seat = seat, Bool = false, Unknown = !hitKnown, Rule = app + " [consumed, not applied: kit fixer / newer-kits fixer]", Owner = Owner(app.BuffType.Id, Owner(co.Id, "Effects")) });
                    continue;
                }
                string bOwner = Owner(app.BuffType.Id, Owner(co.Id, "Effects"));
                s.Expected.Add(new Expect { Check = "buff:" + app.BuffType.Name, Seat = seat, Bool = expectPresent, Unknown = !known, Rule = app.ToString(), Owner = bOwner });
                if (expectPresent && dur > 0) s.Expected.Add(new Expect { Check = "duration:" + app.BuffType.Name, Seat = seat, Num = dur, Tol = 0.011, Unknown = !known, Rule = "duration from " + src + (eff.IsModified(app.DurationConst ?? "-") ? " (rite-modified)" : ""), Owner = bOwner });
            }
            if (removeTick.HasValue) s.Expected.Add(new Expect { Check = "remove:" + co.Name, Tick = removeTick, TickTol = fam == "Throw" ? 1 : fam.StartsWith("Projectile") ? 1 : 0, Rule = removeRule, Owner = Owner(co.Id, famOwner), Unknown = !prefixOk || wall || (fam.StartsWith("Projectile") && !hitKnown) });
            if (rite != null && rite.Effects.Any(e => e.Class == RiteClass.Trigger))
                foreach (var tr in rite.Effects.Where(e => e.Class == RiteClass.Trigger && e.Target != null).Take(3))
                    s.Expected.Add(new Expect { Check = "rite.trigger:" + tr.Target.Name, Unknown = true, Rule = "rite trigger " + rite.Type.Name + "." + (tr.Source == null ? "?" : tr.Source.Name) + ": when it fires is decided by the hooked object (battlerites.md s2)", Owner = "Rites/" + (s.KitOwner ?? "kit") });
            int dIdxAll = chainList.Count(p => p.CastObject == co.Id);
            foreach (var e in s.Expected) if (e.Rule != null && (e.Rule.Contains("[evidence:") || e.Rule.Contains("[consumed")))
                s.Corrections.Add(e.Check + (e.Seat != null ? "@" + e.Seat : "") + ": " + (e.Unknown ? "unknown" : e.Show()) + " " + e.Rule.Substring(e.Rule.IndexOf("[evidence:") >= 0 ? e.Rule.IndexOf("[evidence:") : e.Rule.IndexOf("[consumed")));
            Correct(s, co, eff, rite, geo.Reach, D, release, dIdxAll);
            int last = Math.Max(release + post0, s.Expected.Where(e => e.Tick.HasValue).Select(e => e.Tick.Value + e.TickTol).DefaultIfEmpty(0).Max());
            double maxDur = s.Expected.Where(e => e.Check.StartsWith("duration:") && e.Num.HasValue).Select(e => e.Num.Value).DefaultIfEmpty(0).Max();
            // the duration check measures the buff's removal, so observe until a buff applied at the latest expected hit has ended
            int lastHit = s.Expected.Where(e => (e.Check == "hit.tick" || e.Check.StartsWith("remove:")) && e.Tick.HasValue).Select(e => e.Tick.Value + e.TickTol).DefaultIfEmpty(release).Max();
            last = Math.Max(last, Math.Max(release, lastHit) + AgeTicks(Math.Min(maxDur, 7)) + 2);
            s.Ticks = Math.Min(300, Math.Max(Math.Max(last + 12, release + 45), s.MinTicks));
            Finish(s);
        }

        // ------------------------------------------------------------------ replay-measured corrections
        // Expectations proven wrong by replays (kit gate "measured rules"/"findings" and the fixers' replay lists) override the constants-only
        // derivation. Each correction names its evidence; numbers still come from retail data (constants of the object or the rite), never the sim.
        const string LF = "library fixer (replays)", KF = "kit fixer, first 11 kits (replays)", NF = "newer-kits fixer (replays)";
        public readonly List<string> CorrectionLog = new List<string>();

        List<Expect> Match(DrillScenario s, string check, string seat)
        {
            return s.Expected.Where(e => (check.EndsWith("*") ? e.Check.StartsWith(check.TrimEnd('*'), StringComparison.Ordinal) : e.Check == check) && (seat == null || e.Seat == seat)).ToList();
        }
        void Set(DrillScenario s, string check, string seat, Action<Expect> f, string ev)
        {
            foreach (var e in Match(s, check, seat))
            {
                string b = (e.Unknown ? "unknown " : "") + e.Show(); bool u = e.Unknown; double? num = e.Num; bool? bo = e.Bool;
                f(e);
                if (u == e.Unknown && num == e.Num && bo == e.Bool) continue;
                s.Corrections.Add(e.Check + (e.Seat != null ? "@" + e.Seat : "") + ": " + b + " -> " + (e.Unknown ? "unknown" : e.Show()) + " [" + ev + "]");
                e.Rule = (e.Rule ?? "") + " [corrected: " + ev + "]";
            }
        }
        void Drop(DrillScenario s, string check, string seat, string ev)
        {
            foreach (var e in Match(s, check, seat)) { s.Corrections.Add(e.Check + (e.Seat != null ? "@" + e.Seat : "") + ": " + e.Show() + " -> dropped [" + ev + "]"); s.Expected.Remove(e); }
        }
        void EnergyFinal(DrillScenario s, double gain, string ev)
        {
            Set(s, "energy.final", null, e => { if (!e.Unknown) e.Num = Math.Max(0, Math.Min(100, s.CasterEnergy - s.ExpCost + gain)); }, ev);
        }
        /// <summary>Hit outcome on a seat with its consequences (amounts, knockback, buffs on that seat, energy).</summary>
        void SetHit(DrillScenario s, string seat, bool hit, string ev)
        {
            var h = Match(s, "hit", seat).FirstOrDefault(); if (h != null && h.Bool == hit && !h.Unknown) return;
            Set(s, "hit", seat, e => { e.Bool = hit; e.Unknown = false; }, ev);
            if (!hit)
            {
                Drop(s, "hit.tick", seat, ev); Drop(s, "knockback.distance", seat, ev); Drop(s, "duration:*", seat, ev);
                foreach (var c in new[] { "damage", "heal", "shield" }) Set(s, c, seat, e => { e.Num = 0; e.Unknown = false; }, ev);
                Set(s, "knockback", seat, e => { e.Bool = false; e.Unknown = false; }, ev);
                Set(s, "buff:*", seat, e => e.Bool = false, ev);
                EnergyFinal(s, 0, ev);
            }
            else
            {
                Drop(s, "hit.tick", seat, ev);
                foreach (var c in new[] { "damage", "knockback", "knockback.distance", "buff:*", "duration:*", "energy.final" }) Set(s, c, c == "energy.final" ? null : seat, e => e.Unknown = true, ev);
            }
        }
        void SetBuff(DrillScenario s, string name, string seat, bool present, string ev)
        {
            Set(s, "buff:" + name, seat, e => e.Bool = present, ev);
            if (!present) Drop(s, "duration:" + name, seat, ev);
        }
        void SetNum(DrillScenario s, string check, string seat, double v, string ev) { if (double.IsNaN(v)) return; Set(s, check, seat, e => { if (!e.Unknown) e.Num = v; }, ev); }
        static double RiteF(RiteInfo r, string n) { return r != null && r.Type.HasConst(n) ? r.Type.Float(n) : double.NaN; }
        static double BaseF(RetailType co, string n) { try { return co.Float(n, 0); } catch { return 0; } }

        void Correct(DrillScenario s, RetailType co, EffectiveType eff, RiteInfo rite, float reach, float D, int release, int dIdx)
        {
            if (co == null) return;
            string c = s.Champion, n = co.Name, ab = s.Ability ?? "", rn = rite != null ? rite.Type.Name : null;
            bool enemy = s.HasEnemy && s.Target != TargetKind.Self && s.Target != TargetKind.Ally, ally = s.Target == TargetKind.Ally;
            string pre = s.Pre.Where(p => p.Kind == "buff").Select(p => p.Name).FirstOrDefault();
            // rig validity (map probe, not a game rule): the behind-wall dummy pose (wall site -14,5 + 5.09 m) overlaps a flags-1 edge 0.46 m away
            // with its MapCollisionRadius 0.6, so any knockback starts with a map push-out (GrandConjuration 1.275 m for KnockbackRange 0.6,
            // BoomBloom 1.18 for 1.0); the displacement length is not a property of the ability there
            if (s.Target == TargetKind.EnemyBehindWall) { MapHit mh; var ep = s.EnemyPos; if (Map.Sweep(ep, ep + new Vector2(0.01f, 0), 0.6f, 0xFF, out mh)) Set(s, "knockback.distance", "enemy", e => e.Unknown = true, "rig: behind-wall dummy pose overlaps map geometry (MapCollisionRadius 0.6), knockback starts with a push-out"); }
            // a rite MinDamage constant adds to the charge lerp floor (Destiny kit gate: ChargedBolt 9 with Power Attachment)
            string dsrc; double d0 = DamageOf(co, eff, dIdx, out dsrc);
            if (enemy && dsrc.StartsWith("MinDamage") && !double.IsNaN(RiteF(rite, "MinDamage")) && !eff.IsModified("MinDamage"))
                Set(s, "damage", "enemy", e => { if (!e.Unknown && e.Num > 0) e.Num = d0 + RiteF(rite, "MinDamage"); }, "Destiny kit gate: rite MinDamage adds to lerp(MinDamage, MaxDamage, 0) (ChargedBolt 9 with Power Attachment)");
            switch (c)
            {
                case "Alysia":
                    if (pre == "Frozen" && enemy) SetBuff(s, "FrostDebuff", "enemy", false, KF + "; Alysia kit gate (v410, synced FrostFactor of 87 meters): Frozen blocks chill while live, a hit adds no Frost and spawns no meter");
                    if (ab.StartsWith("Splinter") && pre == null) SetBuff(s, "FrostDebuff", "enemy", false, KF + "; Alysia kit gate: Frost Bolt adds Frost only to an already chilled target");
                    if (ab.StartsWith("Splinter") && pre == null && rite != null && !double.IsNaN(RiteF(rite, "BonusDamage")) && enemy) SetNum(s, "damage", "enemy", BaseF(co, "Damage"), "Alysia kit gate: Frost Bolt bonus damage only on an already chilled target");
                    break;
                case "Ashka":
                    if (rn == "InfernoUpgrade" && enemy) SetNum(s, "damage", "enemy", BaseF(co, "Damage") + RiteF(rite, "InfernoDamage"), KF + ": rite constant InfernoDamage read by the script");
                    break;
                case "Bakko":
                    if (ab.StartsWith("WarAxe")) { SetBuff(s, "RampageBuff", "caster", false, NF + ": RampageBuff only from WarShout + Rampage"); SetBuff(s, "AdrenalineRushBuff", "caster", false, NF + ": WarAxe consumes AdrenalineRushBuff (79/79), does not apply it"); }
                    if (co.Bool("IgnoreEnemies") && enemy) SetHit(s, "enemy", false, NF + ": WarShout IgnoreEnemies True (data)");
                    break;
                case "Blossom":
                    if (ab == "ThwackAbility" && !s.Charged && enemy)
                    {
                        Set(s, "knockback", "enemy", e => { e.Bool = false; e.Unknown = false; }, KF + ": light Thwack no knockback/slow"); Drop(s, "knockback.distance", "enemy", KF);
                        foreach (var e in Match(s, "buff:*", "enemy").Where(x => x.Check.Contains("Slow"))) SetBuff(s, e.Check.Substring(5), "enemy", false, KF + ": light Thwack no knockback/slow");
                    }
                    if (ab == "BoomBloomAbility" && s.Target == TargetKind.EnemyOut)
                        SetHit(s, "enemy", true, NF + ": range-end BoomBloom detonation (Radius 2.65) hits the EnemyOut target");
                    break;
                case "Croak":
                    if (ab.StartsWith("BladeStrikeCharged")) SetBuff(s, "NewCamouflage", "caster", false, NF + ": NewCamouflage is a reference, not applied on hit");
                    if (ab.StartsWith("BladeStrikeCharged") && enemy && s.Pre.All(p => p.Name != "NewCamouflage"))
                        SetBuff(s, "Stun", "enemy", false, NF + " / Croak kit gate: Stun (BuffType, StunDuration) only when NewCamouflage is live at the release, 55/55 v409 Stun spawns; the drill caster is not stealthed (BladeStrikeCharged state HasStealth)");
                    if (ab.StartsWith("ToxinMuck") && ally) SetHit(s, "ally", false, NF + ": ToxinMuck heals Croak per enemy hit, never allies");
                    break;
                case "Destiny":
                    if (n == "MegaSphereProjectile" && enemy)
                    {
                        double er = BaseF(co, "ExplosionRadius"); bool h = Math.Abs(D - reach) <= er + DummyRadius;
                        string ev = KF + " / Destiny kit gate: MegaSphere never hits in flight, explodes at its range end (ExplosionRadius " + er + "); " + NF + ": range-end explosion hits the EnemyOut target";
                        SetHit(s, "enemy", h, ev); Drop(s, "remove:" + n, null, ev);
                        if (h)
                        {
                            Set(s, "damage", "enemy", e => { e.Unknown = s.Rite != null; e.Num = BaseF(co, "Damage"); }, ev);
                            Set(s, "knockback", "enemy", e => { e.Bool = true; e.Unknown = false; }, ev);
                            Set(s, "knockback.distance", "enemy", e => { e.Num = 1.5; e.Unknown = s.Rite != null; }, "Destiny kit gate: explosion knockback 1.5 m measured twice (no constant)");
                        }
                        var mp = ProjectileDef.For(co); float msp = (float)SafeF(eff, "Speed", mp.Speed); if (msp > 0) s.MinTicks = release + (int)Math.Ceiling(reach / msp * 1000 / MsPerTick) + 15;   // observe through the range-end explosion
                    }
                    break;
                case "Freya":
                    if (rn == "ThunderBoltUpgrade" && enemy && pre == null) SetNum(s, "damage", "enemy", BaseF(co, "Damage"), KF + ": ThunderBolt BonusDamage only vs Static");
                    // data-only (no v410/v409 Freya evidence for these rites): decided from retail constants, the kit owns the rule
                    if (rn == "DischargeUpgrade" && enemy && pre == null && !co.Bool("IsFinalComboStrike")) SetNum(s, "damage", "enemy", BaseF(co, "Damage"), "data-only: DischargeUpgrade BonusDamage is read on the IsFinalComboStrike link (BashComboThird) vs a Static target (BashCombo StaticBuff/HadStaticBuff), like the replay-measured ThunderBolt BonusDamage vs Static");
                    if (rn == "SurgeUpgrade" && enemy && !double.IsNaN(RiteF(rite, "SurgeEnergyReturn"))) EnergyFinal(s, RiteF(rite, "SurgeEnergyReturn"), "data-only: SurgeUpgrade.SurgeEnergyReturn 25 refunded when Charged Strike hits (its 25 EnergyCost)");
                    break;
                case "Iva":
                    if (ab.StartsWith("RocketLauncher"))
                    {
                        if (pre != "OilDebuff") SetBuff(s, "BurningOilDebuff", "enemy", false, NF + ": BurningOil only ignites oiled targets");
                        if (s.Target == TargetKind.EnemyOut) SetHit(s, "enemy", true, NF + ": range-end explosion hits the EnemyOut target");
                    }
                    break;
                case "Jade":
                    if (ab.StartsWith("Snipe") && enemy && rn == "SurpriseShotUpgrade")
                        Set(s, "duration:Stun", "enemy", e => e.Num += RiteF(rite, "BaseBonusDuration"), NF + ": SurpriseShot adds BaseBonusDuration (0.3 s) to Snipe's base StunDuration (0.5 s)");
                    if (rn == "DeadlyFocusUpgrade" && enemy && !double.IsNaN(RiteF(rite, "DeadlyFocusBonusDamage"))) Set(s, "damage", "enemy", e => { if (!e.Unknown && e.Num > 0) e.Num = BaseF(co, "Damage") + RiteF(rite, "DeadlyFocusBonusDamage"); }, NF + ": rite constant DeadlyFocusBonusDamage");
                    break;
                case "Jamila":
                    if (rn == "GoingForTheThroatUpgrade" && enemy) { SetNum(s, "damage", "enemy", BaseF(co, "Damage"), NF + ": GoingForTheThroat adds stun time, not damage"); Set(s, "duration:Stun", "enemy", e => e.Num += RiteF(rite, "BonusDuration"), NF + ": GoingForTheThroat adds BonusDuration to the stun"); }
                    if (rn == "BurdeningWoundsUpgrade" && enemy) Set(s, "duration:Slow", "enemy", e => e.Num += RiteF(rite, "BonusDuration"), NF + ": rite constant BurdeningWounds BonusDuration");
                    if (rn == "PowerHookUpgrade" && enemy) Set(s, "damage", "enemy", e => e.Unknown = true, NF + ": PowerHook damage is distance-scaled");
                    if (rn == "DeadlyStarUpgrade" && enemy) Set(s, "damage", "enemy", e => e.Unknown = true, NF + ": ShadowStar damage comes from DamageList; DeadlyStar BonusDamage vs DeadlyStarDamageList not settled");
                    if (ab.StartsWith("HookShot") && enemy && s.Target != TargetKind.EnemyOut && s.Target != TargetKind.EnemyBehindWall)
                    {
                        var hd = co.TypeRef("DashObject");
                        if (hd != null)
                            EnergyFinal(s, BaseF(co, "EnergyGain") + BaseF(hd, "EnergyGain"), "Jamila kit gate (v409): HookShotProjectile spawns HookShotDash which strikes again at dash end (EnergyGain 3 + 3; damage check scores HookShotProjectile alone)");
                    }
                    break;
                case "Jumong":
                    if (ab.StartsWith("DragonSlayer") && enemy) SetBuff(s, "Stun", "enemy", false, NF + ": DragonSlayer applies DragonSlayerStun, not BuffType2 Stun");
                    if (ab == "BearTrapAbility" && enemy && s.Target != TargetKind.EnemyOut && s.Target != TargetKind.EnemyBehindWall)
                    {
                        var trap = Cat.Find("BearTrap");
                        if (trap != null) EnergyFinal(s, BaseF(trap, "EnergyGain"), "Jumong kit gate: BearTrap arms after ActivationTime 0.5 s, springs on the enemy dummy and grants EnergyGain 5");
                    }
                    break;
                case "Lucie":
                    if (rn == "DeadlyBrewUpgrade" && enemy) SetNum(s, "damage", "enemy", BaseF(co, "Damage") + RiteF(rite, "Damage"), KF + ": rite constant DeadlyBrew Damage read by the script");
                    if (rn == "ToxicReaction" && enemy) SetNum(s, "damage", "enemy", RiteF(rite, "Damage"), KF + ": rite constants read by scripts (ToxicReaction Damage)");
                    break;
                case "Oldur":
                    if (n == "QuicksandRecast" && enemy) SetNum(s, "damage", "enemy", BaseF(co, "Damage") * BaseF(co, "EffectivenessFactor"), "Oldur kit gate (v409): SandStruck recast deals Damage x EffectivenessFactor 0.5 = 9 (QuicksandRecast|damage 5/5)");
                    if (rn == "SandTombUpgrade") SetBuff(s, "GradualSlow", "enemy", false, KF + " / Oldur kit gate: SandTomb replaces the slow with Immobilize");
                    if (n == "StoneGlass" && enemy) { double off = BaseF(co, "Offset"), R = BaseF(co, "Radius"); SetHit(s, "enemy", Math.Abs(D - off) <= R + DummyRadius, KF + " / Oldur kit gate: StoneGlass centred at owner + Direction x Offset " + off + ", Radius " + R); }
                    if ((ab.StartsWith("ChronoBolt") || ab.StartsWith("Quicksand")) && !ab.Contains("Recast")) SetBuff(s, "SandsOfTimeBuff", "enemy", false, KF + " / Oldur kit gate: Chrono Bolt and Quicksand consume SandsOfTimeBuff (BuffTypeConsume)");
                    break;
                case "Pearl":
                    if (rn == "RipplingWatersUpgrade" && enemy) SetNum(s, "damage", "enemy", BaseF(co, "Damage"), NF + ": RipplingWaters bonus needs a barrier crossing");
                    if (rn == "OceanTideUpgrade" && ab == "DiveAbility")
                    {
                        var bar = Cat.Find("OceanSageWaterBarrierArea");
                        if (bar != null) Set(s, "caster.displacement", null, e => e.Num += BaseF(bar, "KnockbackRange"), "Pearl kit gate: OceanTide spawns OceanSageWaterBarrierArea at the Dive landing, pushing Pearl out by KnockbackRange 1.3 m");
                    }
                    break;
                case "Pestilus":
                    if (rn == "SpiderlingVenomUpgrade" && enemy) { SetNum(s, "damage", "enemy", RiteF(rite, "Damage"), "Pestilus kit gate: venom Damage 8 per enemy (rite constant)"); Set(s, "duration:Panic", "enemy", e => e.Num += RiteF(rite, "BonusPanicDuration"), "Pestilus kit gate: Panic DebuffDuration 1.5 + SpiderlingVenom 0.5 = 2.0 recorded"); }
                    break;
                case "Poloma":
                    if (ab.StartsWith("SoulTransfer") && enemy) SetHit(s, "enemy", false, KF + ": SoulTransfer has no hit effect");
                    if ((ab.StartsWith("SoulDrain") || ab.StartsWith("SpiritRift")) && ally) SetHit(s, "ally", false, KF + " / Poloma kit gate: Spirit Rift / Soul Drain affect enemies; Soul Drain heals Poloma once");
                    if (rn == "GhostlyStrikeUpgrade" && enemy) Set(s, "knockback.distance", "enemy", e => e.Num = BaseF(co, "KnockbackRange") * (1 + RiteF(rite, "KnockbackBonus")), KF + ": GhostlyStrike knockback KnockbackRange x (1 + KnockbackBonus) = 2.25 x 1.6");
                    if (rn == "SoulEssenceUpgrade" && enemy) SetBuff(s, "SpellPanic", "enemy", false, KF + ": SoulEssence applies SoulEssenceSpellPanic");
                    if (rn == "AffectionUpgrade" && enemy) { var ar = rite.Type.TypeRef("ObjectType"); if (ar != null) EnergyFinal(s, BaseF(co, "EnergyGain") + BaseF(ar, "EnergyGain"), "Poloma kit gate (v410): AffectionReturn grants EnergyGain 5 on arrival (AffectionReturn|energy 12/15)"); }
                    break;
                case "Raigon":
                    if (rn == "PerilousHeightUpgrade") SetBuff(s, "SeismicShockDebuff", "enemy", false, NF + ": PerilousHeight replaces the debuff type");
                    break;
                case "Rook":
                    if (ab.StartsWith("BoulderToss"))
                    {
                        if (rn == "CragUpgrade") SetNum(s, "duration:GradualSlow", "enemy", RiteF(rite, "BuffDuration"), NF + ": GradualSlow only with Crag; duration CragUpgrade.BuffDuration (data)");
                        else SetBuff(s, "GradualSlow", "enemy", false, NF + ": GradualSlow only with Crag");
                    }
                    if (ab.StartsWith("Smack")) SetBuff(s, "BerserkBuff", "caster", false, NF + ": BerserkBuff from BerserkTrance (178/192), not Smack");
                    break;
                case "Ruh Kaan":
                    if (n == "ClawOfTheWicked" && enemy && co.HasConst("KnockbackMinDist"))
                    {
                        if (s.Target == TargetKind.EnemyCenter) Set(s, "knockback.distance", "enemy", e => e.Num = Math.Max(0, D - BaseF(co, "KnockbackMinDist")), NF + ": Claw is a pull to KnockbackMinDist (displacement = distance - KnockbackMinDist)");
                        else Set(s, "knockback.distance", "enemy", e => e.Unknown = true, NF + ": Claw is a pull to KnockbackMinDist; the end point for a contact near the range end / after a wall is not measured");
                    }
                    if (rn == "AgonyUpgrade" && enemy) SetNum(s, "damage", "enemy", BaseF(co, "Damage") + RiteF(rite, "AgonyBonusDamage"), NF + ": Agony +AgonyBonusDamage every hit");
                    if (rn == "AccumulateDarknessUpgrade" && enemy) Set(s, "damage", "enemy", e => e.Unknown = true, NF + ": AccumulateDarkness DamageModifier not applied by the kit (no replay evidence)");
                    if (rn == "TenaciousDemonUpgrade" && enemy) SetNum(s, "damage", "enemy", BaseF(co, "Damage") + RiteF(rite, "Drain"), NF + ": rite constant TenaciousDemon Drain");
                    break;
                case "Shen Rao":
                    if (ab.StartsWith("ShockBlast")) SetBuff(s, "FlamingPearlsBuff", "enemy", false, NF + ": FlamingPearlsBuff is the owner's pearl");
                    break;
                case "Shifu":
                    if (ab.StartsWith("SpearSlash")) SetBuff(s, "KunjuMeleeAttackBuff", "caster", false, NF + ": KunjuMeleeAttackBuff comes from KunjuFly/Fleetfoot (60/61), not the slash");
                    if (ab.StartsWith("SpearSlash")) SetBuff(s, "TempestRushBuff", "caster", false, "Shifu kit gate (v409): TempestRushBuff spawns 3 = TempestRushAbility releases 3, none from 575 SpearSlash/SpearSlashSecond releases; SpearSlash.TempestRushType selects HitEffectTempestRush while the buff is live (reference, like KunjuMeleeBuffType)");
                    if (ab.StartsWith("SpearSlash") && enemy) { Set(s, "knockback", "enemy", e => { e.Bool = false; e.Unknown = false; }, NF + ": slashes never knock back; " + LF + ": SpearSlashSecond knockback is per hit, not summed"); Drop(s, "knockback.distance", "enemy", NF); }
                    if (rn == "WhirlingBladeUpgrade" && enemy && !double.IsNaN(RiteF(rite, "EnergyGain"))) EnergyFinal(s, RiteF(rite, "EnergyGain"), NF + ": rite constant WhirlingBlade EnergyGain 15");
                    break;
                case "Sirius":
                    if (ally) SetBuff(s, "SunbathBuff", "ally", false, KF + ": SunbathBuff is a rite state buff");
                    if (ab.Contains("LunarStrike") && ally) { SetHit(s, "ally", false, KF + " / Sirius kit gate: LunarStrike ShieldAmount is the enemy petrify shield"); Drop(s, "shield", "ally", KF); }
                    if (rn == "LunaticUpgrade" && enemy) Drop(s, "duration:LunarStrikePetrify", "enemy", "Sirius kit gate: targets already petrified by the same owner get nothing (MaxPerOwnerOnTarget 1); the prefix LunarStrike petrify holds");
                    if (rn == "LunaticUpgrade" && enemy && s.Target == TargetKind.EnemyCenter) Drop(s, "hit.tick", "enemy", "Sirius kit gate: the recast lands on the target the prefix LunarStrike already petrified (same landing point), which gets nothing (MaxPerOwnerOnTarget 1): no landing event to time");
                    if (rn == "MoonStoneUpgrade" && enemy && !double.IsNaN(RiteF(rite, "BonusDuration"))) Set(s, "duration:LunarStrikePetrify", "enemy", e => e.Num = BaseF(co, "DebuffDuration") + RiteF(rite, "BonusDuration"), KF + ": rite constants read by scripts (MoonStone BonusDuration)");
                    break;
                case "Taya":
                    if (ab.StartsWith("WindBomb")) SetBuff(s, "GradualSlow", "enemy", false, NF + ": WindBomb puts no slow on the wire");
                    if (ab.StartsWith("WindBomb") && enemy) Set(s, "knockback.distance", "enemy", e => { if (s.Target == TargetKind.EnemyCenter) e.Num = 0; else e.Unknown = true; }, NF + ": WindBomb pulls to its centre (0 m for a target at the centre; pull length off centre not measured)");
                    break;
                case "Thorn":
                    if (ab.StartsWith("RootClaw")) SetBuff(s, "RootClawControlBuff", "enemy", false, KF + ": RootClawControlBuff is an owner control buff");
                    break;
                case "Ulric":
                    if (rn == "DevotionUpgrade" && ally) SetNum(s, "heal", "ally", BaseF(co, "Healing"), NF + ": Devotion needs Lightbringer");
                    if (rn == "EnchantedWeaponUpgrade" && enemy) SetNum(s, "damage", "enemy", BaseF(co, "Damage"), NF + ": EnchantedWeapon needs Lightbringer");
                    break;
                case "Varesh":
                    if ((ab.Contains("Shatter") || ab.StartsWith("Crush")) && enemy)
                    {
                        string ev = LF + ": Shatter/Crush do not apply HandOfCorruption/HandOfJudgement; Varesh kit gate: consume Judgement -> Silence, Corruption -> GradualSlow";
                        SetBuff(s, "Silence", "enemy", pre == "HandOfJudgementBuff", ev); SetBuff(s, "GradualSlow", "enemy", pre == "HandOfCorruptionBuff", ev);
                        SetBuff(s, "HandOfCorruptionBuff", "enemy", false, ev); SetBuff(s, "HandOfJudgementBuff", "enemy", false, ev);
                    }
                    break;
                case "Zander":
                    if (ab.StartsWith("SheepTrick") && ally) SetHit(s, "ally", false, KF + ": SheepTrick affects enemies only");
                    if (n == "MindgameThrow" && enemy && ThrowDef.For(co).MaxRange <= 0)
                        SetHit(s, "enemy", false, "data-only: MindgameThrow MaxRange 0 / TimeUntilHit 0 lands on Zander's pose the tick after the release (as MirrorImageThrow, v410 StartPosition = TargetPosition 'TargetFromHost'), Radius 0.5 reaches no enemy; the MindgameIllusion2 clone still spawns");
                    if (n == "MindgameThrow" && enemy) SetBuff(s, "MindgameIllusion2", "caster", true, "data-only: CreateObject MindgameIllusion2 (Target = owner) on every landing");
                    if (n.StartsWith("ThePrestige") && s.Target == TargetKind.EnemyOut) SetBuff(s, "ThePrestige", "caster", true, KF + ": ThePrestige spawns regardless of the target range");
                    break;
            }
        }

        static string FamOwner(string fam)
        {
            switch (fam)
            {
                case "Projectile": case "Projectile:Bouncing": case "Projectile:Curve": case "Projectile:Curve2": case "AOEProjectile": return "Components (Projectile)";
                case "Melee": case "Throw": case "Area": case "PBAoE": return "Strikes";
                case "Dash": case "Travel": return "Movement";
                case "Buff": case "Channel": case "RecastBuff": return "Effects";
                default: return "Sim routing";
            }
        }

        RetailCurve Curve(RetailType co)
        {
            try { var c = co.Curve("PositionCurve"); if (c == null || c.Keys == null || c.Keys.Length < 2) return null; bool linear = Math.Abs(c.Evaluate(0.5) - 0.5) < 1e-3 && Math.Abs(c.Evaluate(0.25) - 0.25) < 1e-3; return linear ? null : c; }
            catch { return null; }
        }

        int Slot(RetailType ch, AbilityDef a)
        {
            for (int i = 1; i <= 8; i++) { if (ch.TypeId("Ability" + i) == a.TypeId || ch.TypeId("Ability" + i + "EX") == a.TypeId) return i; var b = Lib.Get(ch.TypeId("Ability" + i)); if (b != null && b.EXAbility == a.TypeId) return i; }
            return 0;
        }
        bool IsEx(RetailType ch, AbilityDef a) { for (int i = 1; i <= 8; i++) { if (ch.TypeId("Ability" + i + "EX") == a.TypeId) return true; var b = Lib.Get(ch.TypeId("Ability" + i)); if (b != null && b.EXAbility == a.TypeId) return true; } return false; }

        void Finish(DrillScenario s)
        {
            string tgt = s.Target.ToString();
            s.Id = (s.Champion + "." + (s.Rite != null ? s.Rite + "." : "") + s.Ability + "." + (s.Ex ? "EX." : "") + s.Variant + "." + tgt).Replace(' ', '_');
            int n = 2; string id = s.Id; while (!ids.Add(id)) id = s.Id + "#" + n++;
            s.Id = id;
            Scenarios.Add(s);
        }
    }
}
