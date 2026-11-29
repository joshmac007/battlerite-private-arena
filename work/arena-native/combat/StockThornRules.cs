using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Record = System.Collections.Generic.Dictionary<string,object>;

public sealed class StockThornRules
{
    public const int Champion = 1463164578;
    public const int ParasiticStemsRite = 2096305174;
    public const int BranchOut = 1775607993;
    public class Attack
    {
        public int Ability, Effect, Damage, Cost, Gain, Healing, GripController;
        public double GripBlendDistance;
        public double Cast, Recovery, Cooldown, ChainTimeout, MoveScale;
        public double Reach, Width, Angle, Pull, MinOffset, Lifetime;
        public bool Line;
    }
    public readonly Attack[] Chain = new Attack[3];
    public readonly Attack[] ExtendedChain = new Attack[3];
    public sealed class Volley : Attack
    {
        public int Projectile,ShotCount,Debuff;
        public double Speed,Range,Radius,SpawnOffset,Duration;
    }
    public readonly Volley Dire,Barrage;
    public sealed class ClutchSkill : Attack {
        public int Knockback,Immobilize;
        public double GraspRadius,GraspDuration;
        public double Minimum,Range,Radius,PlacementRadius,Wait,Speed,Stop,Separation,SecondsPerUnit;
    }
    public readonly ClutchSkill Clutch;
    public const int WhiplashRite=366089384;
    public sealed class SpinSkill : Attack {
        public int Window,Slot,Pulses,Knockback,Barbs;
        public double WindowDuration,Radius,Duration,PushRange,PushDuration;
    }
    public readonly SpinSkill Whiplash;
    public sealed class RootSkill : Attack {
        public int Debuff,Pulses;
        public double Speed,Offset,Range,Radius,MapRadius,Shield,Duration,SapDamage,SapHealing,SapCooldown,MoveIn,MoveOut;
    }
    public const int SinisterSap=1884098191;
    public const int StranglingGrasp=1967360634;
    public const int CreepingRoots=1906802537;
    public readonly RootSkill Roots, LesserRoots;
    public sealed class HuskSkill : Attack {
        public int Buff,Acupuncture;
        public string ImpactAsset;
        public double Capacity,Duration,Radius,TriggerInterval,MissCooldown,RiteCooldown;
    }
    public readonly HuskSkill Husk;
    public sealed class BurrowSkill : Attack {
        public Attack Ascend;
        public int Flying,Lurker,Subterranean,ExtraEnergy;
        public double Duration,Ascent,Descent,Height,FlyTime,Radius,Haste,ExtraTime,ExtraHaste;
        internal TeamArenaWorld.RetailCurve DiveSpeed,RiseSpeed;
    }
    public readonly BurrowSkill Burrow;
    public sealed class NetworkSkill : Attack {
        public int AllyEffect,Flying;
        public double Before,Travel,After,Pickup,FlyTime,Height;
        internal TeamArenaWorld.RetailCurve Position;
    }
    public readonly NetworkSkill Network;
    public sealed class DeadRootsSkill : Attack {
        public int Trail,Snare,Pulses,TickDamage,NoEscape;
        public double Travel,TrailDuration,TrailRadius,Slow,SlowTime,BlockRadius,BurrowTimeChange,DescentChange;
        public string HitAsset,PulseAsset,BlockAsset;
        internal TeamArenaWorld.RetailCurve Position;
    }
    public readonly DeadRootsSkill Dead;
    public readonly HashSet<int> HuskTriggers = new HashSet<int>();
    public readonly double SpreadRadius;
    public RootSkill RootProjectile(int type){
        if(type==Roots.Effect)return Roots;
        return type==LesserRoots.Effect?LesserRoots:null;
    }
    public readonly int Barbs,BarbTicks,BarbDamage,BarbHeal;
    public readonly double StemsBonusDamage,StemsBonusHeal;
    public readonly double BarbDuration;
    public readonly int MaxHealth;
    public readonly double SpellRadius, MapRadius;
    public readonly int GripControl,GripKnockback;
    public readonly double GripBaseSeconds,GripSecondsPerUnit,GripBlendDistance,GripMaxRange;
    internal readonly Record GripDefinition;
    internal readonly string GripCurve,GripCurve2;

    public static StockThornRules Load(string game)
    {
        var asm=Assembly.LoadFrom(Path.Combine(game,@"Battlerite_Data\Managed\MergedShared.dll"));
        var decode=asm.GetType("StunShared.SJSONBinary").GetMethod("Decode");
        using(var reader=new BinaryReader(File.OpenRead(Path.Combine(game,@"Battlerite\Gameplay.go.bin")))) {
            var root=(Record)decode.Invoke(null,new object[]{reader});
            var rows=((List<object>)root["GameObjects"]).Cast<Record>().ToDictionary(r=>Convert.ToInt32(r["Id"]));
            return new StockThornRules(rows);
        }
    }
    static string Find(Dictionary<int,Record> rows,int id,string group,string key)
    {
        var record=rows[id];
        foreach(Record value in (List<object>)record[group])
            if((string)value["Name"]==key) return (string)value["Value"];
        foreach(object parent in (List<object>)record["BaseTypes"]) {
            var v=Find(rows,Convert.ToInt32(parent),group,key);
            if(v!=null)return v;
        }
        return null;
    }
    StockThornRules(Dictionary<int,Record> rows)
    {
        Func<int,string,string> raw=(id,key)=>Find(rows,id,"Constants",key);
        Func<int,string,double> number=(id,key)=>double.Parse(raw(id,key),CultureInfo.InvariantCulture);
        Func<string,double> state=key=>double.Parse(Find(rows,Champion,"States",key),CultureInfo.InvariantCulture);
        int burrow=(int)number(Champion,"Ability3"),underground=(int)number(burrow,"CastObject");
        int rise=(int)number(underground,"RecastAbility"),lurker=(int)number(underground,"UpgradeLurker"),
            subterranean=(int)number(underground,"UpgradeSubterranean");
        Burrow=new BurrowSkill{Ability=burrow,Effect=underground,Recovery=number(burrow,"PostCastTime"),Cooldown=number(burrow,"Cooldown"),
            Ascend=new Attack{Ability=rise,Effect=(int)number(rise,"CastObject"),Recovery=number(rise,"PostCastTime")},
            Duration=number(underground,"Duration"),Ascent=number(underground,"AscentDuration"),Descent=number(underground,"DescentDuration"),
            Haste=number(underground,"HasteFactor"),Radius=number(underground,"Radius"),Damage=(int)number(underground,"Damage"),
            Gain=(int)number(underground,"EnergyGain"),Flying=(int)number(underground,"DebuffType"),Height=number(underground,"DebuffHeight"),
            FlyTime=number(underground,"DebuffDuration"),Lurker=lurker,Subterranean=subterranean,ExtraTime=number(lurker,"BonusDuration"),
            ExtraHaste=number(subterranean,"BonusHasteFactor"),ExtraEnergy=(int)number(subterranean,"BonusEnergy"),
            DiveSpeed=new TeamArenaWorld.RetailCurve(rows[underground],raw(underground,"DescentHasteCurve")),
            RiseSpeed=new TeamArenaWorld.RetailCurve(rows[underground],raw(underground,"AscentHasteCurve"))};
        int network=(int)number(burrow,"EXAbility"),ride=(int)number(network,"CastObject"),allyRide=(int)number(ride,"BuffType");
        int travelParent=Convert.ToInt32(((List<object>)rows[ride]["BaseTypes"])[0]);
        Network=new NetworkSkill{Ability=network,Effect=ride,AllyEffect=allyRide,Cast=number(network,"CastTime"),
            Recovery=number(network,"PostCastTime"),Cost=(int)number(network,"EnergyCost"),Cooldown=number(network,"Cooldown"),
            Reach=number(ride,"MaxRange"),Before=number(ride,"PreWaitTime"),Travel=number(ride,"Duration"),
            After=number(ride,"PostWaitTime"),Pickup=number(ride,"PullRadius"),
            Damage=(int)number(ride,"Damage"),Width=number(ride,"DamageRadius"),Flying=(int)number(ride,"DebuffType"),
            FlyTime=number(ride,"DebuffDuration"),Height=number(ride,"DebuffHeight"),
            Position=new TeamArenaWorld.RetailCurve(rows[travelParent],raw(ride,"PositionCurve"))};
        int ultimate=(int)number(Champion,"Ability7"),travel=(int)number(ultimate,"CastObject"),trail=(int)number(travel,"AreaSpell");
        int noEscape=(int)number(travel,"UpgradeNoEscape");
        Dead=new DeadRootsSkill{Ability=ultimate,Effect=travel,Trail=trail,Cast=number(ultimate,"CastTime"),
            Cost=(int)number(ultimate,"EnergyCost"),Recovery=number(ultimate,"PostCastTime"),Cooldown=number(ultimate,"Cooldown"),
            Reach=number(travel,"MaxRange"),Travel=number(travel,"Duration"),Width=number(travel,"Radius"),Damage=(int)number(travel,"Damage"),
            TrailRadius=double.Parse(Find(rows,trail,"States","Radius"),CultureInfo.InvariantCulture),TickDamage=(int)number(trail,"Damage"),Pulses=(int)number(trail,"TickCount"),
            TrailDuration=number(trail,"Duration"),Snare=(int)number(trail,"DebuffType"),Slow=number(trail,"DebuffFactor"),
            SlowTime=number(trail,"DebuffDuration"),BlockRadius=number(trail,"ProjectileBlockRadius"),NoEscape=noEscape,
            BurrowTimeChange=number(noEscape,"DurationModifier"),DescentChange=number(noEscape,"DescentModifier"),
            Position=new TeamArenaWorld.RetailCurve(rows[travel],raw(travel,"PositionCurve")),
            HitAsset=raw(travel,"TargetImpactEffect"),PulseAsset=raw(trail,"ImpactEffect"),BlockAsset=raw(trail,"ProjectileDestroyEffect")};
        int huskAbility=(int)number(Champion,"Ability6"),single=(int)number(huskAbility,"CastObject");
        int shell=(int)number(single,"ApplyBuffType"),rite=(int)number(shell,"UpgradeAcupuncture");
        Husk=new HuskSkill{Ability=huskAbility,Effect=single,Buff=shell,Acupuncture=rite,
            Reach=number(single,"MaxRange"),Capacity=number(shell,"ShieldAmount"),Duration=number(shell,"Duration"),
            Damage=(int)number(shell,"Damage"),Radius=number(shell,"Radius"),TriggerInterval=number(shell,"MinimumTriggerTime"),
            ImpactAsset=raw(shell,"ImpactEffect"),Cost=(int)number(huskAbility,"EnergyCost"),Recovery=number(huskAbility,"PostCastTime"),
            Cooldown=number(huskAbility,"Cooldown"),MissCooldown=number(huskAbility,"MissCooldown"),RiteCooldown=number(rite,"CooldownReduction")};
        var children=rows.SelectMany(r=>((List<object>)r.Value["BaseTypes"]).Select(b=>new{Parent=Convert.ToInt32(b),Child=r.Key})).ToLookup(e=>e.Parent,e=>e.Child);
        var pending=new Queue<int>(rows.Where(r=>(string)r.Value["Name"]=="Melee" || (string)r.Value["Name"]=="Projectile").Select(r=>r.Key));
        while(pending.Count>0){
            int parent=pending.Dequeue();
            if(HuskTriggers.Add(parent))foreach(int child in children[parent])pending.Enqueue(child);
        }
        MaxHealth=(int)state("MaxHealth");SpellRadius=state("SpellCollisionRadius");MapRadius=state("MapCollisionRadius");
        foreach(var chain in new[]{Chain,ExtendedChain}){
            int first=chain==Chain?(int)number(Champion,"Ability1"):(int)number(BranchOut,"ExtendedAbility");
            int ability=first;
            for(int i=0;i<chain.Length;i++) {
                int effect=(int)number(ability,"CastObject");
                string[] damage=raw(effect,"DamageList").Split('|');
                int control=(int)number(effect,"DebuffType");
                var a=new Attack{Ability=ability,Effect=effect,Damage=int.Parse(damage[2+i*2],CultureInfo.InvariantCulture),
                    Cost=(int)number(ability,"EnergyCost"),Gain=(int)number(effect,"EnergyGain"),Healing=(int)number(effect,"Healing"),
                    Cast=number(ability,"CastTime"),Recovery=number(ability,"PostCastTime"),Cooldown=number(ability,"Cooldown"),
                    ChainTimeout=number(ability,"AbilityResetTime"),MoveScale=number(ability,"MoveSpeedFractionCasting"),
                    Reach=number(effect,"Range"),Angle=number(effect,"Angle"),Pull=number(effect,"MaxPull"),
                    MinOffset=number(control,"MinOffset"),Lifetime=number(effect,"MeleeLifeTime"),Line=bool.Parse(raw(effect,"UseLineCollision"))};
                if(a.Line)a.Width=number(effect,"Width");
                a.GripController=control;
                a.GripBlendDistance=number(control,"MaxLerpRange");
                if(chain==ExtendedChain && a.Line)a.Damage+=(int)number(BranchOut,"BonusDamage");
                chain[i]=a;
                ability=(int)number(ability,"AbilityNext");
            }
            if(ability!=first)throw new InvalidDataException("Incomplete Thorn primary chain.");
        }
        int secondary=(int)number(Champion,"Ability2");
        GripControl=(int)number(Chain[2].Effect,"DebuffType");
        GripKnockback=(int)number(GripControl,"KnockbackType");
        GripBaseSeconds=number(GripControl,"KnockbackBaseDuration");
        GripSecondsPerUnit=number(GripControl,"KnockbackDurationPerDistance");
        GripBlendDistance=number(GripControl,"MaxLerpRange");
        GripMaxRange=number(GripControl,"KnockbackRange");
        GripDefinition=rows[GripKnockback];
        GripCurve=raw(GripKnockback,"ForceCurve");GripCurve2=raw(GripKnockback,"ForceCurve2");
        Func<int,Volley> volley=id=>{
            int channel=(int)number(id,"CastObject"),shot=(int)number(channel,"ProjectileType");
            double offset=double.Parse(raw(shot,"SpawnOffset").Split(' ')[1],CultureInfo.InvariantCulture);
            return new Volley{Ability=id,Effect=channel,Projectile=shot,Damage=(int)number(shot,"Damage"),
                Gain=(int)number(shot,"EnergyGain"),Cost=(int)number(id,"EnergyCost"),Cast=number(id,"CastTime"),
                Cooldown=number(id,"Cooldown"),Recovery=number(channel,"ChannelPostCast"),Duration=number(channel,"Duration"),
                MoveScale=number(id,"MoveSpeedFractionCasting"),ShotCount=(int)number(channel,"TickCount"),
                Debuff=(int)number(shot,"DebuffType"),Speed=number(shot,"Speed"),Range=number(shot,"Range")-offset,
                SpawnOffset=offset,Radius=double.Parse(Find(rows,shot,"States","Radius"),CultureInfo.InvariantCulture)};
        };
        Dire=volley(secondary);Barrage=volley((int)number(secondary,"EXAbility"));
        int clutchAbility=(int)number(Champion,"Ability4");
        int hand=(int)number(clutchAbility,"CastObject");
        Clutch=new ClutchSkill{Ability=clutchAbility,Effect=hand,Cast=number(clutchAbility,"CastTime"),
            Recovery=number(clutchAbility,"PostCastTime"),Cooldown=number(clutchAbility,"Cooldown"),
            MoveScale=number(clutchAbility,"MoveSpeedFractionCasting"),Gain=(int)number(hand,"EnergyGain"),
            Damage=(int)number(hand,"Damage"),Minimum=number(hand,"MinRange"),Range=number(hand,"Range"),
            Radius=number(hand,"Radius"),PlacementRadius=number(hand,"PlacementRadius"),Wait=number(hand,"PreWaitTime"),
            Speed=number(hand,"Speed"),Stop=number(hand,"DespawnRange"),Separation=number(hand,"IntededDistance"),
            Knockback=(int)number(hand,"KnockbackType"),SecondsPerUnit=number(hand,"KnockbackDurationPerRange")};
        if((int)number(hand,"UpgradeStranglingGrasp")!=StranglingGrasp)throw new InvalidDataException("Unknown Clutch upgrade");
        Clutch.Immobilize=(int)number(StranglingGrasp,"DebuffType");
        Clutch.GraspRadius=number(StranglingGrasp,"Radius");
        Clutch.GraspDuration=number(StranglingGrasp,"RootDuration");
        int whip=(int)number(WhiplashRite,"RecastAbility"),spin=(int)number(whip,"CastObject");
        Whiplash=new SpinSkill{Ability=whip,Effect=spin,Cast=number(whip,"CastTime"),Recovery=number(whip,"PostCastTime"),
            Cooldown=number(whip,"Cooldown"),MoveScale=number(whip,"MoveSpeedFractionCasting"),
            Window=(int)number(WhiplashRite,"RecastBuff"),Slot=(int)number(WhiplashRite,"RecastSlotId"),
            WindowDuration=number(WhiplashRite,"RecastDuration"),Damage=(int)number(spin,"Damage"),Radius=number(spin,"Radius"),
            Pulses=(int)number(spin,"TickCount"),Duration=number(spin,"Duration"),Knockback=(int)number(spin,"KnockbackType"),
            Barbs=(int)number(spin,"DebuffType"),PushRange=number(spin,"KnockbackRange"),PushDuration=number(spin,"KnockbackDuration")};
        int rootAbility=(int)number(Champion,"Ability5"),rootShot=(int)number(rootAbility,"CastObject");
        Func<int,RootSkill> rootSkill=projectile=>{
            int entangle=(int)number(projectile,"DebuffType");
            double forward=double.Parse(raw(projectile,"SpawnOffset").Split(' ')[1],CultureInfo.InvariantCulture);
            return new RootSkill{Ability=rootAbility,Effect=projectile,Debuff=entangle,Cast=number(rootAbility,"CastTime"),
                Recovery=number(rootAbility,"PostCastTime"),Cooldown=number(rootAbility,"Cooldown"),MoveScale=number(rootAbility,"MoveSpeedFractionCasting"),
                MoveIn=number(rootAbility,"MoveSpeedFractionInDuration"),MoveOut=number(rootAbility,"MoveSpeedFractionOutDuration"),
                Speed=number(projectile,"Speed"),Range=number(projectile,"Range")-forward,Offset=forward,
                Radius=double.Parse(Find(rows,projectile,"States","Radius"),CultureInfo.InvariantCulture),
                MapRadius=double.Parse(Find(rows,projectile,"States","MapCollisionRadius"),CultureInfo.InvariantCulture),
                Damage=(int)number(projectile,"Damage"),Gain=(int)number(projectile,"EnergyGain"),Shield=number(entangle,"ShieldAmount"),
                Duration=number(entangle,"Duration"),Pulses=(int)number(entangle,"TickCount"),Healing=(int)number(entangle,"Healing"),
                SapDamage=number(SinisterSap,"Damage"),SapHealing=number(SinisterSap,"BonusHealing"),SapCooldown=number(SinisterSap,"CooldownReduction")};
        };
        Roots=rootSkill(rootShot);
        LesserRoots=rootSkill((int)number(CreepingRoots,"ProjectileType"));
        SpreadRadius=number(CreepingRoots,"Radius");
        Barbs=Dire.Debuff;
        BarbDuration=number(Barbs,"Duration");BarbTicks=(int)number(Barbs,"TickCount");
        BarbDamage=(int)number(Barbs,"Damage");BarbHeal=(int)number(Barbs,"Healing");
        if((int)number(Barbs,"UpgradeParasiticStems")!=ParasiticStemsRite)throw new InvalidDataException("Unknown Barbs upgrade.");
        StemsBonusDamage=number(ParasiticStemsRite,"BonusDamage");
        StemsBonusHeal=number(ParasiticStemsRite,"BonusHealing");
        if(Dire.ShotCount!=2 || Barrage.ShotCount!=4 || Barrage.Debuff!=Barbs || BarbTicks!=4 || Dire.Cost!=0 || number(Barbs,"MaxStacks")!=1)
            throw new InvalidDataException("Unknown Thorn volley.");
        if((int)number(Chain[2].Ability,"AbilityNext")!=Chain[0].Ability || Chain.Any(a=>a.Cost!=0))throw new InvalidDataException("Unknown Thorn primary chain.");
    }
}
