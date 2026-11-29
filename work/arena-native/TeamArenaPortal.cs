using System;
using System.Collections.Generic;
using Gameplay;
using MathCore;

internal sealed partial class TeamArenaWorld
{
    internal const int ShowdownRite=1506154007;
    internal sealed class PortalRules {
        internal int Ability,Throw,Area,Travel,Shield;
        internal double Cast,Post,Cooldown,PlacementRange,ThrowTime,Radius,Lifetime,InactiveTime;
        internal double Delay,Range,MinTime,MaxTime,ShieldValue,ShieldTime;
        internal static PortalRules Load(int hero,Func<int,string,float> value,Func<int,string,int> link){
            int a=link(hero,"Ability4"),shot=link(a,"CastObject"),area=link(shot,"PortalArea");
            int trip=link(area,"TeleportBuff"),shield=link(ShowdownRite,"BuffTypeShield");
            return new PortalRules{Ability=a,Throw=shot,Area=area,Travel=trip,Shield=shield,
                Cast=value(a,"CastTime"),Post=value(a,"PostCastTime"),Cooldown=value(a,"Cooldown"),
                PlacementRange=value(shot,"MaxRange"),ThrowTime=value(shot,"TimeUntilHitMax"),Radius=value(area,"Radius"),
                Lifetime=value(area,"Duration"),InactiveTime=value(area,"InactiveDuration"),Delay=value(trip,"PreWaitTime"),
                Range=value(trip,"MaxRange"),MinTime=value(trip,"MinDuration"),MaxTime=value(trip,"Duration"),
                ShieldValue=value(ShowdownRite,"ShieldValue"),ShieldTime=value(shield,"Duration")};
        }
    }
    internal sealed class PortalCast {
        internal bool Winding,Thrown,Open,Inactive;
        internal int Ready,Opened;
        internal double Started,Released,OpenedAt,NextEntry,PostUntil;
        internal Vector2 Origin,Position;
        internal readonly List<int> Visitors=new List<int>();
    }
    internal sealed class PortalTrip {
        internal int Owner;
        internal double Started,Seconds;
        internal bool Departed;
        internal Vector2 Origin,Destination,Heading;
    }
    internal PortalTrip[] PortalTrips;
    double[] portalShield,portalShieldUntil;
    internal event Action<int,int,int,bool> PortalFrame;
    internal event Action<int,int> PortalRemoved;
    void EmitPortal(int owner,int target,int kind,bool update){
        if(PortalFrame!=null)PortalFrame(owner,target,kind,update);
    }
    void RemovePortal(int target,int kind){if(PortalRemoved!=null)PortalRemoved(target,kind);}
    void ResetPortals(){
        if(Mirrors!=null && mirrorRules!=null){
            for(int i=0;i<Mirrors.Length;i++){
                if(Mirrors[i]!=null){
                    if(Mirrors[i].Portal.Thrown)RemovePortal(i,mirrorRules.Portal.Throw);
                    if(Mirrors[i].Portal.Open)RemovePortal(i,mirrorRules.Portal.Area);
                }
                if(PortalTrips[i]!=null)RemovePortal(i,mirrorRules.Portal.Travel);
                if(portalShield[i]>0 && LeapStatusEnded!=null)LeapStatusEnded(mirrorRules.Portal.Shield,i);
            }
        }
        PortalTrips=new PortalTrip[teams.Length];portalShield=new double[teams.Length];portalShieldUntil=new double[teams.Length];
    }
    internal bool InPortal(int seat){return PortalTrips!=null && PortalTrips[seat]!=null;}
    internal double PortalShield(int seat){return portalShield[seat];}
    double AbsorbPortalShield(int seat,double damage){
        if(portalShield[seat]<=0 || damage<=0)return damage;
        double absorbed=Math.Min(portalShield[seat],damage);portalShield[seat]-=absorbed;
        if(portalShield[seat]<=0 && LeapStatusEnded!=null)LeapStatusEnded(mirrorRules.Portal.Shield,seat);
        return damage-absorbed;
    }
    bool StartPortal(int seat,int tick,double start,NativeTrainingInput sample){
        var c=Mirrors[seat];var p=c.Portal;
        if((sample.Pressed&InputFlags.Ability4)==0 || (sample.Held&InputFlags.EX)!=0 || tick<p.Ready ||
           p.Winding || c.Flying || c.Prestige.Winding)return false;
        CancelCard(seat);c.Winding=false;p.Winding=true;p.Started=start;c.CardCount=(c.CardCount+1)%2048;
        return true;
    }
    void ReleasePortal(int seat,int tick,double clock){
        var c=Mirrors[seat];var p=c.Portal;var r=mirrorRules.Portal;
        if(!p.Winding || clock+.000001<p.Started+r.Cast)return;
        p.Winding=false;p.Thrown=true;p.Released=clock;p.PostUntil=clock+r.Post;p.Ready=tick+LeapTicks(r.Cooldown);
        p.Origin=Movement.OriginForPeer(seat);
        p.Position=Movement.TravelEndpoint(seat,p.Origin+c.Heading*(float)Math.Min(c.CursorRange,r.PlacementRange));
        EmitPortal(seat,seat,r.Throw,false);
    }
    void AdvancePortals(int tick,double clock){
        var r=mirrorRules.Portal;
        for(int i=0;i<teams.Length;i++){
            if(portalShield[i]>0 && (clock+.000001>=portalShieldUntil[i] || !IsAlive(i))){
                portalShield[i]=0;if(LeapStatusEnded!=null)LeapStatusEnded(r.Shield,i);
            }
            if(InPortal(i))MovePortalTraveler(i,clock);
        }
        for(int owner=0;owner<teams.Length;owner++){
            if(Mirrors[owner]==null)continue;
            var p=Mirrors[owner].Portal;
            if(p.Thrown && clock+.000001>=p.Released+r.ThrowTime){
                RemovePortal(owner,r.Throw);p.Thrown=false;p.Open=true;p.Opened=tick;p.OpenedAt=clock;
                p.Visitors.Clear();p.Inactive=false;EmitPortal(owner,owner,r.Area,false);
            }
            if(!p.Open || p.Opened==tick)continue;
            if(clock+.000001>=p.OpenedAt+r.Lifetime){RemovePortal(owner,r.Area);p.Open=false;continue;}
            if(p.Inactive){
                if(clock+.000001>=p.NextEntry){p.Inactive=false;EmitPortal(owner,owner,r.Area,true);}
                continue;
            }
            int next=-1;double nearest=double.PositiveInfinity;
            for(int seat=0;seat<teams.Length;seat++){
                if(teams[seat]!=teams[owner] || !IsAlive(seat) || Untargetable(seat) || p.Visitors.Contains(seat))continue;
                double distance=(Movement.OriginForPeer(seat)-p.Position).Length();
                if(distance<=r.Radius+Combat[seat].Radius && distance<nearest){nearest=distance;next=seat;}
            }
            if(next<0)continue;
            p.Visitors.Add(next);p.Inactive=true;p.NextEntry=clock+r.InactiveTime;
            EmitPortal(owner,owner,r.Area,true);
            PortalTrips[next]=new PortalTrip{Owner=owner,Started=clock,Origin=p.Position,Destination=p.Position,
                Heading=new Vector2(teams[next]==1?1:-1,0),Seconds=r.MaxTime};
            Movement.AdvanceFlight(next,p.Position,p.Position,1);
            EmitPortal(owner,next,r.Travel,false);
        }
    }
    void MovePortalTraveler(int seat,double clock){
        var trip=PortalTrips[seat];var r=mirrorRules.Portal;
        double age=clock-trip.Started;
        if(!trip.Departed && IsAlive(seat)){
            foreach(var sample in input[seat]){
                if(sample.Direction.LengthSquared()>.000001f && !float.IsInfinity(sample.Direction.LengthSquared()))trip.Heading=sample.Direction.Normalized;
                if(sample.HasAimLength && !float.IsInfinity(sample.AimLength) && !float.IsNaN(sample.AimLength))trip.Destination=Movement.TravelEndpoint(seat,trip.Origin+trip.Heading*
                    (float)Math.Max(0,Math.Min(r.Range,sample.AimLength)));
            }
            double distance=(trip.Destination-trip.Origin).Length();
            trip.Seconds=r.MinTime+(r.MaxTime-r.MinTime)*Math.Min(1,distance/r.Range);
            EmitPortal(trip.Owner,seat,r.Travel,true);
            trip.Departed=age+.000001>=r.Delay;
        }
        if(trip.Departed && IsAlive(seat))
            Movement.AdvanceFlight(seat,trip.Origin,trip.Destination,(float)((age-r.Delay)/trip.Seconds));
        if(IsAlive(seat) && age+.000001<r.Delay+trip.Seconds)return;
        PortalTrips[seat]=null;RemovePortal(seat,r.Travel);
        if(!IsAlive(seat) || Array.IndexOf(equippedRites[trip.Owner],ShowdownRite)<0)return;
        portalShield[seat]=r.ShieldValue;portalShieldUntil[seat]=clock+r.ShieldTime;
        if(AshkaStatus!=null)AshkaStatus(trip.Owner,seat,r.Shield,r.Ability,r.ShieldTime,Movement.OriginForPeer(seat));
    }
}
