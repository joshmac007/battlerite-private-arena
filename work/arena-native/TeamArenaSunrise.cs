using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Gameplay;
using MathCore;
using Point=StockBakkoCombat.Point;

internal sealed partial class TeamArenaWorld
{
    internal sealed class SunriseRules
    {
        public int Ability,Trance,Flight,Energy,Heal,Health;
        internal SwordRules Crescent;
        public double Windup,Duration,Cooldown,Delay,Travel,Post,Range,HealRadius,Speed,Body,MapRadius;
        public readonly Dictionary<ArenaChampion,float> PhysicsRadius=new Dictionary<ArenaChampion,float>();
        public static SunriseRules Load(string game){
            var rows=StockBakkoRules.ReadObjects(game,Path.Combine(game,@"Battlerite\Gameplay.go.bin"));
            Func<int,string,string,double> read=(id,group,name)=>double.Parse(StockBakkoRules.Find(rows,id,group,name),CultureInfo.InvariantCulture);
            Func<int,string,double> constant=(id,key)=>read(id,"Constants",key);
            int hero=(int)ArenaChampion.Sirius,ability=(int)constant(hero,"Ability4"),trance=(int)constant(ability,"CastObject");
            int fly=(int)constant(trance,"TriggerBuff");
            var rules=new SunriseRules{Ability=ability,Trance=trance,Flight=fly,Energy=(int)constant(trance,"EnergyGain"),
                Heal=(int)constant(fly,"HealAmount"),Health=(int)read(hero,"States","MaxHealth"),Windup=constant(ability,"CastTime"),
                Duration=constant(trance,"Duration"),Cooldown=constant(ability,"Cooldown"),Delay=constant(fly,"PreWaitTime"),
                Travel=constant(fly,"Duration"),Post=constant(fly,"PostWaitTime"),Range=constant(fly,"MaxRange"),
                HealRadius=constant(fly,"Radius"),Speed=read(hero,"States","MovementSpeed"),
                Body=read(hero,"States","SpellCollisionRadius"),MapRadius=read(hero,"States","MapCollisionRadius")};
            rules.Crescent=SwordRules.FromRetail(rows,ArenaChampion.Sirius);
            foreach(ArenaChampion champion in Enum.GetValues(typeof(ArenaChampion)))
                rules.PhysicsRadius[champion]=champion==ArenaChampion.Illaoi?.5f:(float)read((int)champion,"States","PhysicsCollisionRadius");
            return rules;
        }
    }
    internal sealed class SunriseCast
    {
        public int Start,Release,TranceEnd,Ready,Trigger,Depart,Land;
        public bool Winding,Active,Charged=true,Departed,AwaitingHeal;
        public Vector2 Aim=new Vector2(1,0),Origin,Destination;
        public float Range;
        public double Seconds,TriggerSeconds,RechargeAt;
        public void AimAt(NativeTrainingInput input,float limit){
            float length=input.Direction.Length();
            if(length>.0001f && !float.IsInfinity(length))Aim=input.Direction.Normalized;
            if(input.HasAimLength && !float.IsNaN(input.AimLength) && !float.IsInfinity(input.AimLength))
                Range=Math.Max(0,Math.Min(limit,input.AimLength));
        }
    }
    readonly SunriseRules sunriseRules;
    double sunriseClock;
    internal SunriseCast[] Sunrise {get;private set;}
    internal event Action<int,int,double,Vector2,Vector2> SunriseDestination;
    void CancelSunrise(int seat){
        var c=Sunrise[seat];if(c==null)return;
        c.Winding=false;
        if(c.Active && LeapStatusEnded!=null)LeapStatusEnded(sunriseRules.Trance,seat);
        c.Active=false;
    }
    void SunriseInput(int seat,int tick,NativeTrainingInput input){
        var c=Sunrise[seat];c.AimAt(input,(float)sunriseRules.Range);
        if((input.Pressed&InputFlags.Interrupt)!=0){if(!Leaps[seat].Locked(tick))CancelSunrise(seat);return;}
        if(c.Winding || c.Active || Leaps[seat].Locked(tick) || tick<c.Ready || (input.Pressed&InputFlags.Ability4)==0)return;
        if(Swords[seat].Winding || sunriseClock-1.0/ArenaRules.Hz+.000001<Swords[seat].PostUntil)return;
        c.Winding=true;c.Start=tick;c.Release=tick+LeapTicks(sunriseRules.Windup);
    }
    void AdvanceSunrise(int seat,int tick){
        var c=Sunrise[seat];var rules=sunriseRules;var leap=Leaps[seat];
        if(c.Winding && tick>=c.Release){
            c.Winding=false;c.Active=true;c.TranceEnd=tick+LeapTicks(rules.Duration);c.Ready=tick+LeapTicks(rules.Cooldown);
            if(AshkaStatus!=null)AshkaStatus(seat,seat,rules.Trance,rules.Ability,rules.Duration,Movement.OriginForPeer(seat));
        }
        if(c.Active && tick>=c.TranceEnd)CancelSunrise(seat);
        double age=sunriseClock-c.TriggerSeconds-rules.Delay;
        if(c.AwaitingHeal){
            if(age+.000001>=c.Seconds+rules.Post){
                c.AwaitingHeal=false;leap.Finish=tick;
                Movement.DisplaceTo(seat,c.Destination);
                SeparateSunriseLanding(seat,true);
                HealSunrise(seat,c.Destination);
                if(LeapStatusEnded!=null)LeapStatusEnded(rules.Flight,seat);
            }else SeparateSunriseLanding(seat,false);
        }
        if(!leap.Flying || age<-.000001)return;
        if(!c.Departed){
            c.Departed=true;c.Depart=tick;
            c.Destination=Movement.TravelEndpoint(seat,c.Origin+c.Aim*c.Range);
            c.Seconds=rules.Travel*(c.Destination-c.Origin).Length()/rules.Range;
            c.Land=tick+LeapTicks(Math.Max(0,c.Seconds-age));
            leap.Finish=tick+LeapTicks(Math.Max(0,c.Seconds+rules.Post-age));
            if(SunriseDestination!=null)SunriseDestination(seat,leap.Finish-tick,c.Seconds,c.Destination,c.Aim);
        }
        double t=c.Seconds<=0?1:Math.Max(0,Math.Min(1,age/c.Seconds));
        Movement.AdvanceFlight(seat,c.Origin,c.Destination,(float)(t*t*(3-2*t)));
        if(age+.000001<c.Seconds)return;
        c.Land=tick;leap.Flying=false;c.AwaitingHeal=true;
        SeparateSunriseLanding(seat,true);
    }
    void SeparateSunriseLanding(int seat,bool atEndpoint){
        // The retail traces displace both bodies on touchdown, then resolve the
        // remaining overlap during recovery. The fly status reapplies its endpoint on expiry.
        float share=atEndpoint?.25f:.75f;
        for(int other=0;other<teams.Length;other++){
            if(other==seat || !IsAlive(other) || Untargetable(other))continue;
            var center=Movement.OriginForPeer(seat);
            var body=Movement.OriginForPeer(other);
            var offset=center-body;
            float distance=offset.Length();
            float overlap=sunriseRules.PhysicsRadius[champions[seat]]+sunriseRules.PhysicsRadius[champions[other]]-distance;
            if(overlap<=0)continue;
            var direction=distance>.0001f?offset/distance:Sunrise[seat].Aim;
            var correction=direction*(overlap*share);
            Movement.DisplaceTo(seat,center+correction);
            Movement.DisplaceTo(other,body-correction);
        }
        foreach(var caster in Mirrors){
            if(caster==null || !caster.HasImage)continue;
            var center=Movement.OriginForPeer(seat);
            var offset=center-caster.ImagePosition;
            float distance=offset.Length();
            float overlap=sunriseRules.PhysicsRadius[champions[seat]]+mirrorRules.ImageRadius-distance;
            if(overlap<=0)continue;
            var direction=distance>.0001f?offset/distance:Sunrise[seat].Aim;
            float weight=mirrorRules.ImageMass/(1+mirrorRules.ImageMass);
            Movement.DisplaceTo(seat,center+direction*(overlap*Math.Min(1,2*share*weight)));
        }
    }
    void HealSunrise(int seat,Vector2 center){
        for(int ally=0;ally<teams.Length;ally++){
            if(teams[ally]!=teams[seat] || !IsAlive(ally))continue;
            var offset=Movement.OriginForPeer(ally)-center;float length=offset.Length();
            if(length<=sunriseRules.HealRadius+Combat[ally].Radius && (length<.0001f ||
                Movement.WallDistance(center,offset.Normalized,length)>=length-Combat[ally].Radius))Vitals.Heal(ally,sunriseRules.Heal);
        }
    }
    bool TriggerSunrise(int seat){
        var c=Sunrise[seat];if(c==null || !c.Active)return false;
        int tick=Match.LastTick;c.Active=false;c.Trigger=tick;c.Charged=true;c.TriggerSeconds=sunriseClock;c.Departed=false;
        if(LeapStatusEnded!=null)LeapStatusEnded(sunriseRules.Trance,seat);
        Vitals.GainEnergy(seat,sunriseRules.Energy);
        var leap=Leaps[seat];leap.Flying=true;c.Origin=Movement.OriginForPeer(seat);
        c.Destination=c.Origin+c.Aim*c.Range;c.Depart=tick+LeapTicks(sunriseRules.Delay);
        leap.Finish=c.Depart+LeapTicks(sunriseRules.Travel+sunriseRules.Post);
        if(LeapStatus!=null)LeapStatus(seat,seat,sunriseRules.Flight,sunriseRules.Ability,leap.Finish-tick,
            sunriseRules.Travel,c.Destination,c.Aim);
        return true;
    }
    StockBakkoDefense.Reflect ProbeSunrise(int seat,Point start,Point dir,double span,double radius){
        if(Sunrise[seat]==null || !Sunrise[seat].Active)return null;
        double along=StockBakkoDefense.Contact(start,dir,span,Combat[seat].Radius+radius,FromNative(Movement.OriginForPeer(seat)));
        return double.IsInfinity(along)?null:new StockBakkoDefense.Reflect{Peer=seat,Team=teams[seat],Along=along,Absorb=()=>TriggerSunrise(seat)};
    }
}
