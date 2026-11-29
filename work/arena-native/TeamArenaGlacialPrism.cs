using System;
using Gameplay;

internal sealed partial class TeamArenaWorld {
    internal const int CrystallineLattice=1860604611,FigureSkating=1242961827,ArcticBlast=1304940929;
    internal sealed class PrismRules {
        internal readonly int Ability,Buff;
        internal readonly double Cast,Post,Cooldown,Miss,Range,Shield,Duration,Radius,Frost,Lattice,Haste,HasteDuration,Blast,BlastRadius;
        internal PrismRules(int ability,Func<int,string,double> get){
            Ability=ability;
            int single=(int)get(ability,"CastObject");Buff=(int)get(single,"ApplyBuffType");
            Cast=get(ability,"CastTime");Post=get(ability,"PostCastTime");Cooldown=get(ability,"Cooldown");Miss=get(ability,"MissCooldown");
            Range=get(single,"MaxRange");Shield=get(single,"ShieldAmount");Duration=get(Buff,"Duration");Radius=get(Buff,"Radius");Frost=get(Buff,"Frost");
            Lattice=get(CrystallineLattice,"BonusHealth");Haste=get(FigureSkating,"HasteFactor");HasteDuration=get(FigureSkating,"Duration");
            Blast=get(ArcticBlast,"Damage");BlastRadius=get(ArcticBlast,"Radius");
        }
    }
    sealed class PrismShieldState {
        internal int Source,Ability;
        internal double Start,Remaining;
        internal bool Skating,Blast;
    }
    PrismShieldState[] prisms;
    bool[] prismHasteHistory;
    internal event Action<int,int> PrismEnded;
    internal double PrismShield(int seat){return prisms[seat]==null?0:prisms[seat].Remaining;}
    internal bool HadPrismHaste(int seat){return prismHasteHistory[seat];}
    internal double PrismHaste(int seat){
        var p=prisms[seat];
        if(p==null || !p.Skating)return 0;
        return frostRules.Prism.Haste*Math.Max(0,1-(sunriseClock-p.Start)/frostRules.Prism.HasteDuration);
    }
    void ReleasePrism(int source,int tick){
        var c=Frost[source];var r=frostRules.Prism;
        c.Winding=false;c.Release=c.Clock;c.PostEnd=c.Clock+r.Post;
        int target=c.PrismTarget;
        bool valid=target>=0 && IsAlive(target) && !Untargetable(target) &&
            (Movement.OriginForPeer(source)-Movement.OriginForPeer(target)).Length()<=r.Range;
        double wait=valid?r.Cooldown:r.Miss;
        c.PrismReadyAt=c.Clock+wait;c.PrismReadyTick=tick+LeapTicks(wait);
        if(!valid)return;
        ApplyPrism(source,target,r.Ability,r.Shield,c.Clock);
    }
    void ApplyPrism(int source,int target,int ability,double amount,double clock){
        var r=frostRules.Prism;
        if(prisms[target]!=null)EndPrism(target,0,false);
        var rites=equippedRites[source];
        var shield=new PrismShieldState{Source=source,Ability=ability,Start=clock,Remaining=amount+(Array.IndexOf(rites,CrystallineLattice)>=0?r.Lattice:0),
            Skating=Array.IndexOf(rites,FigureSkating)>=0,Blast=Array.IndexOf(rites,ArcticBlast)>=0};
        prisms[target]=shield;prismHasteHistory[target]|=shield.Skating;
        if(AshkaStatus!=null)AshkaStatus(source,target,r.Buff,ability,r.Duration,Movement.OriginForPeer(target));
    }
    void EndPrism(int target,int reason,bool burst){
        var shield=prisms[target];prisms[target]=null;
        if(PrismEnded!=null)PrismEnded(target,reason);
        if(!burst)return;
        var r=frostRules.Prism;
        var center=Movement.OriginForPeer(target);
        for(int enemy=0;enemy<teams.Length;enemy++){
            if(teams[enemy]==teams[target] || !IsAlive(enemy) || Untargetable(enemy))continue;
            double radius=shield.Blast?r.BlastRadius:r.Radius;
            if((Movement.OriginForPeer(enemy)-center).Length()>radius+Combat[enemy].Radius)continue;
            if(shield.Blast)ApplyHit(shield.Source,enemy,r.Blast,true,r.Buff);
            if(IsAlive(enemy) && husks[enemy]==null)AddChill(shield.Source,enemy,shield.Ability,r.Frost,sunriseClock);
        }
    }
    void AdvancePrisms(double clock){
        for(int seat=0;seat<prisms.Length;seat++){
            var p=prisms[seat];
            if(p==null)continue;
            if(!IsAlive(seat))EndPrism(seat,0,false);
            else if(clock+.000001>=p.Start+frostRules.Prism.Duration)EndPrism(seat,1985281927,true);
        }
    }
    double AbsorbPrism(int seat,double damage){
        var p=prisms[seat];
        if(p==null || damage<=0)return damage;
        double absorbed=Math.Min(damage,p.Remaining);
        p.Remaining-=absorbed;
        if(p.Remaining<.000001)EndPrism(seat,-194620140,true);
        return damage-absorbed;
    }
}
