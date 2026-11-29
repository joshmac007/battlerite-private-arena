using System;
using System.Collections.Generic;
using MathCore;
using Point=StockBakkoCombat.Point;

internal sealed partial class TeamArenaWorld {
    internal const int NoEscape=1569020024;
    internal sealed class DeadTrail {
        internal int Owner,Pulses;
        internal double Start,PulseStart;
        internal Vector2 Origin,Tip,Goal,Heading;
        internal bool Moving,HitOrb;
        internal readonly HashSet<int> Hit=new HashSet<int>();
    }
    readonly List<DeadTrail> deadTrails=new List<DeadTrail>();
    bool[] deadTravelling;
    double[] deadSlowEnd,deadSlowStart;
    internal bool InDeadRoots(int seat){return deadTravelling[seat];}
    internal event Action<DeadTrail,bool> DeadTrailPosition;
    internal event Action<DeadTrail> DeadTrailGone;
    internal event Action<DeadTrail,int,string,Vector2> DeadImpact;
    internal event Action<int,double> DeadSlowExtended;
    void ResetDeadRoots(){
        if(DeadTrailGone!=null)foreach(var trail in deadTrails)DeadTrailGone(trail);
        deadTrails.Clear();deadTravelling=new bool[teams.Length];
        deadSlowEnd=new double[teams.Length];deadSlowStart=new double[teams.Length];
    }
    void StartDeadRoots(int seat,int tick,Vector2 heading,double clock){
        var r=thornRules.Dead;
        if(!Vitals.TrySpendEnergy(seat,r.Cost))return;
        var pos=Movement.OriginForPeer(seat);
        var t=new DeadTrail{Owner=seat,Origin=pos,Tip=pos,Goal=Movement.TravelEndpoint(seat,pos+heading*(float)r.Reach),
            Moving=true,Heading=heading,Start=clock,PulseStart=priorRootClock};
        deadTravelling[seat]=true;deadTrails.Add(t);
        if(LeapStatus!=null)LeapStatus(seat,seat,r.Effect,r.Ability,LeapTicks(r.Travel),r.Travel,t.Goal,heading);
        if(DeadTrailPosition!=null)DeadTrailPosition(t,true);
    }
    static double LineDistance(Vector2 point,Vector2 start,Vector2 end){
        var line=end-start;float squared=line.LengthSquared();
        float u=squared>.000001f?Math.Max(0,Math.Min(1,Vector2.Dot(point-start,line)/squared)):0;
        return (point-start-line*u).Length();
    }
    void HitDeadLine(DeadTrail t,Vector2 from,int tick,bool pulse){
        var r=thornRules.Dead;
        double radius=pulse?r.TrailRadius:r.Width;
        int damage=pulse?r.TickDamage:r.Damage;
        for(int i=0;i<ids.Length;i++){
            if(teams[i]==teams[t.Owner] || !IsAlive(i) || Untargetable(i) || !pulse && t.Hit.Contains(i))continue;
            var pos=Movement.OriginForPeer(i);
            if(!pulse && Vector2.Dot(pos-t.Origin,t.Heading)<-Combat[i].Radius)continue;
            if(LineDistance(pos,from,t.Tip)>radius+Combat[i].Radius)continue;
            if(!pulse)t.Hit.Add(i);
            ApplyHit(t.Owner,i,damage,true,pulse?r.Trail:r.Effect);
            if(DeadImpact!=null)DeadImpact(t,i,pulse?r.PulseAsset:r.HitAsset,pos);
            if(!pulse || !IsAlive(i) || husks[i]!=null)continue;
            bool refresh=deadSlowEnd[i]>sunriseClock;
            deadSlowEnd[i]=sunriseClock+r.SlowTime;
            if(refresh){
                if(DeadSlowExtended!=null)DeadSlowExtended(i,deadSlowEnd[i]-deadSlowStart[i]);
            }else{
                deadSlowStart[i]=sunriseClock;
                if(AshkaStatus!=null)AshkaStatus(t.Owner,i,r.Snare,r.Ability,r.SlowTime,pos);
            }
        }
        if(Orb!=null && Orb.Health>0 && (pulse || !t.HitOrb) && LineDistance(Orb.Position,from,t.Tip)<=radius+bakko.RuneRadius){
            if(!pulse)t.HitOrb=true;
            DamageOrb(t.Owner,damage);
            if(DeadImpact!=null)DeadImpact(t,-1,pulse?r.PulseAsset:r.HitAsset,Orb.Position);
        }
    }
    internal double DeadSlow(int seat){return deadSlowEnd[seat]>sunriseClock?thornRules.Dead.Slow:0;}
    internal bool HasDeadSlowHistory(int seat){return deadSlowStart[seat]>0;}
    void AdvanceDeadRoots(int tick,double clock){
        var r=thornRules.Dead;
        for(int i=deadTrails.Count-1;i>=0;i--){
            var t=deadTrails[i];int seat=t.Owner;
            if(t.Moving){
                var before=t.Tip;double u=(clock-t.Start)/r.Travel;
                t.Tip=Movement.AdvanceFlight(seat,t.Origin,t.Goal,(float)r.Position.At(u));
                if(DeadTrailPosition!=null)DeadTrailPosition(t,false);
                HitDeadLine(t,before,tick,false);
                if(u>=1-.000001 || !IsAlive(seat)){
                    deadTravelling[seat]=false;t.Moving=false;
                    if(LeapStatusEnded!=null)LeapStatusEnded(r.Effect,seat);
                    if(IsAlive(seat) && Array.IndexOf(equippedRites[seat],r.NoEscape)>=0){
                        var b=thornRules.Burrow;
                        double duration=b.Duration+r.BurrowTimeChange+(Array.IndexOf(equippedRites[seat],b.Lurker)>=0?b.ExtraTime:0);
                        burrows[seat]=new BurrowState{Start=clock,End=clock+duration,SourceAbility=r.Ability,
                            Haste=1+b.Haste+(Array.IndexOf(equippedRites[seat],b.Subterranean)>=0?b.ExtraHaste:0)};
                        if(AshkaStatus!=null)AshkaStatus(seat,seat,b.Effect,r.Ability,duration,t.Tip);
                    }
                }
            }
            while(t.Pulses<r.Pulses && clock+.000001>=t.PulseStart+(t.Pulses+1)*r.TrailDuration/r.Pulses){
                t.Pulses++;HitDeadLine(t,t.Origin,tick,true);
            }
            if(t.Pulses==r.Pulses){
                if(DeadTrailGone!=null)DeadTrailGone(t);
                deadTrails.RemoveAt(i);
            }
        }
    }
    // Intersect the bolt's swept segment with the two caps and the strip joining them.
    double DeadTrailContact(ArenaBolt bolt,Point heading,double length,out DeadTrail hit){
        hit=null;double closest=double.PositiveInfinity;
        // Both original shots born inside the trail show their first movement step.
        // The destruction effect uses that step's position on the next snapshot.
        if(bolt.Prior+bolt.Travel<=0)return closest;
        var from=bolt.Position;
        var pos=ToNative(from);var direction=ToNative(heading);
        foreach(var t in deadTrails){
            if(teams[t.Owner]==teams[bolt.Source])continue;
            double radius=thornRules.Dead.BlockRadius;
            double distance=LineDistance(pos,t.Origin,t.Tip)<=radius?0:Math.Min(
                StockBakkoDefense.Contact(from,heading,length,radius,FromNative(t.Origin)),
                StockBakkoDefense.Contact(from,heading,length,radius,FromNative(t.Tip)));
            var line=t.Tip-t.Origin;float span=line.Length();
            if(span>.00001f){
                var axis=line*(1/span);var normal=new Vector2(-axis.Y,axis.X);
                double offset=Vector2.Dot(pos-t.Origin,normal),velocity=Vector2.Dot(direction,normal);
                if(Math.Abs(velocity)>.000001){
                    double entry=(Math.Sign(offset)*radius-offset)/velocity;
                    if(entry>=0 && entry<=length){
                        double u=Vector2.Dot(pos+direction*(float)entry-t.Origin,axis);
                        if(u>=0 && u<=span)distance=Math.Min(distance,entry);
                    }
                }
            }
            if(distance<closest){closest=distance;hit=t;}
        }
        return closest;
    }
}
