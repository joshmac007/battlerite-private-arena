using System;
using System.Collections.Generic;
using Gameplay;
using MathCore;

internal sealed partial class NativeIllaoiCombat
{
    struct Lane
    {
        public Vector2 Root, Direction;
        public float Length, Width;
        public bool Contains(Vector2 p) {
            var rel=p-Root;
            float along=Vector2.Dot(rel,Direction);
            float side=rel.X*Direction.Y-rel.Y*Direction.X;
            return along>=0f && along<=Length && Math.Abs(side)<=Width*.5f;
        }
    }

    readonly NativeVesperPlayers players;
    readonly NativeVesperSupport support;
    readonly int owner;
    readonly int[] enemies;
    int spiritVictim=-1,vesselVictim=-1;
    readonly Func<Vector2,Vector2,float,float> wallDistance;
    public readonly Queue<VesperCue> Cues=new Queue<VesperCue>();
    int swingReady,callReady,swingAt=-1,firstAt=-1,secondAt=-1;
    Vector2 swingOrigin,swingAim;
    Lane first,second;
    const float SwingReach=2.75f;
    // Search perpendicular and oblique surfaces, never along the idol line.
    static readonly int[] Angles={90,-90,75,-75,105,-105,60,-60,120,-120};

    public NativeIllaoiCombat(NativeVesperPlayers roster,NativeVesperSupport vitals,Func<Vector2,Vector2,float,float> terrain=null)
        : this(roster,vitals,0,new[]{1},terrain)
    {
        support.MitigateDirect=(peer,tick,damage)=>ProtectWithBrace(peer,1,tick,damage);
    }
    public NativeIllaoiCombat(NativeVesperPlayers roster,NativeVesperSupport vitals,int caster,int[] opposingSeats,Func<Vector2,Vector2,float,float> terrain=null)
    {
        players=roster;
        support=vitals;
        owner=caster;
        if(caster<0 || caster>=roster.Count || opposingSeats==null || opposingSeats.Length==0)
            throw new ArgumentException("Illaoi requires a seat and an opposing team.");
        enemies=(int[])opposingSeats.Clone();
        var unique=new HashSet<int>();
        foreach(int i in enemies) if(i==owner || i<0 || i>=roster.Count || !unique.Add(i))
            throw new ArgumentException("Invalid opposing roster.");
        wallDistance=terrain??roster.WallDistance;
    }
    public Func<int,bool> CanTarget;
    bool TargetAvailable(int seat){return support.HealthForPeer(seat)>0 && (CanTarget==null || CanTarget(seat));}
    internal void CancelQueuedAttacks(){queuedAttack=queuedGuard=null;swingAt=-1;}
    int HitEnemy(int enemy,int tick,int amount)
    {
        return (int)Math.Ceiling(support.Hit(enemy,tick,amount,true,owner));
    }
    public Func<int,bool> BlockIdolStrike {get;set;}
    static Vector2 Rotate(Vector2 heading,int degrees)
    {
        double r=degrees*Math.PI/180f;
        float c=(float)Math.Cos(r),s=(float)Math.Sin(r);
        return new Vector2(c*heading.X-s*heading.Y,s*heading.X+c*heading.Y);
    }

    bool SetLanes(Vector2 origin,Vector2 aim,float distance)
    {
        if(!(distance>=.5f && distance<=100f)) return false;
        float reach=Math.Min(5.5f,distance);
        float facingWall=wallDistance(origin,aim,5.5f);
        if(facingWall<=reach) return false;
        var focus=origin+aim*reach;
        float closest=float.PositiveInfinity;
        Vector2 normal=new Vector2();
        foreach(int angle in Angles) {
            var ray=Rotate(aim,angle);
            float wall=wallDistance(focus,ray,12f);
            // The eight-unit slam has to reach and cross the locked cursor.
            if(wall>=.75f && wall<7.9f && wall<closest) {closest=wall;normal=ray;}
        }
        if(float.IsPositiveInfinity(closest)) return false;
        first=new Lane{Root=origin,Direction=aim,Width=1f,Length=Math.Min(facingWall,Math.Min(5.5f,reach+1.25f))};
        // Put the root just on the playable side of the hit surface so the ray
        // for the returning tentacle cannot collide with its own attachment.
        var root=focus+normal*(closest-.04f);
        var inward=-normal;
        float length=Math.Min(8f,closest+1.25f-.04f);
        length=Math.Min(length,wallDistance(root,inward,length));
        if(length<closest-.04f) return false;
        second=new Lane{Root=root,Direction=inward,Width=1.2f,Length=length};
        return true;
    }

    public void Press(int tick,NativeTrainingInput input)
    {
        if(!players.OwnsActor(owner,input.Actor) || support.HealthForPeer(owner)<=0) return;
        if((input.Pressed&InputFlags.Interrupt)!=0) {queuedGuard=queuedAttack=null;return;}
        var pressed=input.Pressed;
        if((pressed&InputFlags.EXAbility2)!=0) pressed&=~InputFlags.Ability5;
        if((pressed&InputFlags.EXAbility1)!=0) pressed&=~InputFlags.Ability2;
        float length=input.Direction.Length();
        if(float.IsInfinity(length) || float.IsNaN(length)) return;
        var aim=length>.001f?input.Direction.Normalized:new Vector2(0,1);
        var origin=players.OriginForPeer(owner);
        // One accepted edge per sample. An unavailable higher-priority input
        // may fall through to another key the player actually pressed.
        foreach(var slot in InputPriority) {
            if((slot&pressed)==0) continue;
            bool radial=slot==InputFlags.Ability7 || slot==InputFlags.EXAbility2 ||
                (slot==InputFlags.Ability5 && (input.Held&InputFlags.EX)!=0);
            if(length<=.001f && !radial) continue;
            var decision=Buffer(tick,input,slot);
            if(decision==InputDecision.Queued) return;
            if(decision==InputDecision.Unavailable || !Cast(tick,input,slot,origin,aim)) continue;
            if(IsGuard(slot)) queuedGuard=null; else queuedAttack=null;
            return;
        }
    }

    bool Cast(int tick,NativeTrainingInput input,InputFlags slot,Vector2 origin,Vector2 aim)
    {
        if(slot==InputFlags.Ability4) {
            if(!SetLanes(origin,aim,input.AimLength)) {
                float reach=input.AimLength>0f ? Math.Min(5.5f,input.AimLength) : 0f;
                Cue(VesperCue.Action.NoAnsweringWall,tick,origin+aim*reach,aim,18,0);
                return false;
            }
            callReady=tick+120;
            firstAt=tick+12;
            commitUntil=firstAt;
            secondAt=tick+30;
            LaneCue(VesperCue.Action.IdolCall,tick,first,12,false);
            LaneCue(VesperCue.Action.TentacleCall,tick,second,30,false);
            StoreAnchor(tick,second.Root,second.Direction,240);
            Console.WriteLine("Illaoi Call and Response lock tick="+tick+" idolOrigin="+first.Root+" idolHeading="+first.Direction+
                " wallRoot="+second.Root+" wallHeading="+second.Direction+" reach="+second.Length);
            return true;
        }
        if(slot==InputFlags.Ability1) {
            swingReady=tick+15;
            const int windup=10;
            swingAt=tick+windup;
            commitUntil=swingAt;
            swingOrigin=origin;
            swingAim=aim;
            Cue(VesperCue.Action.IdolStrike,tick,origin,aim,windup,0);
            return true;
        }
        return TryKitCast(tick,input,slot,origin,aim);
    }

    void LaneCue(VesperCue.Action action,int tick,Lane lane,int duration,bool connected,int variant=0)
    {
        int flags=(int)Math.Round(lane.Length*10f) | (connected ? 128 : 0);
        Cue(action,tick,lane.Root,lane.Direction,duration,flags,variant);
    }
    void Cue(VesperCue.Action action,int tick,Vector2 start,Vector2 direction,int duration,int flags,int variant=0)
    {
        Cues.Enqueue(new VesperCue{Kind=action,Actor=players.ActorForPeer(owner),Tick=tick,
            X=start.X,Y=start.Y,Heading=VesperCue.Angle(direction.X,direction.Y),DurationTicks=duration,Flags=flags,Marks=variant});
    }

    void ResolveLane(int tick,Lane lane,int damage,VesperCue.Action cue)
    {
        bool connected=false, linkedHit=false;
        foreach(int e in enemies) {
            if(!TargetAvailable(e) || !lane.Contains(players.OriginForPeer(e))) continue;
            HitEnemy(e,tick,damage);connected=true;linkedHit|=e==spiritVictim;
        }
        if(!linkedHit && cue==VesperCue.Action.TentacleSlam && spiritUntil>tick && lane.Contains(spiritPoint))
            connected|=StrikeSpirit(tick,lane.Direction)>0;
        LaneCue(cue,tick,lane,0,connected);
    }

    public void Advance(int tick)
    {
        AdvanceKit(tick);
        if(support.HealthForPeer(owner)<=0) return;
        if(swingAt>=0 && tick>=swingAt) {
            swingAt=-1;
            var target=swingOrigin+swingAim*SwingReach;
            bool hit=false, linkedHit=false;
            int lost=0;
            foreach(int e in enemies) {
                var point=players.OriginForPeer(e);
                if(!TargetAvailable(e) || !ReachSwing(point)) continue;
                if(BlockIdolStrike!=null && BlockIdolStrike(e))continue;
                if(!hit) target=point;
                hit=true;linkedHit|=e==spiritVictim;lost+=HitEnemy(e,tick,10);
            }
            if(!linkedHit && spiritUntil>tick && ReachSwing(spiritPoint)) lost+=StrikeSpirit(tick,swingAim);
            if(lost>0) support.GainEnergy(owner,8);
            Cue(VesperCue.Action.IdolImpact,tick,hit?target:swingOrigin+swingAim*SwingReach,swingAim,0,hit?(lost>0?1:2):0);
        }
        if(firstAt>=0 && tick>=firstAt) {
            firstAt=-1;
            ResolveLane(tick,first,12,VesperCue.Action.IdolSlam);
            LaneCue(VesperCue.Action.TentacleCoil,tick,second,18,false);
        }
        if(secondAt>=0 && tick>=secondAt) {
            secondAt=-1;
            ResolveLane(tick,second,24,VesperCue.Action.TentacleSlam);
        }
        if(commitUntil>=0 && tick>=commitUntil) commitUntil=-1;
        FlushBuffer(tick,ref queuedGuard);
        FlushBuffer(tick,ref queuedAttack);
    }

    bool ReachSwing(Vector2 point)
    {
        var delta=point-swingOrigin;
        float distance=delta.Length();
        return distance<=SwingReach && (distance<.001f ||
            (Vector2.Dot(delta.Normalized,swingAim)>=.6427876f && Clear(swingOrigin,delta,distance)));
    }

    // The sparring controller can only react to a telegraphed lane. It has
    // the same movement rate, input controls and ability cooldowns as a client.
    public bool TryReadThreat(int tick,out Vector2 dodge)
    {
        var p=players.OriginForPeer(1);
        var lane=firstAt>=tick ? first : second;
        bool warned=(firstAt>=tick || secondAt>=tick) && lane.Contains(p);
        if(!warned && lessonAt>=tick) {lane=lesson;warned=lane.Contains(p);}
        if(!warned && vesselAt>=tick) {lane=vesselLane;warned=lane.Contains(p);}
        var normal=new Vector2(-lane.Direction.Y,lane.Direction.X);
        dodge=Vector2.Dot(normal,p-lane.Root)>=0f?normal:-normal;
        return warned;
    }
}
