// Character resources (specs/vitals.md): Living (Health, MaxRecoveryHealth, Shield, death), Energized (Energy), Rage + RageTicker,
// CriticalHealing (no wire effect observed), Score, status flags and round-start reset, for the Character template (id 27).
// Host-agnostic: plain doubles, no network or Unity types. Retail constants come in through VitalsConfig.FromRetail (DataHost.Data).
//
// Rules (status in specs/vitals.md):
//   Recovery health  MaxRecoveryHealth (MRH) is the heal ceiling. After any normal damage MRH = min(MRH, Health + RecoverableGap)  [verified 1853/1870]
//                    RecoverableGap = Character.MaxRecoveryHealth constant (40; HostData 2v2RecoveryHealth is also 40).
//                    Pure damage (SuddenDeathDebuff) lowers MRH by the same amount as Health                       [verified 10/10 ticks]
//                    Ordinary heals never raise MRH and stop at it; MRH never decays or regenerates               [verified 1324 heals, 0 decays]
//                    Pickup heals (HealthShard 12, center orb) first raise MRH by HealthGain/2 (cap MaxHealth),
//                    then heal HealthGain (times the target's healing factor) capped at the new MRH   [gate: 83/83 shard, 8/8 soul orb, 94/94 orb]
//   Health           not clamped at 0 on the killing blow (wire min -100); death when Health <= 0                 [verified 40 deaths]
//   Energy           no passive gain; gains = hit EnergyGain (Effects) + pickups; cap MaxEnergy (100);
//                    EX costs 25, ultimates 100 (Ability.EnergyCost); SubtractEnergy=false abilities drain per tick
//   Rage             per-champion: MaxRage state; RageTicker adds 1 per RageTickTime/RageTickSpeed seconds while below max,
//                    timer restarts at 0 whenever Rage reaches max; spends/gains on hit are ability-scripted
//   Round start      new entity per round: Health = MRH = MaxHealth state, Energy 0, Shield 0, Rage = MaxRage with RageTicker else 0
using System;
using System.Collections.Generic;
using System.Linq;

namespace DataHost.Vitals
{
    /// <summary>Per-champion constants. Build with FromRetail, or fill by hand in tests.</summary>
    public sealed class VitalsConfig
    {
        public string Name="";
        public double MaxHealth=250;            // Living.MaxHealth STATE value (champion rows override the state, not the constant)
        public double RecoverableGap=40;        // Character.MaxRecoveryHealth constant (Living: 20)
        public double MaxEnergy=100;            // Energized.MaxEnergy
        public int MaxRage=0;                   // Rage.MaxRage state (Character rows: 0..3)
        public int InitialRage=0;               // = MaxRage when the type has RageTicker (Astronomer, Paladin: spawn Rage 1)
        public bool HasRageTicker;              // RageTicker component (id 1249016600)
        public double RageTickTime=8, RageTickSpeed=1;
        public double CriticalDecayDelay=3.5;   // CriticalHealing component; no wire effect observed (kept for completeness)
        public double PickupRecoveryFraction=0.5; // MRH raise per pickup HealthGain (inferred from 12 -> 6 and 10 -> 5)
        public double MinHealth=-100;           // Living.Health MinValue

        public const int CharacterTemplate=27, RageTickerComponent=1249016600, LivingComponent=363090753;

        public static VitalsConfig FromRetail(RetailType t)
        {
            var c=new VitalsConfig{Name=t.Name};
            RetailState s;
            if(t.TryState("MaxHealth",out s)&&s.Value!=null)c.MaxHealth=RetailValue.Float(s.Value);
            c.RecoverableGap=t.Float("MaxRecoveryHealth",40);
            c.MaxEnergy=t.TryState("MaxEnergy",out s)&&s.Value!=null?RetailValue.Float(s.Value):t.Float("MaxEnergy",100);
            if(t.TryState("MaxRage",out s)&&s.Value!=null)c.MaxRage=RetailValue.Int(s.Value);else c.MaxRage=t.Int("MaxRage",0);
            c.HasRageTicker=t.Is(RageTickerComponent);
            if(c.HasRageTicker){c.RageTickTime=t.Float("RageTickTime",8);c.RageTickSpeed=t.Float("RageTickSpeed",1);c.InitialRage=c.MaxRage;}
            c.CriticalDecayDelay=t.Float("CriticalDecayDelay",3.5);
            if(t.TryState("Health",out s)&&s.MinValue!=null)c.MinHealth=RetailValue.Float(s.MinValue);
            return c;
        }
        public override string ToString(){return Name+" hp "+MaxHealth+" gap "+RecoverableGap+" energy "+MaxEnergy+" rage "+InitialRage+"/"+MaxRage+(HasRageTicker?" ticker "+RageTickTime+"s":"");}
    }

    public enum DamageKind
    {
        Direct,         // shield first, MRH follows Health+gap
        Periodic,       // same as Direct (Effects gate: DoT ticks are absorbed by Shield too)
        BypassShield,   // EntanglingRootsBuff-style: skips Shield
        Pure            // SuddenDeathDebuff: Shield first (1 case: 9 shield + 6 health), then lowers MRH by the Health lost (verified)
    }

    [Flags] public enum VitalFlags
    {
        None=0, UnHitable=1, Immaterial=2, Invulnerable=4, ImmuneToHeals=8, DisablePickUps=16, HudInvisible=32, ModelInvisible=64,
        Interrupted=128, MovementImpaired=256, Untargetable=UnHitable|Immaterial, DeathSet=UnHitable|Immaterial|Interrupted|MovementImpaired
    }

    public struct VitalsDamage
    {
        public double Requested, Absorbed, HealthLost, RecoveryLost; public bool Killed, Blocked;
        public double Total{get{return Absorbed+HealthLost;}}
        public override string ToString(){return Blocked?"blocked":"dmg "+Requested+" shield-"+Absorbed+" health-"+HealthLost+" mrh-"+RecoveryLost+(Killed?" KILLED":"");}
    }

    /// <summary>Scoreboard (Score component). Only the synced values the replays show changing.</summary>
    public sealed class VitalsScore
    {
        public double Damage, Support, Control, Score; public int Kills, Assists, Deaths;
        public double GainedEnergy, UsedEnergy, Tanked, Recovered;
        public void Reset(){Damage=Support=Control=Score=GainedEnergy=UsedEnergy=Tanked=Recovered=0;Kills=Assists=Deaths=0;}
    }

    /// <summary>The resource state of one champion for one round (a new Vitals per round entity, or call ResetForRound).</summary>
    public sealed class Vitals
    {
        public readonly VitalsConfig Config;
        public double Health, MaxHealth, MaxRecoveryHealth, Shield, Energy, MaxEnergy, RageTickTimer;
        public int Rage, MaxRage;
        public bool IsDead; public double TimeOfDeath; public object DeathOwner; public int DeathOriginType;
        public double HealingFactor=1;                       // product of healing modifiers (e.g. 0.8 seen on HealthShard pickups)
        public readonly VitalsScore Stats=new VitalsScore();
        readonly Dictionary<object,VitalFlags> flagSources=new Dictionary<object,VitalFlags>();
        static readonly object DeathSource=new object();

        public Vitals(VitalsConfig c){Config=c;ResetForRound();}

        // ---------------- round start ----------------
        /// <summary>Spawn values of a round entity (verified on 53 round spawns: Health = MRH = MaxHealth, Energy 0, Rage initial).</summary>
        public void ResetForRound()
        {
            MaxHealth=Config.MaxHealth;Health=MaxHealth;MaxRecoveryHealth=MaxHealth;Shield=0;
            MaxEnergy=Config.MaxEnergy;Energy=0;MaxRage=Config.MaxRage;Rage=Math.Min(Config.InitialRage,MaxRage);RageTickTimer=0;
            IsDead=false;TimeOfDeath=0;DeathOwner=null;DeathOriginType=0;HealingFactor=1;
            flagSources.Clear();Stats.Reset();
        }

        // ---------------- flags ----------------
        public VitalFlags Flags{get{var f=VitalFlags.None;foreach(var v in flagSources.Values)f|=v;return f;}}
        public bool Has(VitalFlags f){return (Flags&f)!=0;}
        /// <summary>Set-style modification owned by source (buff, phase, death). Remove with ClearFlags(source).</summary>
        public void SetFlags(object source,VitalFlags f){VitalFlags o;flagSources.TryGetValue(source,out o);flagSources[source]=o|f;}
        public void ClearFlags(object source){flagSources.Remove(source);}

        // ---------------- damage / heal ----------------
        public VitalsDamage TakeDamage(double amount,DamageKind kind=DamageKind.Direct,double now=0,object owner=null,int originType=0)
        {
            var r=new VitalsDamage{Requested=amount};
            if(IsDead||amount<=0)return r;
            if(Has(VitalFlags.Invulnerable)&&kind!=DamageKind.Pure){r.Blocked=true;return r;}
            double toH=amount;
            if(kind!=DamageKind.BypassShield){r.Absorbed=Math.Min(Shield,amount);Shield-=r.Absorbed;toH=amount-r.Absorbed;}
            if(toH>0){
                double nh=Math.Max(Config.MinHealth,Health-toH);r.HealthLost=Health-nh;Health=nh;
                double oldM=MaxRecoveryHealth;
                if(kind==DamageKind.Pure)MaxRecoveryHealth=Math.Max(0,MaxRecoveryHealth-r.HealthLost);
                else MaxRecoveryHealth=Math.Min(MaxRecoveryHealth,Math.Max(0,Health+Config.RecoverableGap));   // negative Health counts (death: MRH = Health+40)
                r.RecoveryLost=oldM-MaxRecoveryHealth;
            }
            Stats.Tanked+=r.Total;
            if(Health<=0){r.Killed=true;Die(now,owner,originType);}
            return r;
        }

        /// <summary>Death (verified: same tick as Health &lt;= 0; Health/MRH/Energy keep their values; four flags set; entity lives until round end).</summary>
        public void Die(double now,object owner=null,int originType=0)
        {
            if(IsDead)return;
            IsDead=true;TimeOfDeath=now;DeathOwner=owner;DeathOriginType=originType;Stats.Deaths++;
            SetFlags(DeathSource,VitalFlags.DeathSet);
        }

        /// <summary>Ordinary heal: capped at MaxRecoveryHealth; does not raise it. Returns health restored.</summary>
        public double Heal(double amount)
        {
            if(IsDead||amount<=0||Has(VitalFlags.ImmuneToHeals))return 0;
            double nh=Math.Min(MaxRecoveryHealth,Health+amount*HealingFactor);
            if(nh<Health)nh=Health;double got=nh-Health;Health=nh;Stats.Recovered+=got;return got;
        }

        /// <summary>Pickup heal (HealthShard, center orb share): MRH += gain*PickupRecoveryFraction (cap MaxHealth), then Heal(gain) at the new MRH.</summary>
        public double PickupHeal(double healthGain)
        {
            if(IsDead||healthGain<=0)return 0;
            MaxRecoveryHealth=Math.Min(MaxHealth,MaxRecoveryHealth+healthGain*Config.PickupRecoveryFraction);
            double nh=Math.Min(MaxRecoveryHealth,Health+healthGain*HealingFactor);
            if(nh<Health)nh=Health;double got=nh-Health;Health=nh;Stats.Recovered+=got;return got;
        }

        /// <summary>Full restore to MaxHealth (debug / respawn modes; not observed in Arena rounds).</summary>
        public void RestoreFull(){if(IsDead)return;Health=MaxRecoveryHealth=MaxHealth;}

        public void AddShield(double amount){if(!IsDead&&amount>0)Shield+=amount;}
        public void SetShield(double value){Shield=Math.Max(0,value);}

        // ---------------- energy ----------------
        public double GainEnergy(double amount)
        {
            if(amount<=0)return 0;double ne=Math.Min(MaxEnergy,Energy+amount),got=ne-Energy;Energy=ne;Stats.GainedEnergy+=got;return got;
        }
        public bool CanAfford(double cost){return Energy+1e-9>=cost;}
        /// <summary>Ability cast: subtract cost when affordable (EX 25, ultimate 100). Returns false and changes nothing otherwise.</summary>
        public bool TrySpendEnergy(double cost){if(!CanAfford(cost))return false;Energy-=cost;Stats.UsedEnergy+=cost;return true;}
        /// <summary>Channel drain (SubtractEnergy=false abilities, e.g. Astral Beam: about 1 point per tick).</summary>
        public double DrainEnergy(double amount){double d=Math.Min(Energy,Math.Max(0,amount));Energy-=d;Stats.UsedEnergy+=d;return d;}
        /// <summary>EX abilities need 25, ultimates 100 (SharingBreakpoints 25/50/75/100 are the HUD segments).</summary>
        public int EnergySegments{get{return (int)Math.Floor(Energy/25+1e-9);}}

        // ---------------- rage ----------------
        public void AddRage(int n=1){if(n<=0)return;Rage=Math.Min(MaxRage,Rage+n);if(Rage>=MaxRage)RageTickTimer=0;}
        /// <summary>Spend: n &lt; 0 spends everything (Swordmaster, Astronomer, Paladin spend all observed).</summary>
        public int SpendRage(int n=-1){int s=n<0?Rage:Math.Min(Rage,n);Rage-=s;return s;}

        /// <summary>Per server tick: RageTicker. dt = world clock seconds since the previous tick (about 0.0339).</summary>
        public void Tick(double dt)
        {
            if(!Config.HasRageTicker||IsDead)return;   // timer freezes while dead (verified: RageTickTimer constant after death)
            if(Rage>=MaxRage){RageTickTimer=0;return;}
            RageTickTimer+=dt*Config.RageTickSpeed;
            if(RageTickTimer+1e-6>=Config.RageTickTime){Rage++;RageTickTimer=0;}
        }

        public override string ToString(){return Config.Name+" hp "+Health+"/"+MaxRecoveryHealth+"/"+MaxHealth+" sh "+Shield+" en "+Energy+" rage "+Rage+(IsDead?" DEAD":"");}
    }

    /// <summary>Center orb (RiteOfBonesObject): reward split by the number of living team members (HealthGain_N, EnergyGain_N).</summary>
    public sealed class CenterOrbReward
    {
        public double[] HealthGain={20,10,10}, EnergyGain={50,25,25}, ShieldAmount={30,20,20};
        public bool GrantShield=false;   // ShieldAmount_N exists in data but no shield was granted in 100 v410 orb rewards
        public static CenterOrbReward FromRetail(RetailType rite)
        {
            var r=new CenterOrbReward();
            for(int i=0;i<3;i++){r.HealthGain[i]=rite.Float("HealthGain_"+(i+1),r.HealthGain[i]);r.EnergyGain[i]=rite.Float("EnergyGain_"+(i+1),r.EnergyGain[i]);r.ShieldAmount[i]=rite.Float("ShieldAmount_"+(i+1),r.ShieldAmount[i]);}
            return r;
        }
        /// <summary>Applies to the living members of the winning team. Returns the number rewarded.</summary>
        public int Apply(IEnumerable<Vitals> team)
        {
            var alive=team.Where(v=>!v.IsDead).ToList();if(alive.Count==0)return 0;
            int i=Math.Min(alive.Count,3)-1;
            foreach(var v in alive){v.PickupHeal(HealthGain[i]);v.GainEnergy(EnergyGain[i]);if(GrantShield)v.AddShield(ShieldAmount[i]);}
            return alive.Count;
        }
    }

    /// <summary>Sudden death debuff schedule: TickDamage Pure damage at age StartDelay, then every TickDuration.</summary>
    public sealed class SuddenDeathTicker
    {
        public double StartDelay=1, TickDuration=1, TickDamage=15;
        public double Age; int done;
        public static SuddenDeathTicker FromRetail(RetailType debuff)
        {
            return new SuddenDeathTicker{StartDelay=debuff.Float("StartDelay",1),TickDuration=debuff.Float("TickDuration",1),TickDamage=debuff.Float("TickDamage",15)};
        }
        /// <summary>Advances the debuff age; returns the number of damage ticks due this server tick.</summary>
        public int Advance(double dt)
        {
            Age+=dt;int due=0;
            while(Age+1e-6>=StartDelay+done*TickDuration){done++;due++;}
            return due;
        }
    }
}
