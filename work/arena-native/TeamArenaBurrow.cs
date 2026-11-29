using System;
using Gameplay;
using MathCore;

internal sealed partial class TeamArenaWorld {
    internal const int Lurker=473718270,Subterranean=1251618107;
    sealed class BurrowState {
        internal double Start,End,Haste;
        internal bool Recast;
        internal int SourceAbility;
    }
    BurrowState[] burrows;
    sealed class NetworkRide {
        internal int Owner;
        internal double Start,Duration;
        internal Vector2 From,To;
        internal bool Arrived;
    }
    NetworkRide[] networkRides;
    internal bool InRootNetwork(int seat){return networkRides[seat]!=null;}
    internal bool NetworkPhased(int seat){return InRootNetwork(seat) && !networkRides[seat].Arrived;}
    void StartNetwork(int seat,int tick,Vector2 heading,double length,double clock){
        var r=thornRules.Network;
        if(!Vitals.TrySpendEnergy(seat,r.Cost))return;
        var from=Movement.OriginForPeer(seat);
        var goal=Movement.TravelEndpoint(seat,from+heading*(float)Math.Max(0,Math.Min(r.Reach,length)));
        burrowReady[seat]=tick+LeapTicks(r.Cooldown);
        for(int i=0;i<ids.Length;i++){
            if(teams[i]!=teams[seat] || !IsAlive(i) || Untargetable(i))continue;
            var pos=Movement.OriginForPeer(i);
            if(i!=seat && (pos-from).Length()>r.Pickup+Combat[i].Radius)continue;
            var ride=new NetworkRide{Owner=seat,From=pos,To=i==seat?goal:Movement.TravelEndpoint(i,pos+(goal-from)),
                Start=clock,Duration=r.Travel};
            if(i!=seat)CancelForDisplacement(i,tick);
            networkRides[i]=ride;
            if(LeapStatus!=null)LeapStatus(seat,i,i==seat?r.Effect:r.AllyEffect,r.Ability,
                LeapTicks(r.Before+ride.Duration+r.After),ride.Duration,ride.To,i==seat?heading:new Vector2());
        }
    }
    void AdvanceNetwork(int tick,double clock){
        var r=thornRules.Network;
        for(int seat=0;seat<ids.Length;seat++){
            var ride=networkRides[seat];if(ride==null)continue;
            double progress=(clock-ride.Start-r.Before)/ride.Duration;
            if(IsAlive(seat) && !ride.Arrived){
                Movement.AdvanceFlight(seat,ride.From,ride.To,(float)r.Position.At(progress));
                if(progress>=1-.000001){
                    ride.Arrived=true;
                    if(seat==ride.Owner)EruptionHits(seat,tick,ride.To,r.Width,r.Damage,r.Effect,r.Ability,r.FlyTime,0);
                }
            }
            if(!IsAlive(seat) || clock+.000001>=ride.Start+r.Before+ride.Duration+r.After){
                networkRides[seat]=null;
                if(LeapStatusEnded!=null)LeapStatusEnded(seat==ride.Owner?r.Effect:r.AllyEffect,seat);
            }
        }
    }
    int[] burrowReady;
    internal bool Underground(int seat){return burrows[seat]!=null;}
    internal int BurrowReady(int seat){return burrowReady[seat];}
    internal event Action<int,double> BurrowShortened;
    internal event Action<int,int> BurrowEnded;
    internal event Action<int,int> BurrowDispelled;
    internal float BurrowSpeed(int seat){
        var b=burrows[seat];
        if(b==null)return 1;
        var r=thornRules.Burrow;
        double age=sunriseClock-b.Start,left=b.End-sunriseClock;
        if(age==0)return (float)b.Haste;
        double speed=r.DiveSpeed.At(age/r.Descent);
        if(left<r.Ascent)speed=Math.Min(speed,r.RiseSpeed.At(1-left/r.Ascent));
        return (float)(b.Haste*speed);
    }
    void AdvanceBurrows(int tick,double clock,double previous){
        var r=thornRules.Burrow;
        for(int seat=0;seat<teams.Length;seat++){
            if(Thorn[seat]==null)continue;
            var b=burrows[seat];
            if(b!=null && (!IsAlive(seat) || clock+.000001>=b.End)){
                burrows[seat]=null;
                if(BurrowEnded!=null)BurrowEnded(seat,IsAlive(seat)?-1194366619:0);
                if(IsAlive(seat))Erupt(seat,tick,b.SourceAbility);
                continue;
            }
            foreach(var sample in input[seat]){
                if((sample.Pressed&InputFlags.Ability3)==0 || ((sample.Pressed|sample.Held)&(InputFlags.EX|InputFlags.Interrupt))!=0)continue;
                if(b!=null){
                    if(!b.Recast && previous+r.Ascent<b.End){
                        b.Recast=true;b.End=previous+r.Ascent;
                        Thorn[seat].ShowBurrow(tick,true);
                        if(BurrowShortened!=null)BurrowShortened(seat,b.End-b.Start);
                    }
                }else if(IsAlive(seat) && CanAct(seat,tick) && tick>=burrowReady[seat]){
                    var rites=equippedRites[seat];bool lurker=Array.IndexOf(rites,r.Lurker)>=0;
                    double duration=r.Duration+(lurker?r.ExtraTime:0);
                    burrows[seat]=new BurrowState{Start=clock,End=clock+duration,SourceAbility=r.Ability,Haste=1+r.Haste+(Array.IndexOf(rites,r.Subterranean)>=0?r.ExtraHaste:0)};
                    burrowReady[seat]=tick+LeapTicks(r.Cooldown);
                    Thorn[seat].ShowBurrow(tick,false);
                    if(AshkaStatus!=null)AshkaStatus(seat,seat,r.Effect,r.Ability,duration,Movement.OriginForPeer(seat));
                    if(electricSlowEnd[seat]>clock || vaultSlowEnds[seat]>clock){
                        electricSlowEnd[seat]=0;vaultSlowEnds[seat]=0;
                        if(BurrowDispelled!=null)BurrowDispelled(seat,electricRules.Slow);
                    }
                    if(chills[seat]!=null){
                        chills[seat]=null;if(BurrowDispelled!=null)BurrowDispelled(seat,frostRules.Chill);
                    }
                    if(DeadSlow(seat)>0){
                        deadSlowEnd[seat]=0;
                        if(BurrowDispelled!=null)BurrowDispelled(seat,thornRules.Dead.Snare);
                    }
                }
                break;
            }
        }
    }
    void Erupt(int seat,int tick,int ability){
        var r=thornRules.Burrow;var origin=Movement.OriginForPeer(seat);
        int gain=r.Gain+(Array.IndexOf(equippedRites[seat],r.Subterranean)>=0?r.ExtraEnergy:0);
        EruptionHits(seat,tick,origin,r.Radius,r.Damage,r.Effect,ability,r.FlyTime,gain);
    }
    void EruptionHits(int seat,int tick,Vector2 origin,double radius,int damage,int effect,int ability,double fly,int gain){
        for(int enemy=0;enemy<teams.Length;enemy++){
            if(teams[enemy]==teams[seat] || !IsAlive(enemy) || Untargetable(enemy))continue;
            var pos=Movement.OriginForPeer(enemy);
            if((pos-origin).Length()>radius+Combat[enemy].Radius)continue;
            ApplyHit(seat,enemy,damage,true,effect);
            if(gain!=0)Vitals.GainEnergy(seat,gain);
            if(!IsAlive(enemy) || husks[enemy]!=null)continue;
            StunUntil(enemy,tick+LeapTicks(fly));
            if(AshkaStatus!=null)AshkaStatus(seat,enemy,thornRules.Burrow.Flying,ability,fly,pos);
        }
    }
}
