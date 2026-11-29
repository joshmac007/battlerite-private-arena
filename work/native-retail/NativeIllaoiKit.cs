using System;
using Gameplay;
using MathCore;

internal sealed partial class NativeIllaoiCombat
{
    int spiritReady,stepReady,braceReady,pullReady;
    int shotAt=-1,spiritUntil,braceUntil,counterAt=-1,pullAt=-1,innerAt=-1,outerAt=-1;
    int anchorUntil,lessonAt=-1,commitUntil=-1;
    int vesselUntil,vesselReady,vesselAt=-1,empoweredUntil,lessonVariant,anchorVersion,wakeAnchorVersion;
    bool wakeEmpowered;
    const int ComboBufferTicks=6, CooldownBufferTicks=4;
    int spiritDamage,guardStrength;
    float shotRemaining,pullRadius;
    bool paidShot,allDirections;
    Vector2 shotPoint,shotAim,spiritPoint,guardAim,pullPoint,wakePoint,anchor;
    Lane lesson,vesselLane;
    sealed class PendingInput
    {
        public NativeTrainingInput Sample;
        public int Due;
    }
    PendingInput queuedAttack,queuedGuard;
    enum InputDecision { Ready, Queued, Unavailable }

    static readonly InputFlags[] InputPriority={
        InputFlags.EXAbility2,InputFlags.Ability5,InputFlags.EXAbility1,InputFlags.Ability2,
        InputFlags.Ability3,InputFlags.Ability6,InputFlags.Ability7,InputFlags.Ability4,InputFlags.Ability1
    };

    bool Clear(Vector2 origin,Vector2 direction,float distance)
    {
        return distance<.001f || wallDistance(origin,direction,distance)>distance;
    }

    // Test the whole swept interval, including a target overlapping the start.
    static bool Touches(Vector2 start,Vector2 end,Vector2 target,float radius)
    {
        var direction=end-start;
        float squared=Vector2.Dot(direction,direction);
        float t=squared>0 ? Math.Max(0f,Math.Min(1f,Vector2.Dot(target-start,direction)/squared)) : 0;
        return (target-(start+direction*t)).Length()<=radius;
    }

    static bool IsGuard(InputFlags slot)
    {
        return slot==InputFlags.Ability5 || slot==InputFlags.EXAbility2;
    }

    int SlotReady(InputFlags slot)
    {
        switch(slot) {
            case InputFlags.Ability1: return swingReady;
            case InputFlags.Ability2: case InputFlags.EXAbility1: return spiritReady;
            case InputFlags.Ability3: return stepReady;
            case InputFlags.Ability4: return callReady;
            case InputFlags.Ability5: case InputFlags.EXAbility2: return braceReady;
            case InputFlags.Ability6: return pullReady;
            case InputFlags.Ability7: return outerAt;
            default: return 0;
        }
    }

    InputDecision Buffer(int tick,NativeTrainingInput input,InputFlags slot)
    {
        bool guard=IsGuard(slot);
        int ready=SlotReady(slot);
        int contact=guard?-1:commitUntil;
        if(ready>tick+CooldownBufferTicks || contact>tick+ComboBufferTicks) return InputDecision.Unavailable;
        bool waitForWake=slot==InputFlags.Ability7 && outerAt>=0;
        if(ready<=tick && contact<0 && !waitForWake) return InputDecision.Ready;
        // Host input precedes simulation for a tick. Even a press on the exact
        // contact tick must wait until the previous attack and its energy resolve.
        var pending=new PendingInput{Due=Math.Max(tick,Math.Max(ready,contact)),
            Sample=new NativeTrainingInput{Actor=input.Actor,Hover=input.Hover,Direction=input.Direction,
                AimLength=input.AimLength,HasAimLength=input.HasAimLength,Held=input.Held,Pressed=slot}};
        if(guard) queuedGuard=pending; else queuedAttack=pending;
        Console.WriteLine("Illaoi buffer tick="+tick+" slot="+slot+" release="+pending.Due);
        return InputDecision.Queued;
    }

    void FlushBuffer(int tick,ref PendingInput pending)
    {
        if(pending==null || tick<pending.Due) return;
        var next=pending;
        pending=null;
        if(tick>next.Due+CooldownBufferTicks || support.HealthForPeer(owner)<=0) return;
        Console.WriteLine("Illaoi buffer dispatch tick="+tick+" slot="+next.Sample.Pressed);
        Press(tick,next.Sample);
    }

    bool TryKitCast(int tick,NativeTrainingInput input,InputFlags keys,Vector2 origin,Vector2 aim)
    {
        bool ex=(input.Held&InputFlags.EX)!=0;
        if((keys&(InputFlags.Ability2|InputFlags.EXAbility1))!=0) {
            bool paid=ex || (keys&InputFlags.EXAbility1)!=0;
            if(tick<spiritReady || (paid && !support.TrySpendEnergy(owner,25))) return false;
            int windup=paid?11:9;
            shotPoint=origin;shotAim=aim;shotAt=tick+windup;commitUntil=shotAt;paidShot=paid;
            shotRemaining=players.HasRite(owner,"Long Reach")?8f:7f;
            spiritReady=tick+(paid?180:150);
            Cue(paid?VesperCue.Action.SoulClaim:VesperCue.Action.SpiritLine,tick,origin,aim,windup,(int)(shotRemaining*10));
            return true;
        }
        if((keys&InputFlags.Ability3)!=0) {
            if(tick<stepReady || !(input.AimLength>0) || float.IsInfinity(input.AimLength)) return false;
            float reach=Math.Min(input.AimLength,players.HasRite(owner,"Riptide")?4.5f:3.5f);
            Vector2 attackEnd;
            var bodies=new System.Collections.Generic.List<int>();
            for(int i=0;i<players.Count;i++) if(i!=owner && TargetAvailable(i)) bodies.Add(i);
            var arrival=players.DashPastActors(owner,bodies,origin+aim*reach,out attackEnd);
            var travel=(arrival-origin).Length();
            stepReady=tick+(tick<empoweredUntil?45:120);
            bool hit=false;
            int lost=0;
            Vector2 first=arrival;
            float nearest=float.PositiveInfinity;
            foreach(int e in enemies) {
                var target=players.OriginForPeer(e);
                float d=(target-origin).Length();
                if(!TargetAvailable(e) || (attackEnd-origin).Length()<=.001f ||
                    !Touches(origin,attackEnd,target,.65f) || !Clear(origin,target-origin,d)) continue;
                hit=true;
                int dealt=HitEnemy(e,tick,8);
                lost+=dealt;
                if(dealt>0 && d<nearest){nearest=d;first=target;}
            }
            Cue(VesperCue.Action.BreakerStep,tick,arrival,aim,(int)Math.Round(travel*10),lost,hit && lost==0?1:0);
            if(lost>0) {support.GainEnergy(owner,8);CommandTentacle(tick,first);}
            return true;
        }
        if((keys&(InputFlags.Ability5|InputFlags.EXAbility2))!=0) {
            bool paid=ex || (keys&InputFlags.EXAbility2)!=0;
            if(tick<braceReady || (paid && !support.TrySpendEnergy(owner,25))) return false;
            braceUntil=tick+24;braceReady=tick+180;guardAim=aim;allDirections=paid;
            guardStrength=(paid?20:12)+(players.HasRite(owner,"Stoneheart")?4:0);
            Cue(paid?VesperCue.Action.DeepBrace:VesperCue.Action.StoneBrace,tick,origin,aim,24,guardStrength);
            return true;
        }
        if((keys&InputFlags.Ability6)!=0) {
            if(tick<pullReady || !(input.AimLength>=0f) || float.IsInfinity(input.AimLength)) return false;
            float distance=Math.Min(5f,input.AimLength);
            if(!Clear(origin,aim,distance) || !support.TrySpendEnergy(owner,25)) return false;
            pullPoint=origin+aim*distance;pullAt=tick+15;pullReady=tick+180;
            pullRadius=players.HasRite(owner,"Aftershock")?2f:1.5f;
            Cue(VesperCue.Action.Undertow,tick,pullPoint,aim,15,(int)(10*pullRadius));
            return true;
        }
        if((keys&InputFlags.Ability7)!=0) {
            if(innerAt>=0 || outerAt>=0 || !support.TrySpendEnergy(owner,100)) return false;
            wakePoint=origin;innerAt=tick+15;outerAt=tick+33;commitUntil=innerAt;wakeEmpowered=false;
            Cue(VesperCue.Action.IdolsWake,tick,wakePoint,aim,33,0);
            wakeAnchorVersion=PrimeAnchor(tick,origin,aim);
            return true;
        }
        return false;
    }

    void AdvanceShot(int tick)
    {
        if(shotAt<0 || tick<shotAt) return;
        float step=Math.Min(.6f,shotRemaining);
        float wall=wallDistance(shotPoint,shotAim,step);
        var end=shotPoint+shotAim*Math.Min(step,wall);
        int victim=-1;
        float first=float.PositiveInfinity;
        foreach(int e in enemies) {
            var point=players.OriginForPeer(e);
            var delta=point-shotPoint;
            if(!TargetAvailable(e) || !Touches(shotPoint,end,point,.5f) || !Clear(shotPoint,delta,delta.Length())) continue;
            float along=Vector2.Dot(delta,shotAim);
            float side=delta.X*shotAim.Y-delta.Y*shotAim.X;
            float entry=Math.Max(0f,along-(float)Math.Sqrt(Math.Max(0f,.25f-side*side)));
            if(entry<first){first=entry;victim=e;}
        }
        if(victim>=0) {
            shotAt=-1;
            if(HitEnemy(victim,tick,paidShot?12:8)>0 && support.HealthForPeer(victim)>0) {
                spiritVictim=victim;
                spiritPoint=players.OriginForPeer(victim);spiritDamage=paidShot?12:8;spiritUntil=tick+120;
                if(!paidShot) support.GainEnergy(owner,8);
                Cue(VesperCue.Action.SpiritAnchor,tick,spiritPoint,shotAim,120,spiritDamage);
            }
            return;
        }
        shotPoint=end;shotRemaining-=step;
        if(wall<=step || shotRemaining<.0001f) shotAt=-1;
    }

    public int ProtectWithBrace(int peer,int source,int tick,int damage)
    {
        if(peer!=owner || source<0 || tick>=braceUntil || guardStrength==0) return damage;
        var from=players.OriginForPeer(source)-players.OriginForPeer(owner);
        if(!allDirections && Vector2.Dot(from,guardAim)<0f) return damage;
        int absorbed=Math.Min(damage,guardStrength);
        guardStrength=0;braceUntil=0;counterAt=tick+6;
        Cue(VesperCue.Action.BraceCaught,tick,players.OriginForPeer(owner),guardAim,6,absorbed);
        return damage-absorbed;
    }

    bool WakeContact(Vector2 target,bool inner)
    {
        var delta=target-wakePoint;
        float d=delta.Length();
        return (inner?d<=2f:d>2f && d<=4f) && Clear(wakePoint,delta,d);
    }

    void ResolveWake(int tick,bool inner)
    {
        bool hit=false,linkedHit=false;
        int lost=0;
        foreach(int e in enemies) {
            if(!TargetAvailable(e) || !WakeContact(players.OriginForPeer(e),inner)) continue;
            hit=true;linkedHit|=e==spiritVictim;lost+=HitEnemy(e,tick,20);
        }
        bool hitSpirit=!linkedHit && spiritUntil>tick && WakeContact(spiritPoint,inner);
        Cue(inner?VesperCue.Action.WakeInner:VesperCue.Action.WakeOuter,tick,wakePoint,new Vector2(0,1),0,lost,hit?1:hitSpirit?2:0);
        if(hitSpirit)
            lost+=StrikeSpirit(tick,new Vector2(0,1));
        if(lost<=0 || wakeEmpowered || wakeAnchorVersion==0 || wakeAnchorVersion!=anchorVersion || anchorUntil<=tick) return;
        wakeEmpowered=true;empoweredUntil=tick+120;
        anchorUntil=Math.Max(anchorUntil,empoweredUntil);
        stepReady=Math.Min(stepReady,tick+45);
        Cue(VesperCue.Action.WallAnchor,tick,anchor,(wakePoint-anchor).Normalized,120,0,2);
    }

    void StoreAnchor(int tick,Vector2 point,Vector2 inward,int duration)
    {
        anchor=point;anchorUntil=tick+duration;empoweredUntil=0;anchorVersion++;
        Cue(VesperCue.Action.WallAnchor,tick,point,inward,duration,0);
    }

    int PrimeAnchor(int tick,Vector2 origin,Vector2 heading)
    {
        float distance=(anchor-origin).Length();
        if(tick<anchorUntil && distance<=8f && Clear(origin,anchor-origin,distance)) {
            StoreAnchor(tick,anchor,(origin-anchor).Normalized,Math.Max(180,anchorUntil-tick));
            return anchorVersion;
        }
        Vector2 point,inward;
        if(!FindTerrainRoot(origin,heading,8f,out point,out inward)) return 0;
        StoreAnchor(tick,point,inward,180);
        return anchorVersion;
    }

    bool FindTerrainRoot(Vector2 origin,Vector2 heading,float range,out Vector2 point,out Vector2 inward)
    {
        float closest=range+.0001f;Vector2 facing=new Vector2();
        for(int i=0;i<24;i++) {
            var direction=Rotate(heading,i*15);
            float distance=wallDistance(origin,direction,range);
            if(distance>=.5f && distance<closest) {closest=distance;facing=direction;}
        }
        inward=-facing;point=origin+facing*(closest-.04f);
        return closest<=range;
    }

    bool AimTentacle(Vector2 root,Vector2 point,float range,out Lane lane)
    {
        lane=new Lane();
        var toward=point-root;float distance=toward.Length();
        if(distance<=.01f || distance>range || !Clear(root,toward,distance)) return false;
        float reach=Math.Min(8f,distance+.7f);
        lane=new Lane{Root=root,Direction=toward.Normalized,Length=Math.Min(reach,wallDistance(root,toward,reach)),Width=1.2f};
        return true;
    }

    internal void CommandTentacle(int tick,Vector2 point)
    {
        Lane candidate;
        if(lessonAt>=0 || tick>=anchorUntil || !AimTentacle(anchor,point,8f,out candidate)) return;
        if(vesselAt>=tick && (vesselLane.Root-anchor).Length()<.4f) return;
        lesson=candidate;
        lessonVariant=tick<empoweredUntil?2:0;
        int windup=lessonVariant==2?12:15;
        lessonAt=tick+windup;
        LaneCue(VesperCue.Action.LessonCall,tick,lesson,windup,false,lessonVariant);
    }

    void SpendSpirit(int tick,Vector2 facing,int damage,bool becomeVessel)
    {
        spiritUntil=0;
        bool alive=becomeVessel && spiritVictim>=0 && support.HealthForPeer(spiritVictim)>0;
        if(alive) {vesselVictim=spiritVictim;vesselReady=tick+1;vesselUntil=tick+90;}
        Cue(VesperCue.Action.SpiritSpent,tick,spiritPoint,facing,alive?90:0,damage,alive?1:0);
    }

    int StrikeSpirit(int tick,Vector2 facing)
    {
        if(spiritVictim<0 || support.HealthForPeer(spiritVictim)<=0) {spiritUntil=0;return 0;}
        var link=players.OriginForPeer(spiritVictim)-spiritPoint;
        float distance=link.Length();
        int lost=distance<=6f && Clear(spiritPoint,link,distance)?HitEnemy(spiritVictim,tick,spiritDamage):0;
        SpendSpirit(tick,facing,lost,lost>0 || distance>6f);
        return lost;
    }

    void TrackVessel(int tick)
    {
        if(spiritUntil>tick && spiritVictim>=0) {
            var link=players.OriginForPeer(spiritVictim)-spiritPoint;
            if(support.HealthForPeer(spiritVictim)<=0) spiritUntil=0;
            else if(link.Length()>6f) SpendSpirit(tick,link.Normalized,0,true);
        }
        if(tick<vesselReady || tick>=vesselUntil || vesselVictim<0 || support.HealthForPeer(vesselVictim)<=0 ||
           vesselAt>=0 || lessonAt>=0 || secondAt>=0) return;
        var target=players.OriginForPeer(vesselVictim);
        Vector2 root,inward;
        if(!(tick<anchorUntil && AimTentacle(anchor,target,4f,out vesselLane)) &&
           !(FindTerrainRoot(target,new Vector2(1,0),4f,out root,out inward) && AimTentacle(root,target,4f,out vesselLane))) return;
        vesselUntil=0;vesselAt=tick+18;
        LaneCue(VesperCue.Action.LessonCall,tick,vesselLane,18,false,1);
    }

    void ResolveTentacle(int tick,Lane lane,int variant)
    {
        bool linkedHit=false;
        int lost=0;
        foreach(int e in enemies) {
            if(!TargetAvailable(e) || !lane.Contains(players.OriginForPeer(e))) continue;
            linkedHit|=e==spiritVictim;lost+=HitEnemy(e,tick,variant==1?10:12);
        }
        if(!linkedHit && variant!=1 && spiritUntil>tick && lane.Contains(spiritPoint)) lost+=StrikeSpirit(tick,lane.Direction);
        LaneCue(VesperCue.Action.LessonSlam,tick,lane,0,lost>0,variant);
        if(lost<=0) return;
        double missing=support.MaxHealthForPeer(owner)-support.HealthForPeer(owner);
        int restored=(int)Math.Ceiling(support.Heal(owner,Math.Min(6,Math.Ceiling(missing/10))));
        if(restored>0) Cue(VesperCue.Action.TentacleMend,tick,players.OriginForPeer(owner),lane.Direction,0,restored);
    }

    void AdvanceKit(int tick)
    {
        if(support.HealthForPeer(owner)<=0) return;
        AdvanceShot(tick);
        TrackVessel(tick);
        if(counterAt>=0 && tick>=counterAt) {
            counterAt=-1;
            var center=players.OriginForPeer(owner);
            int lost=0;
            foreach(int e in enemies) {
                var delta=players.OriginForPeer(e)-center;float d=delta.Length();
                if(TargetAvailable(e) && d<=3f && Clear(center,delta,d)) lost+=HitEnemy(e,tick,8);
            }
            Cue(VesperCue.Action.BraceCounter,tick,center,guardAim,0,lost);
        }
        if(pullAt>=0 && tick>=pullAt) {
            pullAt=-1;
            int lost=0;
            foreach(int e in enemies) {
                var target=players.OriginForPeer(e);
                var delta=pullPoint-target;float d=delta.Length();
                if(!TargetAvailable(e) || d>pullRadius || !Clear(target,delta,d)) continue;
                int dealt=HitEnemy(e,tick,6);lost+=dealt;
                if(dealt>0 && d>.001f && TargetAvailable(e))
                    players.DisplaceTo(e,target+delta.Normalized*Math.Min(1.5f,d));
            }
            Cue(VesperCue.Action.UndertowPull,tick,pullPoint,new Vector2(0,1),0,lost);
        }
        if(innerAt>=0 && tick>=innerAt) {innerAt=-1;ResolveWake(tick,true);}
        if(outerAt>=0 && tick>=outerAt) {outerAt=-1;ResolveWake(tick,false);}
        if(lessonAt>=0 && tick>=lessonAt) {
            lessonAt=-1;
            ResolveTentacle(tick,lesson,lessonVariant);
        }
        if(vesselAt>=0 && tick>=vesselAt) {vesselAt=-1;ResolveTentacle(tick,vesselLane,1);}
    }
}
