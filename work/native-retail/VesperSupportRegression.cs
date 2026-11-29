using System;
using System.Linq;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class VesperSupportRegression
{
    sealed class Fixture
    {
        public readonly NativeVesperPlayers Players=new NativeVesperPlayers(2);
        public readonly NativeVesperSupport Support;
        public Fixture() {Support=new NativeVesperSupport(Players);}
        public void At(int peer,float x,float y) {Players.DisplaceTo(peer,new Vector2(x,y));}
        public void Cast(int tick,InputFlags ability,int target=202,int from=0)
        {
            Support.Press(from,tick,new NativeTrainingInput{
                Actor=new GameObjectId{Index=(uint)Players.ActorForPeer(from),Generation=1},
                Hover=new GameObjectId{Index=(uint)target,Generation=1},Pressed=ability,
                Direction=new Vector2(1,0),AimLength=6f});
        }
        public void Advance(int start,int end) {for(int t=start;t<=end;t++) Support.Advance(t);}
        public int Cues(VesperCue.Action kind) {return Support.Cues.Count(c=>c.Kind==kind);}
    }
    static void Check(bool value,string issue)
    {
        if(!value) throw new InvalidOperationException("Support regression: "+issue);
    }
    public static void Run(string kit)
    {
        Rescue(20,18); // Eight out, ten back.
        Rescue(5,11);  // Eight out, only three missing on return.
        var f=new Fixture();
        f.Cast(0,InputFlags.Ability5);
        Check(f.Support.Hit(1,4,4,true)==4,"windup opens too early");
        Check(f.Support.Hit(1,5,3,false)==3,"periodic damage should pass through");
        Check(f.Support.Hit(1,8,6,true)==0,"light direct hit should spend guard");
        Check(f.Support.Hit(1,9,9,true)==9 && f.Cues(VesperCue.Action.BellDrop)==1,"guard spent twice");
        f.Advance(9,20);
        Check(f.Cues(VesperCue.Action.BellSpent)==0,"actor camping on the drop collected");
        f.At(1,4,0);f.Advance(21,21);
        f.At(1,2,0);f.Advance(22,22);
        Check(f.Support.HealthForPeer(1)==180 && f.Cues(VesperCue.Action.BellSpent)==1,"reentry or six-point charge");
        f.At(1,4,0);f.Advance(23,23);f.At(1,2,0);f.Advance(24,24);
        Check(f.Cues(VesperCue.Action.BellSpent)==1,"duplicate pickup");

        f=new Fixture();
        f.Cast(0,InputFlags.Ability5);
        f.Cast(40,InputFlags.Ability5);
        Check(f.Support.Hit(1,47,22,true)==22 && f.Cues(VesperCue.Action.BellDrop)==0,
            "unused guard at exact expiry must drop nothing");
        f.Support.GainEnergy(0,1000);
        Check(f.Support.EnergyForPeer(0)==100 && f.Support.EnergyForPeer(1)==0,"independent clamped energy");
        f.Cast(60,InputFlags.EXAbility2);
        Check(f.Support.EnergyForPeer(0)==100,"shared cooldown charged energy");
        f.Cast(241,InputFlags.EXAbility2);
        Check(f.Support.EnergyForPeer(0)==75,"Sanctuary payment");
        Check(f.Support.Hit(0,246,22,true)==2 && f.Support.Hit(1,246,22,true)==22,
            "one shared guard on two actors");
        Check(f.Cues(VesperCue.Action.BellDrop)==1,"more than one linked bell");

        f=new Fixture();f.At(0,0,0);f.At(1,4,0);
        f.Support.GainEnergy(0,25);f.Cast(0,InputFlags.EXAbility2);
        Check(f.Support.Hit(0,5,3,true)==3 && f.Support.Hit(1,5,5,true)==0,"Sanctuary linked out-of-range caster");
        f.Advance(5,94);f.At(1,6,0);f.Advance(95,95);f.At(1,4,0);f.Advance(96,96);
        Check(f.Cues(VesperCue.Action.BellSpent)==0,"pickup after expiry");
        f=new Fixture();f.Cast(0,InputFlags.Ability6);
        Check(f.Cues(VesperCue.Action.Canticle)==0,"unfunded Canticle");
        f.At(0,-5,0);f.At(1,5,0);f.Support.GainEnergy(0,25);f.Cast(0,InputFlags.EXAbility2);
        Check(f.Support.EnergyForPeer(0)==25,"out-of-range guard charged energy");

        f=new Fixture();f.At(0,-2,0);f.At(1,0,0);
        f.Support.Hit(0,0,12,false);f.Support.Hit(1,0,12,false);
        f.Cast(1,InputFlags.Ability5);f.Support.Hit(1,6,16,true);
        f.At(1,2,0);f.Advance(7,7);
        f.At(0,0,0);f.At(1,0,0);f.Advance(8,8);
        Check(f.Support.HealthForPeer(0)==188 && f.Support.HealthForPeer(1)==178,
            "ties must resolve once in actor id order");

        f=new Fixture();f.Support.GainEnergy(0,25);f.Cast(0,InputFlags.Ability6);
        f.Cast(1,InputFlags.Interrupt);f.Advance(1,50);
        Check(f.Cues(VesperCue.Action.CanticleHeal)==0 && f.Support.EnergyForPeer(0)==0,"interrupted pulse");
        TeamIsolation();
        Sparring(kit);
        VesperRiteRegression.Run(kit);
        Console.WriteLine("PASS Hush, Sanctuary, Canticle, bell reentry, expiry, directed pickup, partial overheal, Passing Note, energy and sparring");
    }

    static void TeamIsolation()
    {
        var f=new Fixture();f.Support.AreAllies=(a,b)=>a==b;
        f.Support.GainEnergy(0,100);
        f.Cast(0,InputFlags.EXAbility2,202);
        Check(f.Support.EnergyForPeer(0)==100 && f.Cues(VesperCue.Action.Sanctuary)==0,"enemy selected for guard");
        f.Cast(1,InputFlags.EXAbility2,200);
        Check(f.Support.Hit(1,7,15,true)==15 && f.Support.Hit(0,7,22,true)==2,"linked guard on enemy");
        f.At(1,0,0);f.Advance(8,8);
        Check(f.Cues(VesperCue.Action.BellSpent)==0,"enemy stole their opponent's bell");
        f.Cast(9,InputFlags.Ability6);f.Advance(9,50);
        Check(f.Support.HealthForPeer(1)==175,"enemy healed by an opposing pulse");
    }

    static void Rescue(int injury,int expectedHeal)
    {
        var f=new Fixture();f.At(1,4,0);f.Players.SetRites(0,"Passing Note");
        f.Support.Hit(1,0,injury,false);f.Support.GainEnergy(0,25);f.Cast(0,InputFlags.Ability5);
        Check(f.Support.Hit(1,5,22,true)==6,"Hush must pass six excess damage");
        f.At(1,2,0);f.Advance(6,6);
        f.Cast(7,InputFlags.Ability6);f.Cast(8,InputFlags.Ability6);
        f.Advance(7,55);f.Support.Advance(55);
        Check(f.Support.HealthForPeer(1)==190-injury-6+expectedHeal && f.Support.EnergyForPeer(0)==0,"rescue health and energy");
        Check(f.Cues(VesperCue.Action.Canticle)==1 && f.Cues(VesperCue.Action.BellSpent)==1 &&
            f.Cues(VesperCue.Action.CanticleHeal)==2,"one outbound heal and one loaded return");
        int reward=f.Support.Cues.Last(c=>c.Kind==VesperCue.Action.CanticleHeal).Tick;
        var input=new NativeTrainingInput{Actor=new GameObjectId{Index=202,Generation=1},Movement=new Vector2(0,1),Ack=reward};
        f.Players.Accept(1,reward,input);f.Players.Advance(reward+1);
        Check(Math.Abs(f.Players.OriginForPeer(1).Y-.16f)<.0001f,"Passing Note move speed");
        input.Ack=reward+30;f.Players.Accept(1,reward+30,input);f.Players.Advance(reward+30);
        Check(Math.Abs(f.Players.OriginForPeer(1).Y-(.16f+4f/30f))<.0001f,"Passing Note expiry");
    }

    static void Sparring(string kit)
    {
        var f=new Fixture();
        var combat=new NativeVesperCombat(kit,true);
        var dummy=new NativeSparringDummy(f.Players,f.Support,combat);
        f.Support.GainEnergy(0,50);
        var previous=new InputFlags[2];
        for(int tick=-5;tick<=480;tick++) {
            if(tick==0) dummy.Start(0);
            for(int peer=0;peer<2;peer++) {
                var data=new ClientInputData();
                int actor=f.Players.ActorForPeer(peer);
                VesperSupportInput.Apply(tick,0,actor,ref data);
                var input=new NativeTrainingInput{
                    Actor=new GameObjectId((uint)actor,1),Hover=data.HoveredGameObject,
                    Direction=data.AimDirection,AimLength=data.AimLength,Movement=data.InputDirection,
                    Held=data.InputFlags,Pressed=data.InputFlags & ~previous[peer],Ack=tick};
                previous[peer]=data.InputFlags;
                if(f.Players.Accept(peer,tick,input) && input.Pressed!=0) f.Support.Press(peer,tick,input);
            }
            f.Players.Advance(tick);f.Support.Advance(tick);dummy.Advance(tick);dummy.Advance(tick);
            if(tick==30) Check(f.Support.HealthForPeer(0)==168,"first unsecured hit");
            if(tick==135) Check(f.Support.HealthForPeer(1)==184,"second hit into Hush");
            if(tick==200) Check(f.Support.HealthForPeer(0)==186 && f.Support.HealthForPeer(1)==190,"returning bell rescue");
            if(tick==345) Check(f.Support.HealthForPeer(0)==164 && f.Support.HealthForPeer(1)==190,"fourth hit dodged");
        }
        Check(f.Support.HealthForPeer(0)==162 && f.Support.EnergyForPeer(0)==0,"linked Sanctuary and energy");
        Check(f.Cues(VesperCue.Action.DummyWindup)==5 && f.Cues(VesperCue.Action.DummyImpact)==5,"one cue per attack phase");
        f=new Fixture();combat=new NativeVesperCombat(kit,true);
        dummy=new NativeSparringDummy(f.Players,f.Support,combat);f.At(0,7,-7);f.At(1,-7,-7);dummy.Start(1);
        for(int t=1;t<100;t++) dummy.Advance(t);
        Check(f.Cues(VesperCue.Action.DummyWindup)==0,"dummy targeted outside range");
        f.At(1,0,0);dummy.Advance(100);f.At(1,3,0);f.At(0,0,0);dummy.Advance(130);
        Check(f.Support.HealthForPeer(1)==190 && f.Support.HealthForPeer(0)==168,"ground point was not fixed or bystander missed");
    }
}
