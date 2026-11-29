using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Point=StockBakkoCombat.Point;

internal sealed class StockAshkaRules
{
    internal class Fireball
    {
        public int Ability,Projectile,Damage,Gain,Healing;
        public double Cast,Cooldown,Recovery,MoveScale,Reset,Speed,Radius,Range,Forward,Side;
    }
    internal readonly Fireball[] Chain=new Fireball[2];
    internal readonly Fireball[] PureChain=new Fireball[2];
    internal const int BlazeRite=1936973851,MoltenCoreRite=654421428;
    internal Fireball Blaze;
    internal int BlazeBuff,BlazePush;
    internal double BlazeDuration,BlazePushRange,BlazePushDuration,BlazeMapRadius;
    internal sealed class StormSkill : Fireball
    {
        public int Channel,BoltCount;
        public double Duration,ChannelMoveScale,WindupRamp;
        public bool Mobile;
    }
    internal sealed class AreaSkill : Fireball
    {
        public int Area,Stun;
        public double Delay,StunDuration;
    }
    internal AreaSkill Flamestrike;
    internal const int WildfireRite=1057094168;
    internal const int HeatRite=97984982;
    internal const int FireWardRite=1357081579;
    internal int WardBuff;
    internal double WardAmount,WardDuration;
    internal StockBakkoRules.LeapSkill Searing,SearingFire,Fist;
    internal int FistLaunch,FistPush,FistSlow,FistGain;
    internal double FistLaunchDuration,FistPushDuration,FistPushRange,FistSlowFactor,FistSlowDuration,FistAngle,FistWallAngle;
    internal int PureBuff,PurePush;
    internal double PureDuration,PurePushRange,PurePushRadius,PurePushDuration;
    internal double MinFlightRange,MinFlightDuration;
    internal int FlightGain;
    internal StormSkill Storm,Wildfire,Heat,HeatWildfire;
    internal int Ignite,IgniteDamage,IgnitePulses,Push;
    internal double IgniteDuration,PushDuration,PushRange;
    internal int MaxHealth;
    internal double SpellRadius,MapRadius,MoveSpeed;
    internal static StockAshkaRules Load(string game)
    {
        var rows=StockBakkoRules.ReadObjects(game,Path.Combine(game,@"Battlerite\Gameplay.go.bin"));
        Func<int,string,string,double> read=(id,group,key)=>double.Parse(StockBakkoRules.Find(rows,id,group,key),CultureInfo.InvariantCulture);
        Func<int,string,double> constant=(id,key)=>read(id,"Constants",key);
        var rules=new StockAshkaRules { MaxHealth=(int)read(1,"States","MaxHealth"),
            SpellRadius=read(1,"States","SpellCollisionRadius"),MapRadius=read(1,"States","MapCollisionRadius"),
            MoveSpeed=read(1,"States","MovementSpeed") };
        Func<int,StockBakkoRules.LeapSkill> loadFlight=space=>{
            int travel=(int)constant(space,"CastObject");
            return new StockBakkoRules.LeapSkill{Ability=space,Object=travel,Cast=constant(space,"CastTime"),
            Recovery=constant(space,"PostCastTime"),Cooldown=constant(space,"Cooldown"),Cost=(int)constant(space,"EnergyCost"),
            Range=constant(travel,"MaxRange"),Radius=constant(travel,"Radius"),Flight=constant(travel,"Duration"),
            Wait=constant(travel,"PreWaitTime"),Damage=(int)constant(travel,"Damage")};};
        rules.Searing=loadFlight((int)constant(1,"Ability3"));
        int fist=(int)constant(1,"Ability5"),dash=(int)constant(fist,"CastObject");
        rules.Fist=new StockBakkoRules.LeapSkill{Ability=fist,Object=dash,Cast=constant(fist,"CastTime"),
            Cooldown=constant(fist,"Cooldown"),Recovery=constant(fist,"PostCastTime"),Range=constant(dash,"Range"),
            Flight=constant(dash,"Duration"),Radius=constant(dash,"Radius")};
        rules.FistLaunch=(int)constant(dash,"LaunchSpell");
        rules.FistLaunchDuration=constant(rules.FistLaunch,"Duration");
        rules.FistPush=(int)constant(dash,"KnockbackType");rules.FistSlow=(int)constant(dash,"SlowType");
        rules.FistPushRange=constant(dash,"KnockbackRange");rules.FistPushDuration=constant(dash,"KnockbackDuration");
        rules.FistGain=(int)constant(dash,"EnergyGain");rules.FistAngle=constant(dash,"Angle");
        rules.FistWallAngle=constant(dash,"DestroyMinimumImpactAngle");
        rules.FistSlowFactor=constant(dash,"SlowFactor");rules.FistSlowDuration=constant(dash,"SlowDuration");
        int strike=(int)constant(1,"Ability4"),area=(int)constant(strike,"CastObject");
        rules.Flamestrike=new AreaSkill{Ability=strike,Area=area,Cast=constant(strike,"CastTime"),
            Recovery=constant(strike,"PostCastTime"),Cooldown=constant(strike,"Cooldown"),
            MoveScale=constant(strike,"MoveSpeedFractionCasting"),Damage=(int)constant(area,"Damage"),
            Range=constant(area,"MaxRange"),Radius=constant(area,"Radius"),Gain=(int)constant(area,"EnergyGain"),
            Delay=constant(area,"TimeUntilHitMax"),Stun=(int)constant(area,"BuffType"),StunDuration=constant(area,"StunDuration")};
        if(constant(area,"TimeUntilHitMin")!=rules.Flamestrike.Delay)throw new InvalidDataException("Expected a fixed Flamestrike delay.");
        rules.SearingFire=loadFlight((int)constant(rules.Searing.Ability,"EXAbility"));
        rules.MinFlightRange=constant(rules.Searing.Object,"MinRange");rules.MinFlightDuration=constant(rules.Searing.Object,"MinDuration");
        rules.FlightGain=(int)constant(rules.Searing.Object,"EnergyGain");
        if((int)constant(rules.Searing.Object,"UpgradeFireWard")!=FireWardRite)throw new InvalidDataException("Unexpected Fire Ward upgrade.");
        rules.WardBuff=(int)constant(FireWardRite,"FireWardBuff");
        rules.WardAmount=constant(FireWardRite,"FireWardShieldAmount");
        rules.WardDuration=constant(rules.WardBuff,"Duration");
        int buff=rules.PureBuff=(int)constant(rules.SearingFire.Object,"BuffType");
        rules.PureDuration=constant(buff,"Duration");rules.PurePush=(int)constant(buff,"BuffType");
        rules.PurePushRange=constant(buff,"KnockbackRange");rules.PurePushRadius=constant(buff,"Radius");
        rules.PurePushDuration=constant(buff,"KnockbackDuration");
        Func<int,bool,Fireball> loadFireball=(ability,pure)=>{
            int projectile=(int)constant(ability,"CastObject");
            var offset=StockBakkoRules.Find(rows,projectile,"Constants","SpawnOffset").Split(' ');
            var skill=new Fireball{Ability=ability,Projectile=projectile,Cast=constant(ability,"CastTime"),
                Cooldown=constant(ability,"Cooldown"),Recovery=constant(ability,"PostCastTime"),
                Reset=constant(ability,"AbilityResetTime"),MoveScale=constant(ability,"MoveSpeedFractionCasting"),
                Damage=(int)constant(projectile,"Damage"),Gain=pure?0:(int)constant(projectile,"EnergyGain"),
                Healing=pure?(int)constant(projectile,"Healing"):0,
                Speed=constant(projectile,"Speed"),Radius=read(projectile,"States","SpellCollisionRadius"),
                Side=double.Parse(offset[0],CultureInfo.InvariantCulture),Forward=double.Parse(offset[1],CultureInfo.InvariantCulture)};
            skill.Range=constant(projectile,"Range")-skill.Forward;
            return skill;
        };
        rules.Chain[0]=loadFireball((int)constant(1,"Ability1"),false);
        rules.Blaze=loadFireball((int)constant(MoltenCoreRite,"BlazeAbility"),false);
        rules.BlazeBuff=(int)constant(MoltenCoreRite,"BlazeBuff");
        if(constant(BlazeRite,"BlazeBuff")!=rules.BlazeBuff || constant(BlazeRite,"BlazeAbility")!=rules.Blaze.Ability ||
           constant(dash,"UpgradeMoltenCore")!=MoltenCoreRite || constant(rules.Searing.Object,"UpgradeBlazeNew")!=BlazeRite)
            throw new InvalidDataException("Unexpected empowered Fireball definitions.");
        rules.BlazeDuration=constant(rules.BlazeBuff,"Duration");
        rules.BlazeMapRadius=read(rules.Blaze.Projectile,"States","MapCollisionRadius");
        rules.BlazePush=(int)constant(rules.Blaze.Projectile,"KnockbackType");
        rules.BlazePushRange=constant(rules.Blaze.Projectile,"KnockbackRange");
        rules.BlazePushDuration=constant(rules.Blaze.Projectile,"KnockbackDuration");
        rules.PureChain[0]=loadFireball((int)constant(buff,"Ability1"),true);
        rules.Chain[1]=loadFireball((int)constant(rules.Chain[0].Ability,"AbilityNext"),false);
        rules.PureChain[1]=loadFireball((int)constant(rules.PureChain[0].Ability,"AbilityNext"),true);
        if((int)constant(rules.Chain[1].Ability,"AbilityNext")!=rules.Chain[0].Ability ||
            (int)constant(rules.PureChain[1].Ability,"AbilityNext")!=0)throw new InvalidDataException("Unexpected Fireball chain.");
        Func<int,StormSkill> loadStorm=abilityId=>{
            int channel=(int)constant(abilityId,"CastObject");
            int missile=(int)constant(channel,"ProjectileType");
            var spawn=StockBakkoRules.Find(rows,missile,"Constants","SpawnOffset").Split(' ');
            double forward=double.Parse(spawn[1],CultureInfo.InvariantCulture);
            return new StormSkill{Ability=abilityId,Projectile=missile,Channel=channel,
                BoltCount=(int)constant(channel,"TickCount"),Duration=constant(channel,"Duration"),
                Mobile=bool.Parse(StockBakkoRules.Find(rows,abilityId,"Constants","CanMoveWhileCasting")),
                WindupRamp=constant(abilityId,"MoveSpeedFractionInDuration"),ChannelMoveScale=constant(channel,"SpeedFactor"),
                Cast=constant(abilityId,"CastTime"),Cooldown=constant(abilityId,"Cooldown"),Recovery=constant(abilityId,"PostCastTime"),
                MoveScale=constant(abilityId,"MoveSpeedFractionCasting"),Speed=constant(missile,"Speed"),
                Damage=(int)constant(missile,"Damage"),Gain=(int)constant(missile,"EnergyGain"),Radius=read(missile,"States","Radius"),
                Range=constant(missile,"Range")-forward,Forward=forward,Side=double.Parse(spawn[0],CultureInfo.InvariantCulture)};
        };
        rules.Storm=loadStorm((int)constant(1,"Ability2"));
        rules.Wildfire=loadStorm((int)constant(WildfireRite,"AbilityType1"));
        rules.Heat=loadStorm((int)constant(HeatRite,"AbilityType1"));
        rules.HeatWildfire=loadStorm((int)constant(HeatRite,"AbilityType2"));
        int bolt=rules.Storm.Projectile;
        if(rules.Wildfire.Projectile!=bolt || rules.Heat.Projectile!=bolt || rules.HeatWildfire.Projectile!=bolt)
            throw new InvalidDataException("Unexpected Fire Storm variant projectile.");
        rules.Ignite=(int)constant(bolt,"BuffType");rules.IgniteDuration=constant(rules.Ignite,"Duration");
        rules.IgniteDamage=(int)constant(rules.Ignite,"Damage");rules.IgnitePulses=(int)constant(rules.Ignite,"TickCount");
        rules.Push=(int)constant(bolt,"KnockbackType");rules.PushDuration=constant(bolt,"KnockbackDuration");rules.PushRange=constant(bolt,"KnockbackRange");
        return rules;
    }
}

internal sealed class StockAshkaCombat
{
    internal sealed class Flight
    {
        public StockAshkaRules.Fireball Skill;
        public int Source,Team,StartTick;
        public Point Start,Heading;
        public double Travel,PreviousTravel;
        public Point? WallPoint,WallNormal;
    }
    readonly StockAshkaRules rules;
    internal readonly StockAshkaRules.StormSkill Storm;
    readonly int owner,team;
    readonly List<Flight> flying=new List<Flight>();
    readonly int[] nextPhase=new int[3],resetAt=new int[3],primaryReady=new int[3];
    int blazeUntil;
    internal Action BlazeConsumed;
    internal void EmpowerFireball(int tick){blazeUntil=tick+Ticks(rules.BlazeDuration);}
    internal void ClearBlaze(int tick){
        bool active=tick<blazeUntil;
        blazeUntil=0;
        if(active && BlazeConsumed!=null)BlazeConsumed();
    }
    internal int BlazeReadyTick {get{return primaryReady[2];}}
    int castForm,pureUntil,releaseAt;
    int nextBolt,actionReady;
    enum CastKind { Primary, Storm, Strike }
    CastKind cast;
    double aimDistance;
    Point strikeCenter;
    int detonateAt;
    internal int StrikeReady {get;private set;}
    internal Action<Point,Point> AreaReleased;
    internal Action<int> AreaHit;
    internal bool Channeling {get;private set;}
    internal int StormReady {get;private set;}
    internal Action<bool> ChannelChanged;
    internal Action<int,int,Point> StormPush;
    internal Action<int,int,Point> BlazePush;
    Point heading;
    internal int Phase,StartTick,ReleaseTick,CastCount,ClientCastCounter;
    internal int ReadyTick {get{return primaryReady[0];}}
    internal int PureReadyTick {get{return primaryReady[1];}}
    internal void EnterPureFire(int tick){pureUntil=tick+Ticks(rules.PureDuration);}
    double ward;
    int wardUntil;
    internal Action WardBroken;
    internal void GrantWard(int tick){ward=rules.WardAmount;wardUntil=tick+Ticks(rules.WardDuration);}
    internal double WardRemaining(int tick){return tick<wardUntil?ward:0;}
    internal double AbsorbWard(int tick,double damage){
        double absorbed=Math.Min(WardRemaining(tick),damage);
        if(absorbed>0){
            ward-=absorbed;
            if(ward==0 && WardBroken!=null)WardBroken();
        }
        return damage-absorbed;
    }
    int Form(int tick){return tick<blazeUntil?2:tick<pureUntil?1:0;}
    StockAshkaRules.Fireball Primary(int form,int phase){return form==2?rules.Blaze:(form==1?rules.PureChain:rules.Chain)[phase];}
    internal void RecordCommand(){ClientCastCounter=(ClientCastCounter+1)%1024;}
    internal void RecordRelease(){CastCount=(CastCount+1)%1024;}
    // Measured v410 Fireball cast clocks advance 0.04 seconds per private 30 Hz tick.
    const double CastClockRate=1.2;
    // In the v410 empty-loadout cast the storm windup advances 0.036s per tick.
    double ClockRate {get{return cast==CastKind.Storm?1.08:CastClockRate;}}
    internal double CastElapsed(int tick){return (tick-StartTick+1)*ClockRate/30;}
    internal bool Winding;
    internal int SelectedPhase(int tick){int form=Form(tick);return Winding && cast==CastKind.Primary && castForm==form?Phase:tick>=resetAt[form]?0:nextPhase[form];}
    internal StockAshkaRules.Fireball SelectedPrimary(int tick){return Primary(Form(tick),SelectedPhase(tick));}
    internal StockAshkaRules.Fireball Skill {get{
        if(cast==CastKind.Strike)return rules.Flamestrike;
        return cast==CastKind.Storm?Storm:Primary(castForm,Phase);
    }}
    internal bool Post(int tick){return ReleaseTick>0 && !Winding && tick<ReleaseTick+Ticks(Skill.Recovery);}
    internal Action<Flight> Launched;
    internal Action<Flight,int?,double> Stopped;
    internal Action<Flight,StockBakkoDefense.Reflect,double> Redirected;
    internal Action<int,int,StockAshkaRules.Fireball> Impact;
    internal StockBakkoDefense.ShieldProbe Shields;
    internal Func<Point,Point,double,double> Terrain;
    internal delegate double WallProbe(Point start,Point heading,double span,out Point normal);
    internal WallProbe BlazeWall;
    internal StockAshkaCombat(StockAshkaRules rules,int owner,int team,bool wildfire=false,bool heat=false){
        this.rules=rules;this.owner=owner;this.team=team;
        Storm=heat?(wildfire?rules.HeatWildfire:rules.Heat):(wildfire?rules.Wildfire:rules.Storm);
    }
    internal float MovementFraction(int tick){
        if(Channeling){
            double factor=Storm.ChannelMoveScale;
            int age=tick-ReleaseTick;
            // Both archived Heat forms briefly retain the casting slowdown during recovery.
            // The first interval has full channel speed; the final two blend back to it.
            int recovery=Ticks(Storm.Recovery);
            if(Storm.Mobile && age>1 && age<recovery){
                double blend=Math.Max(0,1-(recovery-age)/2.0);
                factor*=Storm.MoveScale+(1-Storm.MoveScale)*blend;
            }
            return (float)factor;
        }
        if(!Winding)return 1f;
        if(cast!=CastKind.Storm || !Storm.Mobile || Storm.WindupRamp<=0)return (float)Skill.MoveScale;
        double progress=Math.Min(1,(tick-StartTick)/(30*Storm.WindupRamp));
        return (float)(1+(Storm.MoveScale-1)*progress);
    }
    static int Ticks(double t){return (int)Math.Ceiling(t*30-1e-8);}
    internal void Cancel(){
        Winding=false;
        if(Channeling){Channeling=false;if(ChannelChanged!=null)ChannelChanged(false);}
    }
    internal void Input(int tick,Point direction,bool cancel,bool pressed,bool storm=false,bool move=false,
                        bool strike=false,double? aimLength=null)
    {
        double length=direction.Length;
        if(length>1e-5 && !double.IsInfinity(length))heading=direction*(1/length);
        if(aimLength.HasValue && !double.IsNaN(aimLength.Value) && !double.IsInfinity(aimLength.Value))
            aimDistance=Math.Max(0,Math.Min(rules.Flamestrike.Range,aimLength.Value));
        if(cancel || move && Winding && (cast==CastKind.Strike || cast==CastKind.Storm && !Storm.Mobile)){Cancel();return;}
        int form=Form(tick);
        if((!pressed && !storm && !strike) || Winding || Channeling || tick<actionReady || heading.Length<.5)return;
        int ready=strike?StrikeReady:storm?StormReady:primaryReady[form];
        if(tick<ready)return;
        cast=strike?CastKind.Strike:storm?CastKind.Storm:CastKind.Primary;
        castForm=form;Phase=SelectedPhase(tick);
        Winding=true;StartTick=tick;releaseAt=tick+Ticks(Skill.Cast/ClockRate)-1;
        RecordCommand();
    }
    internal void Advance(int tick,Point origin,IList<StockThornCombat.Body> bodies)
    {
        if(Winding && tick>=releaseAt){
            RecordRelease();
            Winding=false;ReleaseTick=tick;actionReady=tick+Ticks(Skill.Recovery);
            if(cast==CastKind.Strike){
                StrikeReady=tick+Ticks(Skill.Cooldown);
                strikeCenter=origin+heading*aimDistance;
                detonateAt=tick+Ticks(rules.Flamestrike.Delay);
                if(AreaReleased!=null)AreaReleased(origin,strikeCenter);
            }else if(cast==CastKind.Storm){
                StormReady=tick+Ticks(Skill.Cooldown);
                Channeling=true;nextBolt=0;if(ChannelChanged!=null)ChannelChanged(true);
            }else{
                primaryReady[castForm]=tick+Ticks(Skill.Cooldown+Skill.Recovery);
                if(castForm!=2){nextPhase[castForm]=1-Phase;resetAt[castForm]=tick+Ticks(Skill.Cooldown+Skill.Reset);}
                Launch(tick,origin);
                if(castForm==2)ClearBlaze(tick);
            }
        }
        if(detonateAt!=0 && tick>=detonateAt){
            detonateAt=0;
            foreach(var body in bodies)
                if(body.Alive && body.Team!=team && (body.Position-strikeCenter).Length<=rules.Flamestrike.Radius+body.Radius && AreaHit!=null)
                    AreaHit(body.Peer);
        }
        if(Channeling){
            int age=tick-ReleaseTick;
            int duration=Ticks(Storm.Duration);
            int due=nextBolt==0?1:nextBolt*duration/(Storm.BoltCount-1)-1;
            if(nextBolt<Storm.BoltCount && age>=due){Launch(tick,origin);nextBolt++;}
            if(age>=duration-1){Channeling=false;if(ChannelChanged!=null)ChannelChanged(false);}
        }
        for(int i=flying.Count-1;i>=0;i--){
            var shot=flying[i];
            if(tick==shot.StartTick)continue;
            double limit=shot.Skill.Range-shot.PreviousTravel;
            double end=Math.Min(limit,(tick-shot.StartTick)*shot.Skill.Speed/30.0),span=end-shot.Travel;
            var start=shot.Start+shot.Heading*shot.Travel;
            Point normal=new Point();
            double wall=shot.Skill==rules.Blaze && BlazeWall!=null?BlazeWall(start,shot.Heading,span,out normal):Terrain(start,shot.Heading,span);
            double contact=double.PositiveInfinity;
            int victim=-1;
            foreach(var body in bodies){
                if(!body.Alive || body.Team==shot.Team || body.Peer==shot.Source)continue;
                var delta=body.Position-start;
                double along=delta.Dot(shot.Heading),width=body.Radius+shot.Skill.Radius;
                double det=width*width-delta.Dot(delta)+along*along;
                if(det<0)continue;
                double root=Math.Sqrt(det),distance=Math.Max(0,along-root);
                if(along+root>=0 && distance<=span+1e-8 && distance<wall &&
                   (distance<contact || distance==contact && body.Peer<victim)){victim=body.Peer;contact=distance;}
            }
            var guard=Shields==null?null:Shields(shot.Source,start,shot.Heading,span,shot.Skill.Radius);
            if(guard!=null && guard.Along<wall && guard.Along<=contact){
                if(guard.OnContact!=null)guard.OnContact();
            if(guard.Absorb!=null){
                    guard.Absorb();
                    if(Stopped!=null)Stopped(shot,null,(shot.PreviousTravel+shot.Travel+guard.Along)/shot.Skill.Speed);
                    flying.RemoveAt(i);continue;
                }
                double reflectSeconds=(tick-shot.StartTick)/30.0;
                shot.PreviousTravel+=shot.Travel+guard.Along;shot.Travel=0;shot.StartTick=tick;
                shot.Start=guard.Start;shot.Heading=guard.Heading;shot.Source=guard.Peer;shot.Team=guard.Team;
                if(Redirected!=null)Redirected(shot,guard,reflectSeconds);
                continue;
            }
            if(victim<0 && wall>span && end<limit){shot.Travel=end;continue;}
            if(victim<0 && wall<=span && normal.Length>.001){
                shot.WallPoint=start+shot.Heading*wall-normal*rules.BlazeMapRadius;shot.WallNormal=normal;
            }
            if(victim>=0 && Impact!=null)Impact(shot.Source,victim,shot.Skill);
            if(victim>=0 && shot.Skill==Storm && StormPush!=null)StormPush(shot.Source,victim,shot.Heading);
            if(victim>=0 && shot.Skill==rules.Blaze && BlazePush!=null)BlazePush(shot.Source,victim,shot.Heading);
            double distanceFlown=shot.PreviousTravel+shot.Travel+(victim>=0?contact:Math.Min(span,wall));
            if(Stopped!=null)Stopped(shot,victim>=0?(int?)victim:null,distanceFlown/shot.Skill.Speed);
            flying.RemoveAt(i);
        }
    }
    void Launch(int tick,Point origin){
        var right=new Point(heading.Y,-heading.X);
        var shot=new Flight{Skill=Skill,Source=owner,Team=team,StartTick=tick,Heading=heading,
            Start=origin+heading*Skill.Forward+right*Skill.Side};
        flying.Add(shot);if(Launched!=null)Launched(shot);
    }
}
