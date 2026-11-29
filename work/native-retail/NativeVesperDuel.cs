using System;
using System.Collections.Generic;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

// A two-seat round. Each offensive solver follows exactly one opposing actor;
// both share the same movement roster and health/guard/energy ledger.
internal sealed class NativeVesperDuel
{
    readonly NativeVesperPlayers players;
    readonly NativeVesperSupport support;
    readonly NativeVesperCombat[] attacks=new NativeVesperCombat[2];
    readonly NativeIllaoiCombat illaoi;
    public readonly Queue<VesperCue> Cues=new Queue<VesperCue>();
    public int WinnerPeer { get; private set; }
    public bool Finished { get { return WinnerPeer>=0; } }
    int lastTick=-1;

    public NativeVesperDuel(string kit,NativeVesperPlayers players,NativeVesperSupport support,bool illaoiFirst=false)
    {
        if(players==null || players.Count!=2 || support==null) throw new ArgumentException("A duel requires two champion seats.");
        this.players=players;
        this.support=support;
        support.AreAllies=(a,b)=>a==b;
        WinnerPeer=-1;
        if(illaoiFirst) illaoi=new NativeIllaoiCombat(players,support);
        for(int i=0;i<2;i++) {
            if(illaoiFirst && i==0) continue;
            int victim=1-i;
            var combat=new NativeVesperCombat(kit,true);
            combat.ActorForPeer=players.ActorForPeer;
            combat.OriginForPeer=players.OriginForPeer;
            combat.DisplaceTo=players.DisplaceTo;
            combat.HasRite=players.HasRite;
            combat.GrantQuickstep=players.GrantQuickstep;
            combat.TrySpendEnergy=support.TrySpendEnergy;
            combat.GainEnergy=support.GainEnergy;
            combat.AliveForPeer=peer=>support.HealthForPeer(peer)>0;
            combat.FirstWallDistance=players.WallDistance;
            combat.BindOpponent(players.OriginForPeer(victim),
                ()=>(int)Math.Ceiling(support.HealthForPeer(victim)),
                (tick,damage)=>(int)Math.Ceiling(support.Hit(victim,tick,damage,true)),
                position=>players.DisplaceTo(victim,position));
            attacks[i]=combat;
        }
    }

    void Drain(Queue<VesperCue> source)
    {
        while(source.Count!=0) Cues.Enqueue(source.Dequeue());
    }

    void CheckWinner(int tick)
    {
        if(Finished) return;
        int loser=support.HealthForPeer(0)==0 ? 0 : support.HealthForPeer(1)==0 ? 1 : -1;
        if(loser<0) return;
        WinnerPeer=1-loser;
        int actor=players.ActorForPeer(WinnerPeer);
        var point=players.OriginForPeer(WinnerPeer);
        Cues.Enqueue(new VesperCue{Kind=VesperCue.Action.DuelWon,Actor=actor,Flags=players.ActorForPeer(loser),
            Tick=tick,X=point.X,Y=point.Y});
        Console.WriteLine("Duel won actor="+actor+" peer="+WinnerPeer+" defeated="+players.ActorForPeer(loser)+
            " hp="+support.HealthForPeer(WinnerPeer)+" tick="+tick);
    }

    void Collect(NativeVesperCombat combat,int tick)
    {
        Drain(support.Cues);
        if(illaoi!=null) Drain(illaoi.Cues);
        Drain(combat.Cues);
        CheckWinner(tick);
    }

    void TrackOpponents(int tick)
    {
        for(int i=0;i<2 && !Finished;i++) {
            if(attacks[i]==null) continue;
            attacks[i].ObserveTargetPosition(players.OriginForPeer(1-i),tick);
            Collect(attacks[i],tick);
        }
    }

    public void Press(int peer,int tick,NativeTrainingInput input)
    {
        if(Finished || peer<0 || peer>1 || input.Actor.Index!=players.ActorForPeer(peer) || input.Actor.Generation!=1) return;
        TrackOpponents(tick);
        if(Finished) return;
        if(illaoi!=null && peer==0) {
            illaoi.Press(tick,input);
            Drain(support.Cues);
            Drain(illaoi.Cues);
            CheckWinner(tick);
            TrackOpponents(tick);
            return;
        }
        support.Press(peer,tick,input);
        Drain(support.Cues);
        attacks[peer].Press(peer,tick,input);
        Collect(attacks[peer],tick);
        TrackOpponents(tick); // Immediately test any Step/Backbeat movement against the opponent's gate.
    }

    public void Advance(int tick)
    {
        if(Finished || tick<=lastTick) return;
        lastTick=tick;
        support.Advance(tick);
        Drain(support.Cues);
        TrackOpponents(tick);
        for(int i=0;i<2 && !Finished;i++) {
            if(i==0 && illaoi!=null) {
                illaoi.Advance(tick);
                Drain(support.Cues);
                Drain(illaoi.Cues);
                CheckWinner(tick);
                continue;
            }
            attacks[i].AdvanceProjectiles(tick);
            Collect(attacks[i],tick);
        }
        // Impacts from either seat are authoritative before either finisher releases.
        for(int i=0;i<2 && !Finished;i++) {
            if(attacks[i]==null) continue;
            attacks[i].ReleaseKnells(tick);
            Collect(attacks[i],tick);
        }
    }

    InputFlags botLast;
    int botStart=-1;
    public void SparInput(int tick)
    {
        if(illaoi==null || Finished) return;
        if(botStart<0) botStart=tick;
        int age=tick-botStart;
        var from=players.OriginForPeer(1);
        var delta=players.OriginForPeer(0)-from;
        float distance=delta.Length();
        var aim=distance>.001f?delta.Normalized:new Vector2(-1,0);
        var move=new Vector2(0,0);
        InputFlags held=InputFlags.None;
        Vector2 dodge;
        if(illaoi.TryReadThreat(tick,out dodge) && age%4!=0) {
            move=dodge;
            if(age%7==0) {held=InputFlags.Ability3;aim=dodge;distance=2f;}
        } else if(distance>5f) move=aim;
        if(held==0 && age%60<6) held=InputFlags.Ability1;
        if(held==0 && age%235>=180 && age%235<185) held=InputFlags.Ability7;
        if(move.Length()>.001f) held|=InputFlags.Move;
        var input=new NativeTrainingInput{Actor=new GameObjectId((uint)players.ActorForPeer(1),1),
            Hover=new GameObjectId((uint)players.ActorForPeer(0),1),Ack=tick,CommandEndTime=tick/30f,
            Direction=aim,AimLength=distance,HasAimLength=true,Movement=move,Held=held,Pressed=held & ~botLast};
        botLast=held;
        if(players.Accept(1,tick,input) && input.Pressed!=0) Press(1,tick,input);
    }
}
