using System;
using System.Collections.Generic;
using Point=StockBakkoCombat.Point;

public sealed class StockBakkoDefense
{
    public enum Slot {Bulwark,ShieldDash,ShieldSlam}
    public struct Body {public int Peer,Team;public bool Alive;public double Radius;public Point Position;}
    public sealed class Reflect {
        public Action Absorb;
        public Action OnContact;
        public int Peer,Team;
        public double Along;
        public Point Start,Heading;
    }
    public delegate Reflect ShieldProbe(int source,Point start,Point heading,double span,double radius);
    public sealed class Status {
        public int Type,SourceAbility,Target,Tick,DurationTicks;
        public Point Endpoint;
        public double DurationSeconds;
    }
    readonly StockBakkoRules r;
    readonly int owner,team;
    int guardReady,dashReady,releaseAt,recoveryUntil,until,lastTick,companion=-1;
    bool winding,guard,dashing;
    bool slamHit;
    Point aim,heading,origin,lastOrigin;
    public StockBakkoDefense(StockBakkoRules rules,int owner,int team,bool dizzyingDash=false)
    {r=rules;this.owner=owner;this.team=team;DizzyingDashEquipped=dizzyingDash;}
    public Slot Current {get;private set;}
    public int StartTick {get;private set;}
    public int ReleaseTick {get;private set;}
    public bool Winding {get{return winding;}}
    public bool Busy {get{return winding||guard||dashing;}}
    public bool BlocksOtherCasts(int tick){return Busy||tick<recoveryUntil;}
    public int GuardReadyTick {get{return guardReady;}}
    public int DashReadyTick {get{return dashReady;}}
    public int DashAbility {get{return r.DashAbility;}}
    public int DashObject {get{return r.DashObject;}}
    public bool Guarding{get{return guard;}}
    public bool Dashing{get{return dashing;}}
    public int Companion{get{return companion;}}
    public int Ability{get{return Current==Slot.Bulwark?r.GuardAbility:Current==Slot.ShieldSlam?r.SlamAbility:r.DashAbility;}}
    int TravelObject{get{return Current==Slot.ShieldSlam?r.SlamObject:r.DashObject;}}
    public Func<bool> CanPaySlam,PaySlam;
    public Action<int,int,Point,Point> PushTarget;
    public bool PresentPost(int tick){return !winding && tick<recoveryUntil;}
    public Point Direction{get{return heading;}}
    public Func<Point,Point,double,double> Terrain=(p,h,d)=>double.PositiveInfinity;
    public Func<int,Point,Point> Move;
    public Action<Status> SpawnStatus;
    public Action<int,int> StopStatus; // type, target peer
    public Action<int,int> Stun; // target peer, exclusive until tick
    public Action<int,int> Damage;
    public bool DizzyingDashEquipped {get;private set;}
    public Action<int,int> SnareOnRelease;
    public Func<int,bool> MeleeDenied;
    public Action<int> GainEnergy;
    public Action<int> MeleeNegated;


    static int T(double s){return (int)Math.Ceiling(s*30-1e-7);}
    static bool Good(Point p){return p.Length>1e-6 && !double.IsNaN(p.Length) && !double.IsInfinity(p.Length);}
    // Distance from the release position on each of 15 simulation steps in the
    // original Mount Araz recording 250728-063437, release 3033. Both installed
    // builds reference PositionCurve 7fc7a29504de4b54a44ada4229e4629c.
    static readonly double[] dashDistance = {
        0, .6400, 1.2554, 1.8394, 2.3848, 2.8837, 3.3288, 3.7128,
        4.0296, 4.2803, 4.4722, 4.6124, 4.7080, 4.7664, 4.7945, 4.8
    };
    static double DashProgress(double fraction)
    {
        double index=Math.Max(0,Math.Min(1,fraction))*(dashDistance.Length-1);
        int first=(int)index;
        int next=Math.Min(first+1,dashDistance.Length-1);
        double distance=dashDistance[first]+(dashDistance[next]-dashDistance[first])*(index-first);
        return distance/dashDistance[dashDistance.Length-1];
    }
    public void Aim(Point dir){if(Good(dir))aim=dir*(1/dir.Length);}
    public bool Press(int tick,Slot slot,Point dir)
    {
        if(!Good(dir)||tick<(slot==Slot.Bulwark?guardReady:dashReady))return false;
        if(dashing || (slot==Slot.Bulwark && (guard||winding)) ||
           (slot!=Slot.Bulwark && (winding||tick<recoveryUntil) && !guard))return false;
        if(slot==Slot.ShieldSlam && (CanPaySlam==null || !CanPaySlam()))return false;
        if(guard)Cancel(tick);
        Current=slot;Aim(dir);heading=aim;StartTick=tick;winding=true;recoveryUntil=tick;
        releaseAt=tick+T(slot==Slot.Bulwark?r.GuardCast:slot==Slot.ShieldSlam?r.SlamCast:r.DashCast);return true;
    }
    public void Cancel(int tick)
    {
        if(guard && StopStatus!=null)StopStatus(r.GuardObject,owner);
        if(dashing && StopStatus!=null)StopStatus(TravelObject,owner);
        if(companion>=0 && StopStatus!=null)StopStatus(r.CarryObject,companion);
        winding=false;guard=false;dashing=false;slamHit=false;companion=-1;recoveryUntil=Math.Min(tick,recoveryUntil);
    }
    void StatusAt(int tick,int type,int target,int duration,Point endpoint)
    {
        if(SpawnStatus!=null)SpawnStatus(new Status{Type=type,Target=target,Tick=tick,DurationTicks=duration,
            DurationSeconds=type==r.StunObject?(Current==Slot.Bulwark?r.GuardStun:r.DashStun):duration/30.0,
            SourceAbility=Ability,Endpoint=endpoint});
    }
    public void Advance(int tick,Point center,IList<Body> bodies)
    {
        lastOrigin=center;
        int elapsed=Math.Max(0,tick-lastTick);lastTick=tick;
        if(guard) {
            double delta=Math.Atan2(heading.X*aim.Y-heading.Y*aim.X,heading.Dot(aim));
            double limit=r.GuardTurn*elapsed/30;
            double angle=Math.Atan2(heading.Y,heading.X)+Math.Max(-limit,Math.Min(limit,delta));
            heading=new Point(Math.Cos(angle),Math.Sin(angle));
            if(tick>=until)Cancel(tick);
        }
        if(winding && tick>=releaseAt) {
            ReleaseTick=releaseAt;winding=false;heading=aim;origin=center;
            if(Current==Slot.Bulwark) {
                guard=true;guardReady=tick+T(r.GuardCooldown);until=tick+T(r.GuardDuration);
                recoveryUntil=tick+T(r.GuardPost);StatusAt(tick,r.GuardObject,owner,T(r.GuardDuration),center);
            } else if(Current==Slot.ShieldSlam) {
                if(PaySlam==null || !PaySlam()){Cancel(tick);return;}
                dashing=true;dashReady=tick+T(r.SlamCooldown);until=tick+T(r.SlamDuration);
                recoveryUntil=tick+T(r.SlamPost);StatusAt(tick,r.SlamObject,owner,T(r.SlamDuration),center+heading*r.SlamRange);
            } else {
                dashing=true;dashReady=tick+T(r.DashCooldown);until=tick+T(r.DashDuration);
                recoveryUntil=tick+T(r.DashPost);StatusAt(tick,r.DashObject,owner,T(r.DashDuration),center+heading*r.DashRange);
            }
        }
        if(!dashing || tick==ReleaseTick)return;
        if(slamHit){if(tick>=until)Cancel(tick);return;}
        bool ex=Current==Slot.ShieldSlam;
        double travel=(ex?r.SlamRange:r.DashRange)*DashProgress((tick-ReleaseTick)/((ex?r.SlamDuration:r.DashDuration)*30));
        var wanted=origin+heading*travel;
        double step=Math.Max(0,(wanted-center).Dot(heading));
        double casterRadius=r.MapRadius;
        double clearance=Terrain(center,heading,step+casterRadius)-casterRadius;
        bool wall=clearance<=step+1e-7;
        var end=center+heading*Math.Max(0,Math.Min(step,clearance));
        double nearest=double.PositiveInfinity;
        Body held=new Body();bool found=false;
        foreach(var b in bodies) {
            if(!b.Alive || b.Team==team || b.Peer==owner)continue;
            if(companion>=0) {if(b.Peer==companion){held=b;found=true;}continue;}
            // Shield Slam 250728-060024 first hits the dummy at +4. Adding the
            // target's radius to Slam's one-unit reach triggers at +3.
            double reach=ex?r.SlamRadius:r.DashRadius+b.Radius;
            // The travel can pick up a companion ahead of its current endpoint.
            // GrabRange and Radius are independent fields on ShieldDash.
            double span=(end-center).Length+(ex?0:r.DashGrabRange);
            double contact=Contact(center,heading,span,reach,b.Position);
            if(contact<nearest || (contact==nearest && found && b.Peer<held.Peer)){nearest=contact;held=b;found=true;}
        }
        if(!found && companion>=0){if(StopStatus!=null)StopStatus(r.CarryObject,companion);companion=-1;}
        if(found && companion<0 && MeleeDenied!=null && MeleeDenied(held.Peer)){Cancel(tick);return;}
        if(ex && found) {
            lastOrigin=Move==null?end:Move(owner,end);
            slamHit=true;until=tick+T(r.SlamWait);
            if(Damage!=null)Damage(held.Peer,(int)r.SlamDamage);
            if(PushTarget!=null)PushTarget(tick,held.Peer,held.Position,heading);
            return;
        }
        if(found && companion<0) {companion=held.Peer;StatusAt(tick,r.CarryObject,companion,Math.Max(1,until-tick),end);}
        if(found) {
            var targetWanted=end+heading*r.DashOffset;
            // The first carry step can pull a target sideways into place.
            // Sweep along its actual motion, including that lateral component.
            var displacement=targetWanted-held.Position;
            double d=displacement.Length;
            var carryDirection=d>1e-6?displacement*(1/d):heading;
            double cap=Terrain(held.Position,carryDirection,d+held.Radius)-held.Radius;
            bool victimWall=cap<=d+1e-7 && d>1e-6;
            if(victimWall){
                targetWanted=held.Position+carryDirection*Math.Max(0,cap);
                double maxTravel=Math.Max(0,(targetWanted-center).Dot(heading)-r.DashOffset);
                end=center+heading*Math.Min((end-center).Length,maxTravel);
            }
            // A carried body can clip a corner or a side wall even when its
            // center ray is clear. Move returns the swept circle's endpoint.
            var requestedTarget=targetWanted;
            if(Move!=null)targetWanted=Move(companion,targetWanted);
            bool bodyHit=(targetWanted-requestedTarget).Length>.003;
            if(bodyHit || victimWall && WallAngle(held.Position,carryDirection,d+held.Radius)>=r.DashImpactAngle) {
                if(Damage!=null)Damage(companion,(int)r.DashDamage+(DizzyingDashEquipped?r.DizzyingBonusDamage:0));
                if(GainEnergy!=null)GainEnergy((int)r.DashEnergy);
                InflictStun(tick,companion,r.DashStun);
            }
            wall|=victimWall || bodyHit;
        }
        lastOrigin=Move==null?end:Move(owner,end);
        if(wall || tick>=until || (lastOrigin-end).Length>.03){
            if(companion>=0 && DizzyingDashEquipped && SnareOnRelease!=null)SnareOnRelease(tick,companion);
            Cancel(tick);
        }
    }
    double WallAngle(Point p,Point dir,double range)
    {
        // Two nearby ray distances estimate the local surface angle. Degenerate corner contacts are treated as head-on.
        Point side=new Point(-dir.Y,dir.X)*.025;
        double a=Terrain(p+side,dir,range+.2),b=Terrain(p-side,dir,range+.2);
        return double.IsInfinity(a)||double.IsInfinity(b)?90:Math.Atan2(.05,Math.Abs(a-b))*180/Math.PI;
    }
    internal static double Contact(Point from,Point dir,double span,double radius,Point center)
    {
        Point delta=center-from;double ahead=delta.Dot(dir);
        double disc=radius*radius-delta.Dot(delta)+ahead*ahead;
        if(disc<0)return double.PositiveInfinity;
        double root=Math.Sqrt(disc),enter=Math.Max(0,ahead-root);
        return ahead+root>=0 && enter<=span+1e-7?enter:double.PositiveInfinity;
    }
    void InflictStun(int tick,int target,double duration)
    {
        if(Stun!=null)Stun(target,tick+T(duration));
        StatusAt(tick,r.StunObject,target,T(duration),lastOrigin);
    }
    public bool BlocksMelee(int tick,int attacker,int attackerTeam,Point source)
    {
        if(!guard || tick>=until || attacker==owner || attackerTeam==team)return false;
        Point incoming=source-lastOrigin;
        if(incoming.Dot(heading)<Math.Cos(r.GuardAngle*Math.PI/360)*incoming.Length-1e-7)return false;
        InflictStun(tick,attacker,r.GuardStun);
        if(MeleeNegated!=null)MeleeNegated(attacker);
        return true;
    }
    public Reflect Probe(int tick,int sourceTeam,Point start,Point direction,double span,double radius)
    {
        if(!guard || tick>=until || sourceTeam==team || direction.Dot(heading)>=0)return null;
        double along=Contact(start,direction,span,r.GuardRadius+radius,lastOrigin);
        if(double.IsInfinity(along))return null;
        Point contact=start+direction*along;
        if((contact-lastOrigin).Dot(heading)<-1e-6)return null;
        Point reflected=direction-heading*(2*direction.Dot(heading));
        return new Reflect{Peer=owner,Team=team,Along=along,Start=contact,Heading=reflected};
    }
}
