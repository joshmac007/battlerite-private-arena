// Damage / heal resolution (specs/effects-and-buffs.md 3.3 and section 4).
//   Direct damage: Shield absorbs first, the rest goes to Health.          (verified, 359 events)
//   Periodic damage (Ticks buffs) is shield-first too (gate: 129/129 shielded Ignite/Barbs ticks hit Shield); the spec 3.3 bypass events
//   are EntanglingRootsBuff hits, which skip Shield (ShieldBypassSources).
//   EnergyGain of the hitting object is credited to the attacker on the tick of the hit, capped at MaxEnergy.  (verified 92-98 percent)
//   Attacker scoreboard Damage stat += health+shield removed (overkill not counted here; spec: relation holds, exact definition open).
//   Death: Health reaching 0 sets IsDead and clears the target's buffs (AutoRemove) when a BuffSystem is given.
// Works on the IEffectTarget StatBlock base values: Health, Shield, Energy, MaxHealth, MaxEnergy, Damage, Healing, IsDead.
using System;
using System.Collections.Generic;

namespace DataHost.Effects
{
    public struct DamageResult
    {
        public double Requested,Absorbed,HealthLost,Overkill,EnergyGained; public bool Killed;
        public double Total{get{return Absorbed+HealthLost;}}
        public override string ToString(){return "dmg "+Requested+" shield-"+Absorbed+" health-"+HealthLost+(Killed?" KILLED":"")+(EnergyGained>0?" energy+"+EnergyGained:"");}
    }

    public sealed class DamageInfo
    {
        public double Amount; public bool Periodic; public bool BypassShield; public double EnergyGain; public IEffectTarget Attacker; public object Source;
    }

    public static class DamageResolver
    {
        static double Get(StatBlock s,string n){var x=s.Get(n);return x==null?0:x.Base.AsDouble;}
        static void Set(StatBlock s,string n,double v){var x=s.Get(n);if(x==null)s.Float(n,v);else x.Base=ModValue.Float(v);}

        /// <summary>Damage sources whose hits skip Shield (v410 gate: EntanglingRootsBuff 2.7/3.0 ticks reach Health with a shield up, 0 counterexamples).
        /// Ignite/Barbs/Toxic Ticks damage does NOT bypass: it is absorbed by Shield first (129/129 shielded DoT ticks).</summary>
        public static readonly HashSet<string> ShieldBypassSources=new HashSet<string>{"EntanglingRootsBuff"};
        static bool BypassesShield(object src){var b=src as BuffInstance;return b!=null&&ShieldBypassSources.Contains(b.Def.Name);}
        /// <summary>Shield split (pure function): returns (absorbed, toHealth).</summary>
        public static void Split(double amount,double shield,bool bypassShield,out double absorbed,out double toHealth)
        {
            if(bypassShield||shield<=0){absorbed=0;toHealth=amount;return;}
            absorbed=Math.Min(shield,amount);toHealth=amount-absorbed;
        }

        public static DamageResult Apply(IEffectTarget target,DamageInfo d,BuffSystem buffs=null,List<BuffEvent> events=null)
        {
            var r=new DamageResult{Requested=d.Amount};
            var s=target.Stats;
            if(s.IsSet(StatNames.IsDead)||d.Amount<=0)return r;
            double sh=Get(s,StatNames.Shield),hp=Get(s,StatNames.Health),abs,toH;
            Split(d.Amount,sh,d.BypassShield||BypassesShield(d.Source),out abs,out toH);
            r.Absorbed=abs;if(abs>0)Set(s,StatNames.Shield,sh-abs);
            r.HealthLost=Math.Min(hp,toH);r.Overkill=toH-r.HealthLost;
            Set(s,StatNames.Health,hp-r.HealthLost);
            if(hp-r.HealthLost<=0){
                r.Killed=true;s.Flag(StatNames.IsDead).Base=ModValue.Bool(true);
                if(buffs!=null)buffs.RemoveAllOn(target,RemoveReason.TargetDied,events);
            }
            else if(buffs!=null&&r.Total>0)buffs.OnDamage(target,r.Total,events);   // DestroyOnDamage buffs (SheepTrickDebuff) break
            if(d.Attacker!=null){
                var a=d.Attacker.Stats;
                Set(a,StatNames.DamageStat,Get(a,StatNames.DamageStat)+r.Total);
                r.EnergyGained=CreditEnergy(d.Attacker,d.EnergyGain);
            }
            return r;
        }

        /// <summary>Attacker Energy += gain (on the hit tick), capped at MaxEnergy when MaxEnergy is known (> 0).</summary>
        public static double CreditEnergy(IEffectTarget attacker,double gain)
        {
            if(attacker==null||gain<=0)return 0;
            var a=attacker.Stats;double e=Get(a,StatNames.Energy),max=Get(a,StatNames.MaxEnergy);
            double ne=e+gain;if(max>0&&ne>max)ne=max;
            Set(a,StatNames.Energy,ne);return ne-e;
        }

        public static double Heal(IEffectTarget target,double amount,IEffectTarget healer=null)
        {
            var s=target.Stats;if(s.IsSet(StatNames.IsDead)||amount<=0)return 0;
            double hp=Get(s,StatNames.Health),max=Get(s,StatNames.MaxHealth);
            double nh=max>0?Math.Min(max,hp+amount):hp+amount;Set(s,StatNames.Health,nh);
            if(healer!=null)Set(healer.Stats,StatNames.HealingStat,Get(healer.Stats,StatNames.HealingStat)+(nh-hp));
            return nh-hp;
        }

        public static void AddShield(IEffectTarget target,double amount){var s=target.Stats;Set(s,StatNames.Shield,Get(s,StatNames.Shield)+amount);}

        /// <summary>Per-tick magnitude of a Ticks buff (B8: per-buff script; Ignite = Damage per tick, Barbs/Toxic = Damage/TickCount).</summary>
        public static double TickAmount(BuffDef d,double total)
        {
            if(d.TickCount<=0)return total;
            return PerTickIsFull.Contains(d.Name)?total:total/d.TickCount;
        }
        /// <summary>Buffs whose Damage/Healing constant is the per-tick amount (measured: Ignite 2.0 x 124 events).</summary>
        public static readonly HashSet<string> PerTickIsFull=new HashSet<string>{"Ignite"};
    }

    /// <summary>
    /// One damage / heal modifier fold from the buffs on the source and the recipient (2026-11-29). Each live buff contributes a percent term read
    /// from its own constant, else from the constant of the row that applied it (Effects B3 pattern: the buff template holds the kind, the applier the
    /// value). All terms add: factor = max(0, 1 + sum), so a heal reduction and an Empower on the same heal cancel additively.
    ///   damage, source buffs:    +DamageFactor (AegisOfValorBuff 0.25), +EmpowerFactor/+DamageIncrease (Empower), -WeakenFactor (Weaken)
    ///   damage, recipient buffs: +AmplifyFactor/+ArmorBreakFactor (Amplify, ArmorBreak, Judgement, InfestEnemyDebuff 0.25), -FortifyFactor/-DamageReduction (Fortify)
    ///   heal, healer buffs:      +HealingIncrease (Lightbringer 0.15), +EmpowerFactor/+HealingFactor (Empower)
    ///   heal, recipient buffs:   -HealingReduction/-HealReduction (ToxicBoltDebuff, Dehydration, WeakeningToxic), +HealingIncrease on the recipient
    /// Status: inferred (constants and template lineage); no attributed hit log validates magnitudes. Hosts skip it for kit scripts that still
    /// multiply by hand (MatchSim.KitsWithOwnModifiers).
    /// </summary>
    public static class HitModifiers
    {
        public static bool Enabled=true;
        static readonly string[] DmgOut={"DamageFactor","EmpowerFactor","DamageIncrease"},DmgOutNeg={"WeakenFactor"},
            DmgIn={"AmplifyFactor","ArmorBreakFactor","JudgementFactor"},DmgInNeg={"FortifyFactor","DamageReduction"},
            HealOut={"HealingIncrease","EmpowerFactor","HealingFactor"},HealIn={"HealingIncrease"},HealInNeg={"HealingReduction","HealReduction"};
        /// <summary>Templates whose terms count (avoids reading unrelated Factor constants on other buffs).</summary>
        static bool Counts(BuffDef d,bool heal,bool source)
        {
            var t=d.Type;
            if(heal)return source?(t.HasConst("HealingIncrease")||t.Is("Empower")):(t.HasConst("HealingReduction")||t.HasConst("HealReduction")||t.HasConst("HealingIncrease")||d.Name.Contains("Toxic")||d.Name.Contains("Dehydration"));
            // HeartsBuff (0.15) and InfestAllyBuff (0.75) declare FortifyFactor without inheriting Fortify (261124-053721 r2 +159: SeismicShock 10 -> 8.5 under HeartsBuff).
            return source?(t.Is("Empower")||t.Is("Weaken")||t.HasConst("DamageFactor")&&!t.Is("DirectionalShield")):(t.Is("Amplify")||t.Is("Fortify")||t.HasConst("AmplifyFactor")||t.HasConst("FortifyFactor"));
        }
        static double Term(BuffInstance b,string[] names)
        {
            foreach(var n in names){
                RetailConst c;
                if(b.Def.Type.TryConst(n,out c)&&c.Owner.IsCharacterPath||b.Def.Type.TryConst(n,out c)&&!c.Owner.Name.Equals("Buff")){try{return b.Def.Type.Float(n);}catch{}}
                if(b.Applier!=null&&b.Applier.HasConst(n)){try{return b.Applier.Float(n);}catch{}}
            }
            return 0;
        }
        /// <summary>Multiplier for an amount moving from source (buffs sourceBuffs) to recipient (recipientBuffs).</summary>
        public static double Factor(bool heal,IEnumerable<BuffInstance> sourceBuffs,IEnumerable<BuffInstance> recipientBuffs)
        {
            if(!Enabled)return 1;
            double sum=0;
            if(sourceBuffs!=null)foreach(var b in sourceBuffs){if(!Counts(b.Def,heal,true))continue;sum+=heal?Term(b,HealOut):Term(b,DmgOut)-Term(b,DmgOutNeg);}
            if(recipientBuffs!=null)foreach(var b in recipientBuffs){if(!Counts(b.Def,heal,false))continue;sum+=heal?Term(b,HealIn)-Term(b,HealInNeg):Term(b,DmgIn)-Term(b,DmgInNeg);}
            return Math.Max(0,1+sum);
        }
    }
}
