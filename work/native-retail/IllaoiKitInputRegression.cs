using System;
using System.Linq;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class IllaoiKitInputRegression
{
    static void Require(bool value,string message) {
        if(!value) throw new InvalidOperationException("Illaoi input drill: "+message);
    }
    public static void Run(string kit,string maps) {
        var players=new NativeVesperPlayers(2);
        players.LoadTrainingMap(maps);
        players.SetRites(0,"Long Reach","Riptide","Stoneheart","Aftershock");
        var vitals=new NativeVesperSupport(players);
        vitals.GainEnergy(0,100);
        var duel=new NativeVesperDuel(kit,players,vitals,true);
        var held=new InputFlags[2];
        int shown=0;
        for(int t=0;t<=730;t++) {
            for(int peer=0;peer<2;peer++) IllaoiKitInput.ObservePosition(players.ActorForPeer(peer),players.OriginForPeer(peer));
            for(int peer=0;peer<2;peer++) {
                int actor=players.ActorForPeer(peer);
                var raw=new ClientInputData();
                VesperOffenseInput.Apply("illaoi-kit",t,0,actor,players.OriginForPeer(peer),ref raw);
                var sample=new NativeTrainingInput{Actor=new GameObjectId((uint)actor,1),Hover=raw.HoveredGameObject,
                    Ack=t,Direction=raw.AimDirection,AimLength=raw.AimLength,HasAimLength=true,Movement=raw.InputDirection,
                    Held=raw.InputFlags,Pressed=raw.InputFlags&~held[peer]};
                held[peer]=raw.InputFlags;
                if(players.Accept(peer,t,sample) && sample.Pressed!=0) duel.Press(peer,t,sample);
            }
            players.Advance(t);duel.Advance(t);
            if(duel.Cues.Count!=shown) {
                foreach(var e in duel.Cues.Skip(shown))
                    Console.WriteLine("Illaoi kit tick="+t+" event="+e.Kind+" f="+e.Flags+" d="+e.DurationTicks+
                        " hp="+vitals.HealthForPeer(1)+" casterHP="+vitals.HealthForPeer(0)+" energy="+vitals.EnergyForPeer(0));
                shown=duel.Cues.Count;
            }
        }
        var log=duel.Cues.ToArray();
        Func<VesperCue.Action,int[]> flags=kind=>log.Where(e=>e.Kind==kind).Select(e=>e.Flags).ToArray();
        Require(flags(VesperCue.Action.WakeInner).SequenceEqual(new[]{20}) && flags(VesperCue.Action.WakeOuter).SequenceEqual(new[]{0}),"two wake zones");
        Require(flags(VesperCue.Action.SpiritSpent).SequenceEqual(new[]{8,12}),"both spirit links");
        Require(flags(VesperCue.Action.BreakerStep).SequenceEqual(new[]{8}) && flags(VesperCue.Action.TentacleMend).Sum()>0,"dash and wall follow-up");
        Require(flags(VesperCue.Action.BraceCaught).SequenceEqual(new[]{8,8}) && flags(VesperCue.Action.BraceCounter).SequenceEqual(new[]{8,8}),"front and omni braces");
        Require(flags(VesperCue.Action.UndertowPull).SequenceEqual(new[]{6}),"outer-edge Undertow pull");
        Require(vitals.EnergyForPeer(0)==13 && vitals.HealthForPeer(1)>0,"resource accounting and living opponent");
    }
}
