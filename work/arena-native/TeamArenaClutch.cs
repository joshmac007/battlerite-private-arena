using System;
using System.Collections.Generic;
using MathCore;
using Point=StockBakkoCombat.Point;

internal sealed partial class TeamArenaWorld {
    internal sealed class ClutchHand {
        internal int Source;
        internal double Created,Previous;
        internal bool Returning,OfferedRecast;
        internal Vector2 Position;
        internal readonly HashSet<int> Hit=new HashSet<int>();
        internal ArenaOrb HitOrb;
    }
    readonly List<ClutchHand> hands=new List<ClutchHand>();
    internal event Action<ClutchHand,bool> ClutchPosition;
    internal event Action<ClutchHand> ClutchEnded;

    double[] graspEnds;
    internal bool ForcedChampionMovement(int seat){
        return BeingGripped(seat) || leapKnockbacks[seat]!=null || pushes[seat]!=null;
    }
    internal bool MovementImpaired(int seat,int tick){
        return IsFrozen(seat) || InDeadRoots(seat) || InRootNetwork(seat) || husks[seat]!=null || graspEnds[seat]!=0 || entangled[seat]!=null || ForcedChampionMovement(seat) ||
            tick<stunnedUntil[seat] || tick<incapUntil[seat] || SnaredMoveFraction(seat,tick,false)<1;
    }
    void EndGrasp(int target,int reason){
        graspEnds[target]=0;
        if(RootStatusEnded!=null)RootStatusEnded(target,thornRules.Clutch.Immobilize,reason);
    }
    void ExpireGrasps(double clock){
        for(int target=0;target<graspEnds.Length;target++){
            if(graspEnds[target]==0)continue;
            if(!IsAlive(target))EndGrasp(target,0);
            else if(clock+.000001>=graspEnds[target])EndGrasp(target,-1194366619);
        }
    }
    void ApplyGrasp(ClutchHand hand,double clock){
        var r=thornRules.Clutch;
        if(Array.IndexOf(equippedRites[hand.Source],StockThornRules.StranglingGrasp)<0)return;
        for(int seat=0;seat<ids.Length;seat++){
            if(teams[seat]==teams[hand.Source] || !IsAlive(seat) || Untargetable(seat) || husks[seat]!=null)continue;
            if((hand.Position-previousBoltTargets[seat]).Length()>r.GraspRadius+Combat[seat].Radius)continue;
            graspEnds[seat]=clock+r.GraspDuration;
            if(AshkaStatus!=null)AshkaStatus(hand.Source,seat,r.Immobilize,r.Ability,r.GraspDuration,Movement.OriginForPeer(seat));
        }
    }
    void ResetClutches(){
        if(graspEnds!=null)for(int seat=0;seat<graspEnds.Length;seat++)if(graspEnds[seat]!=0)EndGrasp(seat,0);
        graspEnds=new double[teams.Length];
        ResetWhiplash();
        if(ClutchEnded!=null)foreach(var hand in hands)ClutchEnded(hand);
        hands.Clear();
    }
    void PlaceClutch(int source,Point origin,Point heading,double length,double clock){
        var r=thornRules.Clutch;
        double reach=Math.Min(r.Range,Math.Max(length,r.Minimum));
        var from=ToNative(origin);
        var direction=ToNative(heading);
        Vector2 normal;
        reach=Math.Min(reach,Movement.ProjectileWallDistance(from,direction,(float)reach,(float)r.PlacementRadius,out normal));
        var hand=new ClutchHand{Source=source,Position=from+direction*(float)reach,Created=clock,Previous=clock};
        hands.Add(hand);
        if(ClutchPosition!=null)ClutchPosition(hand,true);
    }
    void AdvanceClutches(int tick,double clock){
        for(int i=hands.Count-1;i>=0;i--){
            var hand=hands[i];
            var r=thornRules.Clutch;
            double dt=clock-hand.Previous;
            hand.Previous=clock;
            if(clock+.000001<hand.Created+r.Wait)continue;
            if(!hand.Returning){
                hand.Returning=true;
                ApplyGrasp(hand,clock);
            }
            var caster=Movement.OriginForPeer(hand.Source);
            var delta=caster-hand.Position;
            double distance=delta.Length();
            var heading=distance>.000001?delta.Normalized:new Vector2();
            hand.Position+=heading*(float)Math.Min(distance,r.Speed*dt);
            for(int seat=0;seat<ids.Length;seat++){
                if(teams[seat]==teams[hand.Source] || !IsAlive(seat) || Untargetable(seat) || hand.Hit.Contains(seat))continue;
                var position=previousBoltTargets[seat];
                if((hand.Position-position).Length()>r.Radius+Combat[seat].Radius)continue;
                hand.Hit.Add(seat);
                OfferWhiplash(hand,clock);
                ApplyHit(hand.Source,seat,r.Damage,true,r.Effect);
                Vitals.GainEnergy(hand.Source,r.Gain);
                // The pull follows the hand's current heading, including on off-center hits.
                double range=Math.Max(0,(caster-Movement.OriginForPeer(seat)).Length()-r.Separation);
                AshkaKnockback(hand.Source,seat,heading,r.Knockback,r.Ability,range,range*r.SecondsPerUnit);
            }
            if(Orb!=null && Orb.Health>0 && hand.HitOrb!=Orb && (hand.Position-Orb.Position).Length()<=r.Radius+bakko.RuneRadius){
                hand.HitOrb=Orb;
                OfferWhiplash(hand,clock);
                double range=Math.Max(0,(caster-Orb.Position).Length()-r.Separation);
                double damage=ThornOrbDamage(hand.Source,r.Damage);
                PushOrb(hand.Source,r.Ability,r.Knockback,FromNative(heading),damage,clock,range,range*r.SecondsPerUnit);
                DamageOrb(hand.Source,damage);
            }
            if((caster-hand.Position).Length()<=r.Stop){
                if(ClutchEnded!=null)ClutchEnded(hand);
                hands.RemoveAt(i);
            }else if(ClutchPosition!=null)ClutchPosition(hand,false);
        }
    }
}
