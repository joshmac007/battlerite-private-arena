using System;
using System.Collections.Generic;
using Point=StockBakkoCombat.Point;

public sealed partial class StockThornCombat
{
    public sealed class Flight
    {
        public int Id,LaunchedAt;
        public StockThornRules.Volley Skill;
        public Point Start,Heading;
        internal double Travel,PriorTravel;
        internal int Source,Team,SegmentStart;
    }
    sealed class Barb {public int Applied,Done,Source;}
    public StockBakkoDefense.ShieldProbe ProbeShield;
    public Action<int,StockBakkoDefense.Reflect,double> DireRedirected;
    public Action<int,int> RedirectEnergy;
    public Func<int,bool> HasParasiticStems;
    public Action<int,int,int,int> VolleyHit; // source, target, projectile type, damage
    public Func<int,bool> CanAfford,SpendEnergy;
    readonly List<Flight> flying=new List<Flight>();
    readonly Dictionary<int,Barb> barbs=new Dictionary<int,Barb>();
    internal bool RemoveBarbs(int target,out int source){
        Barb status;
        if(!barbs.TryGetValue(target,out status)){source=-1;return false;}
        source=status.Source;barbs.Remove(target);return true;
    }
    StockThornRules.Volley volley;
    bool channeling;
    public StockThornRules.Volley CurrentVolley {get{return volley;}}
    int volleyReady,channelAt,shotsSent,shotId;

    public int VolleyReadyTick {get{return volleyReady;}}
    public Action<int> ChannelStarted;
    public Action<int> ChannelStopped;
    public Action<Flight> Launched;
    public Action<int,int?,double> Stopped;
    public Action<int,int,StockThornRules.Attack> BarbsApplied; // source, target, originating volley
    public Action<int,int,double> DrainDamage; // effective source, target, amount
    public Action<int,double> DrainHeal;
    internal void ApplyBarbs(int source,int target,int tick,StockThornRules.Attack origin){
        barbs[target]=new Barb{Applied=tick,Source=source};
        if(BarbsApplied!=null)BarbsApplied(source,target,origin);
    }
    public bool PressDire(int tick,Point direction,bool ex=false)
    {
        var skill=ex?rules.Barrage:rules.Dire;
        if(winding || channeling || tick<nextAllowed || tick<volleyReady ||
           (skill.Cost>0 && (CanAfford==null || !CanAfford(skill.Cost))) || !Aim(direction))return false;
        aimedCast=null;volley=skill;winding=true;released=false;StartTick=tick;releaseAt=tick+Ticks(skill.Cast);
        CastCount=(CastCount+1)%2048;return true;
    }
    void BeginChannel(int tick)
    {
        winding=false;
        if(volley.Cost>0 && (SpendEnergy==null || !SpendEnergy(volley.Cost))){released=false;return;}
        released=true;ReleaseTick=releaseAt;
        channeling=true;channelAt=tick;shotsSent=0;
        volleyReady=tick+Ticks(volley.Cooldown);
        nextAllowed=tick+Ticks(volley.Duration+volley.Recovery);
        if(ChannelStarted!=null)ChannelStarted(tick);
    }
    void AdvanceDire(int tick,Point origin,IList<Body> bodies)
    {
        if(channeling) {
            int age=tick-channelAt;
            // Original EX casts at 2266, 10743 and 14599 emitted at +1,+9,+19,+29.
            int duration=Ticks(volley.Duration);
            int nextShot=shotsSent==0?1:duration*shotsSent/(volley.ShotCount-1)-1;
            if(shotsSent<volley.ShotCount && age>=nextShot) {
                var shot=new Flight{Id=++shotId,Skill=volley,LaunchedAt=tick,SegmentStart=tick,Team=team,Source=owner,
                    Start=origin+aim*volley.SpawnOffset,Heading=aim};
                flying.Add(shot);shotsSent++;
                if(Launched!=null)Launched(shot);
            }
            if(shotsSent==volley.ShotCount) {
                channeling=false;
                if(ChannelStopped!=null)ChannelStopped(tick);
            }
        }
        for(int i=flying.Count-1;i>=0;i--) {
            var shot=flying[i];
            double end=Math.Min(shot.Skill.Range-shot.PriorTravel,(tick-shot.SegmentStart)*shot.Skill.Speed/30);
            double span=end-shot.Travel;
            var originOfSegment=shot.Start+shot.Heading*shot.Travel;
            double wall=Terrain(originOfSegment,shot.Heading,span);
            int victim=-1;double nearest=double.PositiveInfinity;
            foreach(var b in bodies) {
                if(!b.Alive || b.Team==shot.Team || b.Peer==shot.Source)continue;
                Point offset=b.Position-originOfSegment;
                double along=offset.Dot(shot.Heading);
                double width=shot.Skill.Radius+b.Radius;
                double det=width*width-offset.Dot(offset)+along*along;
                if(det<0)continue;
                double root=Math.Sqrt(det),enter=Math.Max(0,along-root);
                if(along+root<0 || enter>span+1e-8 || enter>=wall || enter>nearest || (enter==nearest && b.Peer>=victim))continue;
                victim=b.Peer;nearest=enter;
            }
            var guard=ProbeShield==null?null:ProbeShield(shot.Source,originOfSegment,shot.Heading,span,shot.Skill.Radius);
            if(guard!=null && guard.Peer!=shot.Source && guard.Along<wall && guard.Along<=nearest) {
                if(guard.OnContact!=null)guard.OnContact();
            if(guard.Absorb!=null){
                    guard.Absorb();
                    if(Stopped!=null)Stopped(shot.Id,null,(shot.PriorTravel+shot.Travel+guard.Along)/shot.Skill.Speed);
                    flying.RemoveAt(i);continue;
                }
                shot.PriorTravel+=shot.Travel+guard.Along;shot.Travel=0;shot.SegmentStart=tick;
                shot.Start=guard.Start;shot.Heading=guard.Heading;shot.Source=guard.Peer;shot.Team=guard.Team;
                if(DireRedirected!=null)DireRedirected(shot.Id,guard,shot.PriorTravel/shot.Skill.Speed);
                continue;
            }
            if(victim>=0) {
                if(VolleyHit!=null)VolleyHit(shot.Source,victim,shot.Skill.Projectile,shot.Skill.Damage);
                else if(shot.Source==owner && Damage!=null)Damage(victim,shot.Skill.Damage);
                if(shot.Source!=owner){if(RedirectEnergy!=null)RedirectEnergy(shot.Source,shot.Skill.Gain);}
                else if(GainEnergy!=null)GainEnergy(shot.Skill.Gain);
                ApplyBarbs(shot.Source,victim,tick,shot.Skill);
            } else if(wall>span && end<shot.Skill.Range-shot.PriorTravel) {shot.Travel=end;continue;}
            double travel=shot.PriorTravel+shot.Travel+(victim<0?Math.Min(span,wall):nearest);
            if(Stopped!=null)Stopped(shot.Id,victim<0?(int?)null:victim,travel/shot.Skill.Speed);
            flying.RemoveAt(i);
        }
        if(barbs.Count==0)return;
        foreach(var target in new List<int>(barbs.Keys)) {
            var status=barbs[target];
            bool alive=false;
            foreach(var b in bodies)if(b.Peer==target && b.Alive){alive=true;break;}
            if(!alive){barbs.Remove(target);continue;}
            int count=Math.Min(rules.BarbTicks,(tick-status.Applied)*rules.BarbTicks/Ticks(rules.BarbDuration));
            if(count<=status.Done)continue;
            bool stems=HasParasiticStems!=null && HasParasiticStems(status.Source);
            double fraction=(double)(count-status.Done)/rules.BarbTicks;
            double damage=(rules.BarbDamage+(stems?rules.StemsBonusDamage:0))*fraction;
            double healing=(rules.BarbHeal+(stems?rules.StemsBonusHeal:0))*fraction;
            if(DrainDamage!=null)DrainDamage(status.Source,target,damage);
            if(DrainHeal!=null)DrainHeal(status.Source,healing);
            status.Done=count;
            if(count==rules.BarbTicks)barbs.Remove(target);
        }
    }
}
