using System;
using System.Linq;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class VesperRiteRegression
{
    static void Check(bool ok,string message)
    {
        if(!ok) throw new InvalidOperationException("Rite drill: "+message);
    }
    public static void Run(string kit)
    {
        var players=new NativeVesperPlayers(2);
        players.SetRites(0,"Long Memory","Passing Note");players.SetRites(1,"Quickstep");
        var support=new NativeVesperSupport(players);support.GainEnergy(0,25);
        var combat=new NativeVesperCombat(kit,true){
            ActorForPeer=players.ActorForPeer,OriginForPeer=players.OriginForPeer,HasRite=players.HasRite,
            GrantQuickstep=players.GrantQuickstep,DisplaceTo=players.DisplaceTo,
            FirstWallDistance=NativeVesperPlayers.FirstWallDistance,GainEnergy=support.GainEnergy,
            TrySpendEnergy=support.TrySpendEnergy};
        var dummy=new NativeSparringDummy(players,support,combat);dummy.Start(0);
        var prior=new InputFlags[2];
        var positions=new float[430,2];
        for(int tick=0;tick<430;tick++) {
            for(int peer=0;peer<2;peer++) {
                var data=new ClientInputData();int actor=players.ActorForPeer(peer);
                VesperRiteInput.Apply(tick,0,actor,players.OriginForPeer(peer),ref data);
                var input=new NativeTrainingInput{Actor=new GameObjectId((uint)actor,1),
                    Hover=data.HoveredGameObject,Ack=tick,Movement=data.InputDirection,
                    Direction=data.AimDirection,AimLength=data.AimLength,Held=data.InputFlags,Pressed=data.InputFlags&~prior[peer]};
                prior[peer]=input.Held;players.Accept(peer,tick,input);
                if(input.Pressed!=0) {support.Press(peer,tick,input);combat.Press(peer,tick,input);}
            }
            players.Advance(tick);support.Advance(tick);combat.Advance(tick);dummy.Advance(tick);
            for(int i=0;i<2;i++) positions[tick,i]=players.OriginForPeer(i).Y;
        }
        var mark=combat.Cues.Where(c=>c.Kind==VesperCue.Action.Mark).ToList();
        Check(mark.Count==2 && mark.Single(c=>c.Actor==200).DurationTicks==330 &&
              mark.Single(c=>c.Actor==202).DurationTicks==270,"distinct native mark deadlines");
        foreach(var c in combat.Cues.Where(c=>c.Kind==VesperCue.Action.Unprimed))
            Check(c.Marks==((c.Actor==200 && c.Tick==363) ? 1 : 0),"expired vs live mark count");
        Check(combat.Cues.Count(c=>c.Kind==VesperCue.Action.Unprimed)==4,"two probes on both actors");
        Check(combat.Health==44 && support.HealthForPeer(0)==186,"one Chime each and loaded Canticle return");
        float[,] rates={{.16f,4f/30f},{4f/30f,4f/30f},{-4f/30f,-5f/30f}};
        int[] first={194,217,269}, last={203,228,295};
        for(int phase=0;phase<3;phase++) for(int i=0;i<2;i++) {
            float d=(positions[last[phase],i]-positions[first[phase],i])/(last[phase]-first[phase]);
            Check(Math.Abs(d-rates[phase,i])<.0001f,"held input speed phase "+phase+" peer "+i);
        }
        Console.WriteLine("PASS rite inputs observed 4.8 vs 4 units/s after return, 4 vs 4 after expiry, 5 vs 4 after Echo Step and 11 vs 9-second mark lifetimes.");
    }
}
