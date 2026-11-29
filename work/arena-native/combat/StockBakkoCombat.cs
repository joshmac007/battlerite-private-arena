using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Record = System.Collections.Generic.Dictionary<string, object>;

// Read the retail asset's slot, cast-object and base-type references. The host
// below is independently implemented. Loading this asset does not load a server.
public sealed class StockBakkoRules
{
    public int WarAbility, WarObject, BloodAbility, BloodObject, MaxCharges;
    public int MaxHealth;
    public const int RuneSpawner=1033884664;
    public readonly int RuneType;
    public readonly double RuneHealth,RuneRadius,RuneDelay;
    public readonly double RunePhysicsRadius;
    public readonly int[] RuneEnergyReward=new int[4],RuneHealingReward=new int[4];
    public double RecoveryWindow;
    public sealed class LeapSkill {
        public int Ability,Object,Cost,Damage;
        public double Cast,Recovery,Cooldown,Range,Flight,Wait,Radius;
    }
    public readonly LeapSkill Leap,Stomp;
    public const int MammothStompRite=1649637372;
    public int ChargeAbility,ChargeObject,ChargeCost,ChargeDamage,ChargeAreaDamage;
    public double ChargeCast,ChargeCooldown,ChargeRange,ChargeDuration,ChargeRadius,ChargeGrab,ChargeOffset,
        ChargeAreaRadius,ChargeDelay,ChargeWait,ChargeStun,MammothStun,ChargePushRange,ChargePushDuration;
    public int LeapEnergy,LeapPush,LeapSlow,StompIncapacitate;
    public double LeapPushRange,LeapPushDuration,LeapSlowDuration,LeapSlowFactor,StompIncapacitateDuration;
    public int GuardAbility,GuardObject,DashAbility,DashObject,StunObject,CarryObject;
    public int SlamAbility,SlamObject,SlamCost,SlamPushObject,SlamSlowObject,SlamStunObject;
    public const int DizzyingDashRite=2052646879;
    public const int RagingRamRite=1945460476;
    public int RagingAbility,RagingObject;
    public double RagingCooldown,RagingRange;
    public int DizzyingSnare,DizzyingBonusDamage;
    public double DizzyingDuration,DizzyingFactor;
    public double SlamCast,SlamPost,SlamCooldown,SlamDuration,SlamRange,SlamRadius,SlamWait,SlamDamage;
    public double SlamPushRange,SlamPushDuration,SlamSlowDuration,SlamSlowFactor,SlamStun;
    public double GuardCast,GuardPost,GuardCooldown,GuardDuration,GuardAngle,GuardRadius,GuardStun,GuardTurn;
    public double DashCast,DashPost,DashCooldown,DashDuration,DashRange,DashRadius,DashOffset,DashStun,DashDamage,DashEnergy,DashImpactAngle;
    public double DashGrabRange;
    public double SpellRadius,MapRadius;
    public double WarMoveFraction,BloodMoveFraction,ChainReset;
    public int ShoutAbility,ShoutObject,ShoutShield,ShoutAmount,ShoutCost;
    public double ShoutCast,ShoutPost,ShoutCooldown,ShoutDuration,ShoutRadius;
    public double WarCast, WarPost, WarDamage, WarAngle, WarRange, WarEnergy, ChargesGained, BloodReduction;
    public double BloodCast, BloodPost, BloodDamage, BloodBonus, BloodRange, BloodSpeed, BloodRadius, BloodCooldown, BloodEnergy;

    public static StockBakkoRules Load(string game)
    {
        return Load(game,Path.Combine(game, @"Battlerite\Gameplay.go.bin"));
    }

    public static StockBakkoRules Load(string game,string gameplayFile)
    {
        return new StockBakkoRules(ReadObjects(game,gameplayFile));
    }

    internal static Dictionary<int,Record> ReadObjects(string game,string gameplayFile)
    {
        var shared = Assembly.LoadFrom(Path.Combine(game, @"Battlerite_Data\Managed\MergedShared.dll"));
        var decode = shared.GetType("StunShared.SJSONBinary", true).GetMethod("Decode");
        Record root;
        using (var reader = new BinaryReader(File.OpenRead(gameplayFile)))
            root = (Record)decode.Invoke(null, new object[]{reader});
        return ((List<object>)root["GameObjects"]).Cast<Record>().ToDictionary(r => Convert.ToInt32(r["Id"]));
    }

    internal static string Find(Dictionary<int, Record> objects, int id, string group, string key)
    {
        var record = objects[id];
        foreach (Record field in ((List<object>)record[group]).Cast<Record>())
            if ((string)field["Name"] == key) return (string)field["Value"];
        foreach (object parent in (List<object>)record["BaseTypes"]) {
            var found = Find(objects, Convert.ToInt32(parent), group, key);
            if (found != null) return found;
        }
        return null;
    }

    StockBakkoRules(Dictionary<int, Record> objects)
    {
        Func<int,string,double> number = (id,key) => double.Parse(Find(objects,id,"Constants",key), CultureInfo.InvariantCulture);
        RuneType=(int)number(RuneSpawner,"Rune");
        RuneHealth=double.Parse(Find(objects,RuneType,"States","Health"),CultureInfo.InvariantCulture);
        RuneRadius=double.Parse(Find(objects,RuneType,"States","SpellCollisionRadius"),CultureInfo.InvariantCulture);
        RunePhysicsRadius=double.Parse(Find(objects,RuneType,"States","PhysicsCollisionRadius"),CultureInfo.InvariantCulture);
        RuneDelay=number(RuneSpawner,"SpawnTime");
        for(int survivors=1;survivors<=3;survivors++){
            RuneEnergyReward[survivors]=(int)number(RuneType,"EnergyGain_"+survivors);
            RuneHealingReward[survivors]=(int)number(RuneType,"HealthGain_"+survivors);
        }
        const int bakko = 1422481252;
        RecoveryWindow=number(bakko,"MaxRecoveryHealth");
        Func<string,double> state=key=>double.Parse(Find(objects,bakko,"States",key),CultureInfo.InvariantCulture);
        MaxHealth=checked((int)state("MaxHealth"));SpellRadius=state("SpellCollisionRadius");MapRadius=state("MapCollisionRadius");
        WarAbility = (int)number(bakko,"Ability1"); BloodAbility = (int)number(bakko,"Ability2");
        Func<int,LeapSkill> leapSkill=ability=>{
            int effect=(int)number(ability,"CastObject");
            return new LeapSkill{Ability=ability,Object=effect,Cost=(int)number(ability,"EnergyCost"),
                Damage=(int)number(effect,"Damage"),Cast=number(ability,"CastTime"),Recovery=number(ability,"PostCastTime"),
                Cooldown=number(ability,"Cooldown"),Range=number(effect,"MaxRange"),Flight=number(effect,"Duration"),
                Wait=number(effect,"PostWaitTime"),Radius=number(effect,"Radius")};
        };
        Leap=leapSkill((int)number(bakko,"Ability3"));Stomp=leapSkill((int)number(Leap.Ability,"EXAbility"));
        ChargeAbility=(int)number(bakko,"Ability7");ChargeObject=(int)number(ChargeAbility,"CastObject");
        ChargeCost=(int)number(ChargeAbility,"EnergyCost");ChargeCast=number(ChargeAbility,"CastTime");
        ChargeCooldown=number(ChargeAbility,"Cooldown");ChargeRange=number(ChargeObject,"Range");
        ChargeDamage=(int)number(ChargeObject,"Damage");ChargeAreaDamage=(int)number(ChargeObject,"AreaDamage");
        ChargeAreaRadius=number(ChargeObject,"DamageRadius");ChargeDuration=number(ChargeObject,"Duration");
        ChargeRadius=number(ChargeObject,"Radius");ChargeGrab=number(ChargeObject,"GrabRange");
        ChargeOffset=number(ChargeObject,"TravelingCompanionOffset");ChargeWait=number(ChargeObject,"PostWaitTime");
        ChargeDelay=number(ChargeObject,"ImpactDelay");ChargeStun=number(ChargeObject,"DebuffDuration");
        MammothStun=number(MammothStompRite,"MammothStompDuration");
        ChargePushRange=number(ChargeObject,"KnockbackRange");ChargePushDuration=number(ChargeObject,"KnockbackDuration");
        LeapEnergy=(int)number(Leap.Object,"EnergyGain");LeapPush=(int)number(Leap.Object,"KnockbackType");
        LeapPushRange=number(Leap.Object,"KnockbackRange");LeapPushDuration=number(Leap.Object,"KnockbackDuration");
        LeapSlow=(int)number(Leap.Object,"SlowType");LeapSlowFactor=number(Leap.Object,"SlowFactor");
        LeapSlowDuration=number(Leap.Object,"SlowDuration");StompIncapacitate=(int)number(Stomp.Object,"BuffType");
        StompIncapacitateDuration=number(Stomp.Object,"BuffDuration");
        WarObject = (int)number(WarAbility,"CastObject"); BloodObject = (int)number(BloodAbility,"CastObject");
        MaxCharges = (int)number(bakko,"MaxRage");
        WarCast=number(WarAbility,"CastTime"); WarPost=number(WarAbility,"PostCastTime");
        WarDamage=number(WarObject,"Damage"); WarAngle=number(WarObject,"Angle"); WarRange=number(WarObject,"Radius");
        WarEnergy=number(WarObject,"EnergyGain"); ChargesGained=number(WarObject,"Rage");
        BloodReduction=number(WarObject,"CooldownReduction");
        BloodCast=number(BloodAbility,"CastTime"); BloodPost=number(BloodAbility,"PostCastTime");
        BloodDamage=number(BloodObject,"Damage"); BloodBonus=number(BloodObject,"BonusDamage");
        BloodRange=number(BloodObject,"Range"); BloodSpeed=number(BloodObject,"Speed");
        BloodRadius=double.Parse(Find(objects,BloodObject,"States","Radius"), CultureInfo.InvariantCulture);
        BloodCooldown=number(BloodAbility,"Cooldown"); BloodEnergy=number(BloodObject,"EnergyGain");
        WarMoveFraction=number(WarAbility,"MoveSpeedFractionCasting");
        BloodMoveFraction=number(BloodAbility,"MoveSpeedFractionCasting");
        ChainReset=number(WarAbility,"AbilityResetTime");
        ShoutAbility=(int)number(bakko,"Ability6");ShoutObject=(int)number(ShoutAbility,"CastObject");
        ShoutShield=(int)number(ShoutObject,"Shield");ShoutAmount=(int)number(ShoutShield,"ShieldAmount");
        ShoutCost=(int)number(ShoutAbility,"EnergyCost");ShoutCast=number(ShoutAbility,"CastTime");
        ShoutPost=number(ShoutAbility,"PostCastTime");ShoutCooldown=number(ShoutAbility,"Cooldown");
        ShoutDuration=number(ShoutShield,"Duration");ShoutRadius=number(ShoutObject,"Radius");
        GuardAbility=(int)number(bakko,"Ability4");DashAbility=(int)number(bakko,"Ability5");
        GuardObject=(int)number(GuardAbility,"CastObject");DashObject=(int)number(DashAbility,"CastObject");
        GuardCast=number(GuardAbility,"CastTime");GuardPost=number(GuardAbility,"PostCastTime");GuardCooldown=number(GuardAbility,"Cooldown");
        GuardAngle=number(GuardObject,"Angle");GuardDuration=number(GuardObject,"Duration");GuardTurn=number(GuardObject,"RotateSpeed");
        GuardStun=number(GuardObject,"DebuffDuration");GuardRadius=number(GuardObject,"Radius");
        DashCast=number(DashAbility,"CastTime");DashPost=number(DashAbility,"PostCastTime");DashCooldown=number(DashAbility,"Cooldown");
        DashDuration=number(DashObject,"Duration");DashRange=number(DashObject,"Range");DashRadius=number(DashObject,"Radius");
        DashGrabRange=number(DashObject,"GrabRange");
        DashStun=number(DashObject,"WallSlamDebuffDuration");DashOffset=number(DashObject,"TravellingCompanionOffset");
        DashEnergy=number(DashObject,"EnergyGain");DashDamage=number(DashObject,"Damage");DashImpactAngle=number(DashObject,"DestroyMinimumImpactAngle");
        DizzyingSnare=(int)number(DizzyingDashRite,"SnareType");
        DizzyingBonusDamage=(int)number(DizzyingDashRite,"BonusDamage");
        DizzyingDuration=number(DizzyingDashRite,"SnareDuration");
        DizzyingFactor=number(DizzyingDashRite,"SnareFactor");
        RagingAbility=(int)number(RagingRamRite,"RagingRamAbility");
        RagingObject=(int)number(RagingAbility,"CastObject");
        RagingCooldown=number(RagingAbility,"Cooldown");
        RagingRange=number(RagingObject,"Range");
        CarryObject=(int)number(DashObject,"DebuffType");StunObject=(int)number(GuardObject,"Debuff");
        SlamAbility=(int)number(DashAbility,"EXAbility");SlamObject=(int)number(SlamAbility,"CastObject");
        SlamCost=(int)number(SlamAbility,"EnergyCost");SlamCast=number(SlamAbility,"CastTime");
        SlamPost=number(SlamAbility,"PostCastTime");SlamCooldown=number(SlamAbility,"Cooldown");
        SlamRange=number(SlamObject,"Range");SlamRadius=number(SlamObject,"Radius");
        SlamDuration=number(SlamObject,"Duration");SlamWait=number(SlamObject,"PostWaitTime");
        SlamDamage=number(SlamObject,"Damage");SlamPushRange=number(SlamObject,"KnockbackRange");
        SlamPushDuration=number(SlamObject,"KnockbackDuration");SlamSlowDuration=number(SlamObject,"SlowDuration");
        SlamPushObject=(int)number(SlamObject,"WallSlamKnockbackType");SlamSlowObject=(int)number(SlamObject,"DebuffType");
        SlamSlowFactor=number(SlamSlowObject,"SlowFactor");SlamStun=number(SlamObject,"WallSlamDebuffDuration");
        SlamStunObject=(int)number(SlamObject,"WallSlamDebuffType");
    }

    public StockBakkoRules WithRagingRam()
    {
        var kit=(StockBakkoRules)MemberwiseClone();
        kit.DashAbility=RagingAbility;kit.DashObject=RagingObject;
        kit.DashRange=RagingRange;kit.DashCooldown=RagingCooldown;
        return kit;
    }
}

// One caster. The room supplies the current hostile bodies each simulation step.
public sealed class StockBakkoCombat
{
    public struct Point
    {
        public readonly double X, Y;
        public Point(double x,double y){X=x;Y=y;}
        public static Point operator -(Point a, Point b){return new Point(a.X-b.X,a.Y-b.Y);}
        public static Point operator +(Point a, Point b){return new Point(a.X+b.X,a.Y+b.Y);}
        public static Point operator *(Point a, double k){return new Point(a.X*k,a.Y*k);}
        public double Dot(Point b){return X*b.X+Y*b.Y;}
        public double Length {get{return Math.Sqrt(Dot(this));}}
    }
    public enum Slot {WarAxe, BloodAxe}
    public enum Stage {Windup, Release, Hit, Miss, Cancelled}
    public sealed class Target
    {
        public int Peer;
        public Point Position;
        public double Radius;
    }
    public Action<Slot,Stage,double> Report;
    public int Seat;
    public Action<Point,Point,int> BloodLaunched;
    public StockBakkoDefense.ShieldProbe ProbeShield;
    public Func<int,IList<Target>> HostilesFor;
    public Action<StockBakkoDefense.Reflect,double> BloodRedirected;
    public Action<int,int,int> ReflectedDamage;
    public Action<int,int> ReflectedEnergy;
    int projectileOwner;
    public Action<int?,double> BloodStopped;
    public Func<Point,Point,double,double> Terrain = (origin,heading,distance) => double.PositiveInfinity;
    public Action<int,Slot,double> ApplyDamage;
    public Func<int,bool> MeleeDenied;
    public void AddEnergy(int amount){if(amount>0)GainEnergy(amount);}
    public int Charges {get; private set;}
    double energy;
    public Func<int> ReadEnergy;
    public Action<int> AwardEnergy;
    public double Energy {get{return ReadEnergy==null?energy:ReadEnergy();}}
    void GainEnergy(double value)
    {
        if(AwardEnergy!=null) AwardEnergy(checked((int)value));
        else energy=Math.Min(100,energy+value);
    }
    public double BloodReady {get; private set;}
    readonly StockBakkoRules rules;
    Slot casting;
    Point aim, shot, shotAim;
    double release, recovery, clock, remaining, shotDamage,shotTravel;
    bool pending;
    public double MovementFraction {get{return pending?(casting==Slot.WarAxe?rules.WarMoveFraction:rules.BloodMoveFraction):1.0;}}
    public bool Busy {get{return pending || clock+1e-8<recovery;}}

    public StockBakkoCombat(StockBakkoRules values){rules=values;}
    void Emit(Slot slot,Stage stage,double value){if(Report!=null) Report(slot,stage,value);}
    public bool Press(Slot slot,Point direction)
    {
        double length=direction.Length;
        if(double.IsNaN(length) || double.IsInfinity(length) || length<1e-6 || pending ||
           clock+1e-8<recovery || (slot==Slot.BloodAxe && clock+1e-8<BloodReady)) return false;
        casting=slot; aim=direction*(1/length); pending=true;
        release=clock+(slot==Slot.WarAxe?rules.WarCast:rules.BloodCast);
        Emit(slot,Stage.Windup,release);
        return true;
    }
    public bool Cancel()
    {
        if(!pending) return false;
        pending=false;
        Emit(casting,Stage.Cancelled,clock);
        return true;
    }
    public void Advance(double now,Point caster,IList<Target> enemies)
    {
        if(now<clock || double.IsNaN(now) || double.IsInfinity(now))
            throw new ArgumentOutOfRangeException();
        double from=clock;
        clock=now;
        if(remaining>0) Fly(now-from,enemies);
        if(!pending || now+1e-8<release) return;
        pending=false;
        Emit(casting,Stage.Release,release);
        if(casting==Slot.WarAxe) {
            recovery=release+rules.WarPost;
            bool hitAny=false;
            foreach(var enemy in enemies) {
                if (!MeleeHit(caster,enemy) || (MeleeDenied!=null && MeleeDenied(enemy.Peer))) continue;
                Deal(enemy.Peer,casting,rules.WarDamage);
                hitAny=true;
            }
            if(hitAny) {
                Charges=Math.Min(rules.MaxCharges,Charges+(int)rules.ChargesGained);
                BloodReady=Math.Max(0,BloodReady-rules.BloodReduction);
                GainEnergy(rules.WarEnergy);
            } else Emit(casting,Stage.Miss,0);
        } else {
            recovery=release+rules.BloodPost;
            BloodReady=release+rules.BloodCooldown;
            shot=caster; shotAim=aim; remaining=rules.BloodRange;shotTravel=0;projectileOwner=Seat;
            shotDamage=rules.BloodDamage+rules.BloodBonus*Charges;
            if(BloodLaunched!=null) BloodLaunched(shot,shotAim,Charges);
            Charges=0;
            Fly(Math.Max(0,now-release),enemies);
        }
    }
    bool MeleeHit(Point caster,Target enemy)
    {
        return SectorHit(caster,aim,enemy.Position,enemy.Radius,rules.WarAngle,rules.WarRange,Terrain);
    }
    internal static bool SectorHit(Point caster,Point aim,Point target,double radius,double degrees,double range,Func<Point,Point,double,double> terrain)
    {
        Point delta=target-caster;
        double distance=delta.Length;
        Point toward=distance>.0001?delta*(1/distance):aim;
        // Sector against a circular body, including its curved edge and both
        // radial sides. Terrain takes contact ties.
        double angle=Math.Acos(Math.Max(-1,Math.Min(1,toward.Dot(aim))));
        double excess=Math.Max(0,angle-degrees*Math.PI/360);
        double along=Math.Max(0,Math.Min(range,distance*Math.Cos(excess)));
        double gapSquared=distance*distance+along*along-2*distance*along*Math.Cos(excess);
        return gapSquared<=radius*radius+1e-8 &&
            terrain(caster,toward,distance)>Math.Max(0,distance-radius);
    }
    void Deal(int peer,Slot slot,double damage)
    {
        if(ApplyDamage!=null) ApplyDamage(peer,slot,damage);
        Emit(slot,Stage.Hit,damage);
    }
    void Fly(double elapsed,IList<Target> enemies)
    {
        if(projectileOwner!=Seat && HostilesFor!=null)enemies=HostilesFor(projectileOwner);
        double span=Math.Min(remaining,elapsed*rules.BloodSpeed);
        double wall=Terrain(shot,shotAim,span);
        int firstPeer=-1;
        double firstContact=double.PositiveInfinity;
        foreach(var enemy in enemies) {
            Point offset=enemy.Position-shot;
            double forward=offset.Dot(shotAim), width=enemy.Radius+rules.BloodRadius;
            double discriminant=width*width-offset.Dot(offset)+forward*forward;
            if(discriminant<0) continue;
            double root=Math.Sqrt(discriminant);
            double enter=Math.Max(0,forward-root);
            if(forward+root>=0 && enter<=span+1e-8 && enter<wall && enter<firstContact) {
                firstPeer=enemy.Peer; firstContact=enter;
            }
        }
        var shield=ProbeShield==null?null:ProbeShield(projectileOwner,shot,shotAim,span,rules.BloodRadius);
        if(shield!=null && shield.Peer!=projectileOwner && shield.Along<wall && shield.Along<=firstContact) {
            remaining-=shield.Along;shotTravel+=shield.Along;
            if(shield.OnContact!=null)shield.OnContact();
            if(shield.Absorb!=null){
                shield.Absorb();remaining=0;
                if(BloodStopped!=null)BloodStopped(null,shotTravel/rules.BloodSpeed);
                return;
            }
            shot=shield.Start;shotAim=shield.Heading;projectileOwner=shield.Peer;
            if(BloodRedirected!=null)BloodRedirected(shield,shotTravel/rules.BloodSpeed);
            return;
        }
        if(firstPeer>=0) {
            shotTravel+=firstContact;
            if(BloodStopped!=null) BloodStopped(firstPeer,shotTravel/rules.BloodSpeed);
            remaining=0;
            if(projectileOwner==Seat){GainEnergy(rules.BloodEnergy);Deal(firstPeer,Slot.BloodAxe,shotDamage);}
            else {
                if(ReflectedDamage!=null)ReflectedDamage(projectileOwner,firstPeer,(int)shotDamage);
                if(ReflectedEnergy!=null)ReflectedEnergy(projectileOwner,(int)rules.BloodEnergy);
            }
            return;
        }
        double travel=Math.Min(wall,span);
        shotTravel+=travel;shot=shot+shotAim*travel;
        remaining=wall<=span?0:remaining-span;
        if(remaining<=1e-8) {
            remaining=0;
            if(BloodStopped!=null) BloodStopped(null,shotTravel/rules.BloodSpeed);
            Emit(Slot.BloodAxe,Stage.Miss,0);
        }
    }
}
