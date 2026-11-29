using System;
using MathCore;

internal sealed partial class TeamArenaWorld {
    sealed class WhipState {
        internal bool Window,Spent,Spinning;
        internal double WindowEnd,SpinStart;
        internal int Released,Pulses;
        internal Vector2[] ReleasePositions;
    }
    WhipState[] whips;
    internal event Action<int,bool,bool,int> WhiplashEffect;
    internal bool WhiplashWindow(int seat){return whips[seat]!=null && whips[seat].Window;}
    bool WhiplashAvailable(int seat){
        return WhiplashWindow(seat) && !whips[seat].Spent && sunriseClock<whips[seat].WindowEnd;
    }
    void EndWhipEffect(int seat,bool window,int reason){
        if(window)whips[seat].Window=false;else whips[seat].Spinning=false;
        if(WhiplashEffect!=null)WhiplashEffect(seat,window,false,reason);
    }
    void ResetWhiplash(){
        if(whips!=null)for(int i=0;i<whips.Length;i++){
            if(WhiplashWindow(i))EndWhipEffect(i,true,0);
            if(whips[i]!=null && whips[i].Spinning)EndWhipEffect(i,false,0);
        }
        whips=new WhipState[teams.Length];
    }
    void OfferWhiplash(ClutchHand hand,double clock){
        int seat=hand.Source;
        if(hand.OfferedRecast || !IsAlive(seat) || Array.IndexOf(equippedRites[seat],StockThornRules.WhiplashRite)<0)return;
        hand.OfferedRecast=true;
        whips[seat]=new WhipState{Window=true,WindowEnd=clock+thornRules.Whiplash.WindowDuration};
        if(WhiplashEffect!=null)WhiplashEffect(seat,true,true,0);
    }
    void StartWhiplash(int seat,int tick,double clock){
        var w=whips[seat];
        if(w==null || !w.Window || w.Spent)return;
        w.Spent=true;w.Spinning=true;w.Released=tick;w.SpinStart=priorRootClock;
        w.ReleasePositions=(Vector2[])previousBoltTargets.Clone();
        w.WindowEnd=clock+thornRules.Whiplash.Recovery;
        if(WhiplashEffect!=null)WhiplashEffect(seat,false,true,0);
    }
    void AdvanceWhiplash(int tick,double clock){
        for(int seat=0;seat<whips.Length;seat++){
            var w=whips[seat];if(w==null)continue;
            bool alive=IsAlive(seat);
            if(w.Window && (!alive || clock+.000001>=w.WindowEnd)){
                // A recast that has already begun can finish its windup at the window boundary.
                bool casting=alive && Thorn[seat].Winding && Thorn[seat].Current==thornRules.Whiplash;
                if(!casting)EndWhipEffect(seat,true,983730920);
            }
            if(w.Spinning && !alive)EndWhipEffect(seat,false,0);
            if(w.Spinning && tick>w.Released){
                var r=thornRules.Whiplash;
                while(w.Pulses<r.Pulses && clock+.000001>=w.SpinStart+r.Duration*w.Pulses/(r.Pulses-1)){
                    WhiplashPulse(seat,tick,clock,w.Pulses==0?w.ReleasePositions:previousBoltTargets);w.Pulses++;
                }
                if(w.Pulses==r.Pulses)EndWhipEffect(seat,false,-1711836732);
            }
            if(!w.Window && !w.Spinning)whips[seat]=null;
        }
    }
    void WhiplashPulse(int source,int tick,double clock,Vector2[] contacts){
        var r=thornRules.Whiplash;
        var center=contacts[source];
        double damage=(double)r.Damage/r.Pulses;
        for(int target=0;target<teams.Length;target++){
            if(teams[target]==teams[source] || !IsAlive(target) || Untargetable(target))continue;
            var delta=contacts[target]-center;
            if(delta.Length()>r.Radius+Combat[target].Radius || BlockMelee(source,target))continue;
            ApplyHit(source,target,damage,true,r.Effect);
            if(!IsAlive(target))continue;
            var offset=Movement.OriginForPeer(target)-Movement.OriginForPeer(source);
            var direction=offset.LengthSquared()>.000001f?offset.Normalized:ToNative(Thorn[source].Heading);
            // Retail endpoints include the victim's movement input at impact, scaled by half the push range.
            var inputOffset=Movement.MoveInputForPeer(target,tick)*(float)(r.PushRange*.5);
            AshkaKnockback(source,target,direction,r.Knockback,r.Ability,r.PushRange,r.PushDuration,inputOffset);
            Thorn[source].ApplyBarbs(source,target,tick,r);
        }
        if(Orb!=null && Orb.Health>0 && (Orb.Position-center).Length()<=r.Radius+bakko.RuneRadius){
            var delta=Orb.Position-center;
            var direction=delta.LengthSquared()>.000001f?FromNative(delta.Normalized):Thorn[source].Heading;
            double orbDamage=ThornOrbDamage(source,damage);
            PushOrb(source,r.Ability,r.Knockback,direction,orbDamage,clock,r.PushRange,r.PushDuration);
            DamageOrb(source,orbDamage);
        }
    }
}
