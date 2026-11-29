using System;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class DodgeTrial
{
    static int Loss(InputFlags slot,int startMoving)
    {
        var players=new NativeVesperPlayers(2);
        var health=new NativeVesperSupport(players);
        health.AreAllies=(a,b)=>a==b;
        if(slot==InputFlags.EXAbility1) health.GainEnergy(0,25);
        var champ=new NativeIllaoiCombat(players,health);
        var east=new Vector2(1,0);
        var direction=slot==InputFlags.Ability1?east:new Vector2(0,1);
        for(int tick=1;tick<=40;tick++) {
            bool move=tick-1>=startMoving;
            players.Accept(1,tick,new NativeTrainingInput{Actor=new GameObjectId(202,1),Ack=tick,
                Held=move?InputFlags.Move:InputFlags.None,Movement=move?direction:new Vector2()});
            players.Advance(tick);
            if(tick==1) champ.Press(tick,new NativeTrainingInput{Actor=new GameObjectId(200,1),
                Pressed=slot,Direction=east,AimLength=2,HasAimLength=true});
            health.Advance(tick);
            champ.Advance(tick);
        }
        return 190-health.HealthForPeer(1);
    }
    static void Main()
    {
        foreach(var slot in new[]{InputFlags.Ability1,InputFlags.Ability2,InputFlags.EXAbility1}) {
            int latest=-1;
            int stationary=Loss(slot,100);
            for(int first=0;first<=22;first++) {
                int damage=Loss(slot,first);
                if(damage==0) {
                    if(latest!=first-1) throw new Exception("Unexpected discontinuity");
                    latest=first;
                } else if(damage!=stationary) throw new Exception("Unexpected damage");
            }
            Console.WriteLine("RESULT {0} stationary={1} latestWalkTick={2}",slot,stationary,latest);
        }
    }
}
