// Generic Buff entity lifecycle from retail data (template Buff id 40 and every descendant), specs/effects-and-buffs.md section 2-3.
//
// Clock: every time here is world-clock seconds (the snapshot envelope ms / 1000), NOT tick*1/30. Measured on the v410 replays:
//   * expiry (DestroyAfterDuration): first step with  now - CreateTime >= Duration                                     (H1)
//   * Ticks component: tick k fires on the first step with  (now + dt) - CreateTime >= k*interval  (dt = this step's frame time,
//     i.e. the age the object will have at the end of the step); with DestroyAfterTicks the buff dies on the step of its last tick.
//   Both reproduce the "~2 percent short" Ticks offsets and the 30*Duration+-1 lifetimes of the spec (world ticks are 33.5 ms).
//
// Host-agnostic: targets are IEffectTarget (a StatBlock of named states plus an identity); buffs add Modifications to it and remove
// them when they die (AutoRemove). The host creates/destroys the network entity from the BuffEvents.
using System;
using System.Collections.Generic;
using System.Linq;

namespace DataHost.Effects
{
    /// <summary>Anything buffs can sit on. Stats must contain (or will get) the named states buffs modify.</summary>
    public interface IEffectTarget
    {
        StatBlock Stats{get;}
    }

    /// <summary>Simple IEffectTarget for tests and the gate.</summary>
    public sealed class EffectTarget : IEffectTarget
    {
        public readonly StatBlock StatsBlock=new StatBlock();
        public object Key;public int Team;
        public StatBlock Stats{get{return StatsBlock;}}
        public override string ToString(){return "Target("+Key+")";}
    }

    /// <summary>Character state names used by the effect layer.</summary>
    public static class StatNames
    {
        public const string MovementSpeed="MovementSpeed",IsMovementImpaired="IsMovementImpaired",IsInterrupted="IsInterrupted",IsRotationImpaired="IsRotationImpaired",
            Health="Health",MaxHealth="MaxHealth",Shield="Shield",Energy="Energy",MaxEnergy="MaxEnergy",IsDead="IsDead",
            DamageStat="Damage",HealingStat="Healing",RecoveryHealth="RecoveryHealth";
        public const double MovementSpeedPrecision=0.01;
    }

    [Flags] public enum CCFlags { None=0, MovementImpaired=1, Interrupted=2, RotationImpaired=4, Hard=7 }

    public enum ReapplyMode { Replace, RefreshInPlace, Coexist }

    public struct SpeedMod { public ModStack Stack; public double Value; public bool FromSlowFactor; public string Why;
        public override string ToString(){return Stack+" "+(FromSlowFactor?"(1-SlowFactor)":Value.ToString("R"))+" ["+Why+"]";} }

    /// <summary>Static description of one Buff row, read from retail data.</summary>
    public sealed class BuffDef
    {
        public RetailType Type; public int Id; public string Name;
        public double Duration; public bool HasOwnDuration;     // Duration declared below the Buff template
        public int MaxStacks,MaxPerOwnerOnTarget,MaxOnTarget,Level;
        public bool DestroyAfterDuration,CanBeDispelled;
        /// <summary>The buff dies on the first step with age >= Duration (H1, H1b): DestroyAfterDuration, or no other owner of its end.</summary>
        public bool ExpireAtDuration;
        public bool DestroyOnDamage; public double DamageThreshold;   // DestroyOnDamage + DamageTreshhold: removed once the damage taken since spawn reaches the threshold (SheepTrickDebuff 20)
        public int ResistanceTypeFlag,CCBarType;
        public CCFlags CC;
        public List<SpeedMod> Speed=new List<SpeedMod>();
        public double SlowFactor;                                // const default (wire value overrides)
        public double MaxSlow; public RetailCurve SlowCurve;     // meter-driven slow curve (FrostDebuff: MaxSlow * SlowCurve(FrostFactor))
        public double FrostSlowFor(double factor){if(MaxSlow<=0)return 0;double x=Math.Max(0,Math.Min(1,factor));return MaxSlow*(SlowCurve!=null&&SlowCurve.Keys.Length>=2?SlowCurve.Evaluate(x):x);}
        // Ticks component
        public bool HasTicks; public int TickCount; public double TickDuration; public bool TickOnImpact,DestroyAfterTicks; public RetailCurve TickCurve;
        public double Damage,Healing;
        public bool IsTravel;                                    // TravelBuff / Dash: duration driven by the travel script
        public bool UnHitable;                                   // holder IsUnHitable while the buff lives (UnHitableBuffs)
        public bool Immaterial;                                  // holder IsImmaterial while the buff lives (ImmaterialBuffs)
        /// <summary>GradualSlow / GradualHaste: the speed modification fades linearly to neutral over the buff's Duration (world clock age).</summary>
        public bool Gradual;
        public bool HasteFromApplier;                            // Panic: MultiplicativeBaseAdd +applier HasteFactor (SpellPanic 0.15, SoulEssenceSpellPanic 0.2, PanicFlask 0.3)
        public override string ToString(){return Name+" ("+Id+") D="+Duration+" CC="+CC+" speed=["+string.Join(", ",Speed)+"]"+(HasTicks?" ticks="+TickCount+(TickOnImpact?"+impact":""):"");}
    }

    public sealed partial class BuffCatalog
    {
        public const int BuffTemplateId=40;
        public readonly RetailCatalog Catalog;
        readonly Dictionary<int,BuffDef> defs=new Dictionary<int,BuffDef>();
        readonly Dictionary<string,List<RetailType>> byFolder=new Dictionary<string,List<RetailType>>(StringComparer.OrdinalIgnoreCase);
        public IEnumerable<BuffDef> All{get{return defs.Values;}}

        /// <summary>Bespoke speed effects not present as constants (measured, specs 1.2). Name -> modification.</summary>
        public static readonly Dictionary<string,SpeedMod> BespokeSpeed=new Dictionary<string,SpeedMod>{
            {"Ignite",new SpeedMod{Stack=ModStack.MultiplicativeBaseAdd,Value=-0.1,Why="Ignite x0.9 (script, measured)"}},
        };
        /// <summary>Buff types whose reapplication refreshes the live entity in place regardless of the applier (B5, measured).</summary>
        public static readonly HashSet<string> InPlaceBuffs=new HashSet<string>{"SoulBind"};
        /// <summary>Buffs whose retail script makes the holder IsUnHitable for the buff's life. No constant or base type marks them (they
        /// derive straight from Buff), so the set is measured: MatchGate --unhit-census over every v410 + v409 replay round, holder ticks
        /// with IsUnHitable while the buff lives, excluding dead ticks. All of these are 100% (free ticks U/total; travel ticks in brackets):
        /// RoundFinishedCC 137153/137153, OtherSideBuff 12054/12054, AscensionBuff 7434/7434, BurrowAlternate 5459/5459, Fleetfoot
        /// 3862/3862 (+322), WrathOfTheTigerAreaSlash 2047/2047, ShadowStalkImmaterialBuff 1105/1105, ProwlBuff 795/795,
        /// AncestralSpiritTrigger 760/760, HideCharacterBuff 450/450, KunjuFleetfoot 394/394, SpawnSummonBuff 272/272,
        /// WrathOfTheTigerDashAimChannel 235/235, GriefPreventerAlternate 156/156 (+144), TempestRushBuff 77/77; held only while
        /// travelling: InfestingBuff (1565/1565), AerialStrikeDebuff (3404/3404), LawBringerInAir (635/635). Not unhittable:
        /// FlyingStun 0/1173, SheepTrickDebuff 0/4255; ArenaJumpPadSkyDive 82% and ShadowStalkStealth 54% are partial (left out).</summary>
        public static readonly HashSet<string> UnHitableBuffs=new HashSet<string>{"RoundFinishedCC","OtherSideBuff","AscensionBuff","BurrowAlternate",
            "Fleetfoot","WrathOfTheTigerAreaSlash","ShadowStalkImmaterialBuff","ProwlBuff","AncestralSpiritTrigger","HideCharacterBuff","KunjuFleetfoot",
            "SpawnSummonBuff","WrathOfTheTigerDashAimChannel","GriefPreventerAlternate","TempestRushBuff","InfestingBuff","AerialStrikeDebuff","LawBringerInAir"};
        /// <summary>Non-displacement buffs whose retail script makes the holder IsImmaterial for the buff's life (measured over 99 v410+v409
        /// replays, non-travelling live ticks: every entry below is >=97.5% IsImmaterial, almost all 99.9-100%; Dead is 339,381/339,381 = 100%).
        /// Used by body-vs-body push (DynamicSpatialCollision skips IsImmaterial bodies) and network state sync.</summary>
        public static readonly HashSet<string> ImmaterialBuffs=new HashSet<string>{"RoundFinishedCC","HideCharacterBuff","SpawnSummonBuff",
            "AscensionBuff","InstinctStealthCautious","LesserStealth","Fleetfoot","ShadowStalkStealth","ShadowStalkImmaterialBuff","ProwlBuff",
            "AncestralSpiritTrigger","BushStealth","KunjuFleetfoot","WrathOfTheTigerDashAimChannel","SmokeBombShield","Deceit","TempestRushBuff",
            "DragonSlayerControlDebuff","Stealth","OtherSideBuff","BurrowAlternate","WrathOfTheTigerAreaSlash","NewCamouflage",
            "HeroicChargeControlDebuff","GriefPreventerAlternate","SurpriseShot"};

        public BuffCatalog(RetailCatalog cat)
        {
            Catalog=cat;
            foreach(var t in cat.Types){List<RetailType> l;if(!byFolder.TryGetValue(t.Path??"",out l))byFolder[t.Path??""]=l=new List<RetailType>();l.Add(t);}
            foreach(var t in cat.TypesOf(BuffTemplateId))defs[t.Id]=Build(t);
        }
        public BuffDef Get(int id){BuffDef d;return defs.TryGetValue(id,out d)?d:null;}
        public BuffDef Find(string name){var t=Catalog.Find(name);return t==null?null:Get(t.Id);}
        public IReadOnlyList<RetailType> Folder(string path){List<RetailType> l;return byFolder.TryGetValue(path??"",out l)?(IReadOnlyList<RetailType>)l:new RetailType[0];}

        static double Num(RetailType t,string n,double def=0){try{return t.Float(n,def);}catch{return def;}}
        static int Int(RetailType t,string n,int def=0){try{return t.Int(n,def);}catch{return def;}}
        static int EnumVal(RetailType t,string n){RetailConst c;if(!t.TryConst(n,out c))return 0;try{return t.Enum(n).Value;}catch{try{return t.Int(n);}catch{return 0;}}}

        BuffDef Build(RetailType t)
        {
            var d=new BuffDef{Type=t,Id=t.Id,Name=t.Name};
            RetailConst c;
            d.Duration=Num(t,"Duration");
            d.HasOwnDuration=t.TryConst("Duration",out c)&&c.Owner.Id!=BuffTemplateId&&c.Owner.Is(BuffTemplateId)&&d.Duration>0;
            d.MaxStacks=Int(t,"MaxStacks",1);d.MaxPerOwnerOnTarget=Int(t,"MaxPerOwnerOnTarget",1);d.MaxOnTarget=Int(t,"MaxOnTarget");d.Level=Int(t,"Level",1);
            d.DestroyAfterDuration=t.Bool("DestroyAfterDuration",true);d.CanBeDispelled=t.Bool("CanBeDispelled");
            d.DestroyOnDamage=t.Bool("DestroyOnDamage");d.DamageThreshold=Num(t,"DamageTreshhold");
            d.ResistanceTypeFlag=EnumVal(t,"ResistanceTypeFlag");d.CCBarType=EnumVal(t,"CCBarType");
            d.IsTravel=t.Is("TravelBuff")||t.Is("Dash");
            d.UnHitable=UnHitableBuffs.Contains(t.Name);
            d.Immaterial=ImmaterialBuffs.Contains(t.Name);
            // CC flags (3.1): template lineage first, ResistanceTypeFlag as fallback (1 stun-like, 2 knockback, 128 fear)
            if(t.Is("Stun")||t.Is("Petrify")||t.Is("Frozen")||t.Is("FlyingStun"))d.CC=CCFlags.Hard;
            else if(t.Is("Immobilize")||t.Is("Knockback"))d.CC=CCFlags.MovementImpaired;
            else if(t.Is("Panic")||t.Is("SheepTrickDebuff"))d.CC=CCFlags.Interrupted;
            else if((d.ResistanceTypeFlag&1)!=0)d.CC=CCFlags.Hard;
            else if((d.ResistanceTypeFlag&2)!=0)d.CC=CCFlags.MovementImpaired;
            else if((d.ResistanceTypeFlag&128)!=0)d.CC=CCFlags.Interrupted;
            // Channeling ChannelOptions LockRotation (bit 1, Enums/ChannelOptions.enum.sjson): IsRotationImpaired on the holder for the buff's
            // life. v410 replays, holder ticks with the flag: LockRotation set 4,156/4,156 (SunriseTrance, WujuReform*, TidalWaveTrance,
            // KunjuBuff, WhirlwindBuff, PrismaticStrikeChannel, RetributionChannel, SkyStrikeCounter); clear 10/11,061 (other CC).
            if(t.Is("Channeling")&&(EnumVal(t,"ChannelOptions")&1)!=0)d.CC|=CCFlags.RotationImpaired;
            // CelestialSplit / CelestialRift (curve-travel buffs modelled in Movement.Displacement; EffectsGate still scores Buffs standalone):
            // the holder is IsMovementImpaired + IsInterrupted for the buff's life (v409+v410 CelestialSplit 3,089/3,089 ticks M and I,
            // ExtendedCelestialSplit 5,839/5,840 M and I, CelestialRift 271/271 M and I, never R).
            if(t.Is("CelestialSplit")||t.Is("CelestialRift"))d.CC|=CCFlags.MovementImpaired|CCFlags.Interrupted;
            // speed (1.2)
            d.SlowFactor=Num(t,"SlowFactor");
            SpeedMod bs;
            if(t.HasConst("MountSpeed"))d.Speed.Add(new SpeedMod{Stack=ModStack.Set,Value=Num(t,"MountSpeed"),Why="MountSpeed"});
            else if(BespokeSpeed.TryGetValue(t.Name,out bs))d.Speed.Add(bs);
            else{
                // Gradual buffs (v410 261124-053721, holder MovementSpeed per tick): GradualSlow starts at base x (1 - SlowFactor 1) = 0 and
                // climbs linearly to base at Duration (dur 1.0 on 3.9: +0.13 per 34 ms tick, 60/60 instances); GradualHaste starts at base x
                // (1 + applier HasteFactor) and falls linearly to base (Pearl 261130-052716 dur 1: 5.87 -> 4.19, -0.057 per tick; Jade Stealth
                // 1.5 s: 5.07 -> 3.9, -0.0265 per tick).
                d.Gradual=t.Is("GradualSlow")||t.Is("GradualHaste");
                if(t.Is("GradualSlow"))d.Speed.Add(new SpeedMod{Stack=ModStack.Multiplicative,FromSlowFactor=true,Why="GradualSlow"});
                if(t.Is("Slow"))d.Speed.Add(new SpeedMod{Stack=ModStack.Multiplicative,FromSlowFactor=true,Why="Slow"});
                else if(t.HasConst("MaxSlow")&&t.HasConst("SlowCurve")){
                    d.MaxSlow=Num(t,"MaxSlow");try{d.SlowCurve=t.Curve("SlowCurve");}catch{d.SlowCurve=null;}
                    if(d.MaxSlow>0)d.Speed.Add(new SpeedMod{Stack=ModStack.Multiplicative,FromSlowFactor=true,Why="SlowCurve"});
                }
                else if(t.HasConst("SlowFactor")&&!t.Is("GradualSlow"))d.Speed.Add(new SpeedMod{Stack=ModStack.Multiplicative,Value=1-Num(t,"SlowFactor"),Why="own SlowFactor"});
                double h=Num(t,"HasteFactor");
                bool curveHaste=t.Consts.Keys.Any(k=>k.EndsWith("HasteCurve"));
                bool childParam=t.Consts.Values.Any(k=>k.ValueType=="GameObjectTypeId"&&RefIsPanic(k));
                // curve-driven hastes (BurrowAlternate) keep the plateau value; the ramp is unknown
                if(h!=0&&!t.Is("SheepTrickDebuff")&&!childParam)d.Speed.Add(new SpeedMod{Stack=ModStack.MultiplicativeBaseAdd,Value=h,Why="HasteFactor"});
                if(t.Is("Panic")||t.Is("GradualHaste"))d.HasteFromApplier=true;
                if(t.HasConst("SpeedFactor"))d.Speed.Add(new SpeedMod{Stack=ModStack.Multiplicative,Value=Num(t,"SpeedFactor"),Why="SpeedFactor"});
            }
            // Ticks component (1094075288)
            d.HasTicks=t.Is("Ticks");
            if(d.HasTicks){
                d.TickCount=Int(t,"TickCount");var td=Num(t,"Duration");d.TickDuration=td;
                d.TickOnImpact=t.Bool("TickOnImpact");d.DestroyAfterTicks=t.Bool("DestroyAfterTicks");
                try{d.TickCurve=t.Curve("TickCurve");}catch{d.TickCurve=null;}
            }
            d.Damage=Num(t,"Damage");d.Healing=Num(t,"Healing");
            // Expiry at Duration also for DestroyAfterDuration=False buffs that no other mechanism owns (H1b). The v409+v410 survey of
            // every DestroyAfterDuration=False buff spawn (ClientReplays, data/replays-archive, Old\409): plain buffs end at their synced Duration or earlier, never
            // systematically later (RabbitFormBuff 18/18 at Duration, HealingWaveChannel 363 at / 12 early / 0 late, HealingPotionBuff
            // 724/287/0, GlacialPrism 552/78/26, MirrorImage 190/83/46, ThePrestige 35/17/43, FireStorm*Channel 492/98/0; the late ones
            // had their Duration extended after spawn). The flag is not "keep forever"; it marks buffs whose end another owner can decide
            // first. Excluded (their owner ends them): travel/dash buffs (Movement), RecastBuff (Cast windows), Channeling (the channel),
            // meter buffs (MaxFrost: Duration carries the meter maximum), Ticks with DestroyAfterTicks (the last tick).
            d.ExpireAtDuration=d.DestroyAfterDuration||!(d.IsTravel||t.Is("RecastBuff")||t.Is("Channeling")||t.HasConst("MaxFrost")||(d.HasTicks&&d.DestroyAfterTicks));
            return d;
        }

        // ---------------- applier lookup (data) ----------------
        Dictionary<int,List<RetailType>> refsTo;
        static int RefId(RetailConst c){try{return RetailValue.TypeId(c.Value);}catch{return 0;}}
        /// <summary>A constant naming a buff that carries this buff's HasteFactor (Panic; GradualHaste: Stealth / Camouflage / Deceit pass HasteFactor
        /// to their GradualHaste and do not haste themselves: v409 240724-051532 Stealth 2.4 s, 28/28 back at base speed once GradualHaste
        /// (GradualHasteDuration 1.5) ends).</summary>
        bool RefIsPanic(RetailConst c){RetailType r;int id=RefId(c);return id!=0&&id!=0&&Catalog.TryGet(id,out r)&&(r.Is("Panic")||r.Is("GradualHaste"));}
        /// <summary>Rows that name the given type in a GameObjectTypeId constant (own or inherited).</summary>
        public IReadOnlyList<RetailType> ReferencedBy(int typeId)
        {
            if(refsTo==null){
                refsTo=new Dictionary<int,List<RetailType>>();
                foreach(var o in Catalog.Types)foreach(var c in o.Consts.Values){
                    if(c.ValueType!="GameObjectTypeId")continue;int id=RefId(c);if(id==0||id==o.Id)continue;
                    List<RetailType> l;if(!refsTo.TryGetValue(id,out l))refsTo[id]=l=new List<RetailType>();if(!l.Contains(o))l.Add(o);
                }
            }
            List<RetailType> r;return refsTo.TryGetValue(typeId,out r)?(IReadOnlyList<RetailType>)r:new RetailType[0];
        }
        static string Kit(string path){if(string.IsNullOrEmpty(path))return "";var p=path.Split(new[]{'\\','/'});return p.Length>=2?p[0]+"\\"+p[1]:path;}
        /// <summary>Spell objects that apply this buff for the given AbilityType: rows naming the buff type (BuffType, SlowType, DebuffType,
        /// KnockbackType ...) in the ability's folder; else anywhere in the same champion kit (upgrades, battlerites).</summary>
        public List<RetailType> Appliers(int abilityTypeId,BuffDef def)
        {
            var res=new List<RetailType>();RetailType ab;
            if(!Catalog.TryGet(abilityTypeId,out ab))return res;
            var refs=ReferencedBy(def.Id);
            res.AddRange(refs.Where(o=>string.Equals(o.Path,ab.Path,StringComparison.OrdinalIgnoreCase)));
            if(res.Count==0&&ab.IsCharacterPath){var k=Kit(ab.Path);res.AddRange(refs.Where(o=>string.Equals(Kit(o.Path),k,StringComparison.OrdinalIgnoreCase)));}
            return res;
        }

        /// <summary>Constant names an applier uses for this buff's Duration, most specific first (B3).</summary>
        public static IEnumerable<string> DurationNames(BuffDef d)
        {
            var t=d.Type;
            foreach(var a in t.Ancestors){if(a.Id==BuffTemplateId)break;yield return a.Name+"Duration";}
            if(t.Is("Stun")||t.Is("FlyingStun"))yield return "StunDuration";
            if(t.Is("Immobilize")){yield return "RootDuration";yield return "ImmobilizeDuration";}
            if(t.Is("Panic")){yield return "PanicDuration";yield return "PanicBlockDuration";}
            if(t.Is("Slow")||t.Is("GradualSlow"))yield return "SlowDuration";
            if(d.Speed.Any(s=>s.Stack==ModStack.MultiplicativeBaseAdd&&s.Value>0)||t.Name.Contains("Spring")||t.Name.Contains("Haste"))yield return "HasteDuration";
            yield return "DebuffDuration";yield return "BuffDuration";
        }

        /// <summary>Spawned Duration for an application: the buff's own Duration when it declares one, else the applier's named constant.</summary>
        public double ResolveDuration(BuffDef d,RetailType applier,out string source)
        {
            if(d.HasOwnDuration||applier==null){source="own Duration";return d.Duration;}
            foreach(var n in DurationNames(d)){
                RetailConst c;
                if(applier.TryConst(n,out c)){double v=applier.Float(n);if(v>0){source=applier.Name+"."+n;return v;}}
            }
            source="own Duration (fallback)";return d.Duration;
        }

        /// <summary>Reapply behaviour predictor (B4/B5). Persistent appliers (areas, dashes, long-lived aura buffs) refresh in place;
        /// one-shot hits (projectiles, melee, short buffs, beams) replace. MaxPerOwnerOnTarget 0 means coexist.</summary>
        public ReapplyMode PredictReapply(BuffDef d,RetailType applier)
        {
            if(InPlaceBuffs.Contains(d.Name))return ReapplyMode.RefreshInPlace;
            if(applier!=null){
                if(applier.Is("AreaObject")||applier.Is("Dash"))return ReapplyMode.RefreshInPlace;
                if(applier.Is(BuffTemplateId)&&!applier.Is("Channeling")&&!applier.Is("Beam")&&applier.Float("Duration")>=1)return ReapplyMode.RefreshInPlace;
            }
            if(d.MaxPerOwnerOnTarget==0&&d.MaxOnTarget==0)return ReapplyMode.Coexist;
            return ReapplyMode.Replace;
        }
    }

    public enum BuffEventKind { Spawned, Removed, Refreshed, Tick }
    public enum RemoveReason { Expired, TicksDone, Replaced, Dispelled, TargetDied, External, DamageBreak }

    public struct BuffEvent
    {
        public BuffEventKind Kind; public BuffInstance Buff; public RemoveReason Reason; public int TickIndex; public BuffInstance ReplacedBy;
        public override string ToString(){return Kind+" "+Buff+(Kind==BuffEventKind.Removed?" "+Reason:"")+(Kind==BuffEventKind.Tick?" #"+TickIndex:"");}
    }

    public sealed class ApplyRequest
    {
        public BuffDef Def; public IEffectTarget Target; public object Owner; public int AbilityType;
        public RetailType Applier;                  // spell object that applies (for Duration constants and the reapply predictor)
        public double? Duration;                    // explicit (e.g. replay mirror); else resolved from data
        public double? SlowFactor;                  // Slow's synced SlowFactor; else const
        public double? HasteFactor;                 // applier-provided haste (SpringBuff, FigureSkating on GlacialPrism); else const
        public bool GradualHaste;                   // fade HasteFactor linearly over Duration (FigureSkating on GlacialPrism)
        public int? Stacks;
        public ReapplyMode? Mode;                   // override the predictor
    }

    public sealed class BuffInstance
    {
        static long next;
        public readonly long Id=System.Threading.Interlocked.Increment(ref next);
        public BuffDef Def; public IEffectTarget Target; public object Owner; public int AbilityType; public RetailType Applier;
        public double CreateTime;                   // world seconds (ServerCreateTime)
        public double Duration;                     // synced Duration (total seconds from CreateTime)
        public int Stacks=1; public double SlowFactor;
        public int TicksDone; public bool Alive=true; public object HostEntity;
        public double DamageTaken;                  // Buff state DamageTaken: health+shield lost by the target since spawn
        public readonly List<Modification> Mods=new List<Modification>();
        /// <summary>Gradual buffs: speed modifications with their full (age 0) value; Step fades them.</summary>
        public List<KeyValuePair<Modification,double>> GradualMods;
        public double Age(double now){return now-CreateTime;}
        public double Remaining(double now){return Duration-Age(now);}
        public override string ToString(){return Def.Name+"#"+Id;}

        public const double Eps=0.0005;
        /// <summary>DestroyAfterDuration rule (world clock).</summary>
        public bool DurationElapsed(double now){return Def.ExpireAtDuration&&Duration>0&&Age(now)>=Duration-Eps;}
        /// <summary>Ticks schedule: trigger time of tick k (0-based fire index) relative to CreateTime.</summary>
        public double TickTime(int k)
        {
            int n=Def.TickCount;if(n<=0)return double.PositiveInfinity;
            double d=Duration>0?Duration:Def.TickDuration;
            if(Def.TickOnImpact)return n<=1?0:k*d/(n-1);
            return (k+1)*d/n;
        }
        /// <summary>Progress through the Ticks curve at age a (identity for the linear curve every v410 DoT uses).</summary>
        public double TickClock(double a)
        {
            double d=Duration>0?Duration:Def.TickDuration;
            if(Def.TickCurve==null||d<=0||Def.TickCurve.Keys.Length<2)return a;
            double x=Math.Max(0,Math.Min(1,a/d));return Def.TickCurve.Evaluate(x)*d;
        }
    }

    /// <summary>All live buffs. One per world (or per test).</summary>
    public sealed class BuffSystem
    {
        public readonly BuffCatalog Catalog;
        readonly List<BuffInstance> live=new List<BuffInstance>();
        public IReadOnlyList<BuffInstance> Live{get{return live;}}
        /// <summary>Current world time (seconds). Set by Step; Apply uses it as CreateTime.</summary>
        public double Now;
        /// <summary>Gate/mirror mode: when false, Step reports Tick events but never removes buffs (removal comes from outside).</summary>
        public bool AutoExpire=true;
        public BuffSystem(BuffCatalog cat){Catalog=cat;}

        public IEnumerable<BuffInstance> On(IEffectTarget t){foreach(var b in live)if(b.Target==t)yield return b;}

        public BuffInstance Apply(ApplyRequest r,List<BuffEvent> events)
        {
            var d=r.Def;
            string src;double dur=r.Duration??Catalog.ResolveDuration(d,r.Applier,out src);
            var mode=r.Mode??Catalog.PredictReapply(d,r.Applier);
            var same=live.Where(b=>b.Def==d&&b.Target==r.Target&&Equals(b.Owner,r.Owner)).OrderBy(b=>b.CreateTime).ToList();
            if(same.Count>0&&mode==ReapplyMode.RefreshInPlace){
                var b=same[same.Count-1];
                b.Duration=b.Age(Now)+dur;                         // remaining time restored (B5): Duration' = Duration + elapsed
                if(events!=null)events.Add(new BuffEvent{Kind=BuffEventKind.Refreshed,Buff=b});
                return b;
            }
            int stacks=r.Stacks??1;
            if(same.Count>0&&r.Stacks==null&&d.MaxStacks!=1){int cap=d.MaxStacks>0?d.MaxStacks:int.MaxValue;stacks=Math.Min(cap,same[same.Count-1].Stacks+1);}
            var nb=new BuffInstance{Def=d,Target=r.Target,Owner=r.Owner,AbilityType=r.AbilityType,Applier=r.Applier,CreateTime=Now,Duration=dur,Stacks=stacks,
                SlowFactor=r.SlowFactor??d.SlowFactor};
            if(mode!=ReapplyMode.Coexist){
                if(d.MaxPerOwnerOnTarget>0)while(same.Count>=d.MaxPerOwnerOnTarget){Remove(same[0],RemoveReason.Replaced,events,nb);same.RemoveAt(0);}
                if(d.MaxOnTarget>0){var all=live.Where(b=>b.Def==d&&b.Target==r.Target).OrderBy(b=>b.CreateTime).ToList();while(all.Count>=d.MaxOnTarget){Remove(all[0],RemoveReason.Replaced,events,nb);all.RemoveAt(0);}}
            }
            live.Add(nb);
            AttachMods(nb,r);
            if(events!=null)events.Add(new BuffEvent{Kind=BuffEventKind.Spawned,Buff=nb});
            return nb;
        }

        /// <summary>Priority classes on MovementSpeed (measured, spec 1.2): additive-percent entries (MultiplicativeBaseAdd: haste, Ignite) fold
        /// before Multiplicative ones (Slow, SpeedFactor), independent of spawn order (Ignite+Slow on 4.1 = 2.76, not 2.66); Set (mount) first (Galopp haste adds on the mount speed).</summary>
        public static int SpeedPriority(ModStack s){return s==ModStack.Multiplicative?1:s==ModStack.Set?-1:0;}   // Set (mount) first, then MBA, then Multiplicative

        void AttachMods(BuffInstance b,ApplyRequest r)
        {
            var st=b.Target.Stats;
            foreach(var s in b.Def.Speed){
                double v=s.FromSlowFactor?1-b.SlowFactor:s.Value;
                if(s.Stack==ModStack.MultiplicativeBaseAdd&&r.HasteFactor.HasValue&&s.Why=="HasteFactor")v=r.HasteFactor.Value;
                var ms=st.Get(StatNames.MovementSpeed)??st.Float(StatNames.MovementSpeed,3.75,StatNames.MovementSpeedPrecision);
                b.Mods.Add(ms.Add(s.Stack,ModValue.Float(v),SpeedPriority(s.Stack),b));
            }
            double? hf=r.HasteFactor;
            if(hf==null&&b.Def.HasteFromApplier&&r.Applier!=null)foreach(var n in new[]{"HasteFactor","PanicHasteFactor","DebuffHasteFactor"})if(r.Applier.HasConst(n)){try{hf=r.Applier.Float(n);}catch{}break;}
            if(b.Def.Speed.Count==0&&hf.HasValue&&hf.Value!=0){
                var ms=st.Get(StatNames.MovementSpeed)??st.Float(StatNames.MovementSpeed,3.75,StatNames.MovementSpeedPrecision);
                b.Mods.Add(ms.Add(ModStack.MultiplicativeBaseAdd,ModValue.Float(hf.Value),0,b));
            }
            if(b.Def.Gradual||r.GradualHaste){b.GradualMods=new List<KeyValuePair<Modification,double>>();foreach(var m in b.Mods)if(m.State==StatNames.MovementSpeed&&(m.Stack==ModStack.Multiplicative||m.Stack==ModStack.MultiplicativeBaseAdd))b.GradualMods.Add(new KeyValuePair<Modification,double>(m,m.Value.F));}
            if((b.Def.CC&CCFlags.MovementImpaired)!=0)b.Mods.Add(st.Flag(StatNames.IsMovementImpaired).Add(ModStack.Set,ModValue.Bool(true),0,b));
            if((b.Def.CC&CCFlags.Interrupted)!=0)b.Mods.Add(st.Flag(StatNames.IsInterrupted).Add(ModStack.Set,ModValue.Bool(true),0,b));
            if((b.Def.CC&CCFlags.RotationImpaired)!=0)b.Mods.Add(st.Flag(StatNames.IsRotationImpaired).Add(ModStack.Set,ModValue.Bool(true),0,b));
        }

        /// <summary>Change the synced SlowFactor of a live Slow (updates its modification in place).</summary>
        public void SetSlowFactor(BuffInstance b,double f)
        {
            b.SlowFactor=f;
            for(int i=0;i<b.Def.Speed.Count&&i<b.Mods.Count;i++)if(b.Def.Speed[i].FromSlowFactor&&b.Mods[i].Live)b.Mods[i].Owner.Update(b.Mods[i],ModValue.Float(1-f));
        }

        public void Remove(BuffInstance b,RemoveReason why,List<BuffEvent> events,BuffInstance replacedBy=null)
        {
            if(!b.Alive)return;
            b.Alive=false;live.Remove(b);
            foreach(var m in b.Mods)if(m.Live)m.Owner.Remove(m);
            b.Mods.Clear();
            if(events!=null)events.Add(new BuffEvent{Kind=BuffEventKind.Removed,Buff=b,Reason=why,ReplacedBy=replacedBy});
        }
        /// <summary>Damage taken by target (health+shield lost): accumulates DamageTaken on its buffs and removes DestroyOnDamage buffs whose
        /// total reaches DamageTreshhold (any damage when 0). v410: SheepTrickDebuff (20) broke at 24/40/44/26 damage, survived 16 (3/3).
        /// With AutoExpire off the removal is only reported (mirror mode).</summary>
        public void OnDamage(IEffectTarget t,double amount,List<BuffEvent> events)
        {
            if(amount<=0)return;
            foreach(var b in live.Where(x=>x.Target==t).ToList()){
                b.DamageTaken+=amount;
                if(!b.Def.DestroyOnDamage||b.DamageTaken<b.Def.DamageThreshold-1e-6)continue;
                if(AutoExpire)Remove(b,RemoveReason.DamageBreak,events);
                else if(events!=null)events.Add(new BuffEvent{Kind=BuffEventKind.Removed,Buff=b,Reason=RemoveReason.DamageBreak});
            }
        }
        public void RemoveAllOn(IEffectTarget t,RemoveReason why,List<BuffEvent> events){foreach(var b in live.Where(x=>x.Target==t).ToList())Remove(b,why,events);}

        /// <summary>Advance to world time now; dt = this step's frame time (now_next - now). Emits Tick and expiry events.</summary>
        public void Step(double now,double dt,List<BuffEvent> events)
        {
            Now=now;
            foreach(var b in live.ToList()){
                if(!b.Alive)continue;
                if(b.GradualMods!=null&&b.Duration>0){
                    double frac=Math.Max(0,Math.Min(1,1-b.Age(now)/b.Duration));
                    foreach(var kv in b.GradualMods){if(!kv.Key.Live)continue;double neutral=kv.Key.Stack==ModStack.Multiplicative?1:0;kv.Key.Owner.Update(kv.Key,ModValue.Float(neutral+(kv.Value-neutral)*frac));}
                }
                bool ticksDone=false;
                if(b.Def.HasTicks&&b.Def.TickCount>0){
                    double ageNext=b.TickClock(b.Age(now)+dt);
                    while(b.TicksDone<b.Def.TickCount&&ageNext>=b.TickTime(b.TicksDone)-BuffInstance.Eps){
                        if(events!=null)events.Add(new BuffEvent{Kind=BuffEventKind.Tick,Buff=b,TickIndex=b.TicksDone});
                        b.TicksDone++;
                    }
                    ticksDone=b.Def.DestroyAfterTicks&&b.TicksDone>=b.Def.TickCount;
                }
                if(ticksDone||b.DurationElapsed(now)){
                    if(AutoExpire)Remove(b,ticksDone?RemoveReason.TicksDone:RemoveReason.Expired,events);
                    else if(events!=null)events.Add(new BuffEvent{Kind=BuffEventKind.Removed,Buff=b,Reason=ticksDone?RemoveReason.TicksDone:RemoveReason.Expired});
                }
            }
        }
    }
}
