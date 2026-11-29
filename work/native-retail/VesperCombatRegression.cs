using System;
using System.Linq;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

// Exercises the same Press/Advance hit solver, cue queue and kit used by the live host.
internal static class VesperCombatRegression
{
    static readonly Vector2 north=new Vector2(0f,1f), east=new Vector2(1f,0f);
    sealed class Fixture
    {
        public NativeVesperCombat Combat;
        public NativeVesperPlayers Players;
        public NativeVesperSupport Support;
        public Vector2[] Positions={new Vector2(0f,0f),new Vector2(0f,0f)};
        int lastTick;
        public Fixture(string kit,bool nativePlayers=false) {
            Combat=new NativeVesperCombat(kit,true);
            Combat.ActorForPeer=peer=>200+peer*2;
            Combat.OriginForPeer=peer=>Positions[peer];
            if(nativePlayers) {
                Players=new NativeVesperPlayers(2);
                Support=new NativeVesperSupport(Players);
                Combat.GainEnergy=Support.GainEnergy;
                Combat.TrySpendEnergy=Support.TrySpendEnergy;
                Combat.ActorForPeer=Players.ActorForPeer;
                Combat.OriginForPeer=Players.OriginForPeer;
                Combat.HasRite=Players.HasRite;
                Combat.GrantQuickstep=Players.GrantQuickstep;
                Combat.DisplaceTo=Players.DisplaceTo;
                Combat.FirstWallDistance=NativeVesperPlayers.FirstWallDistance;
            }
        }
        public void To(int tick) {
            while(lastTick<tick) {
                lastTick++;
                if(Players!=null) Players.Advance(lastTick);
                Combat.Advance(lastTick);
            }
        }
        public void Cast(int tick,InputFlags flag,Vector2 aim,int peer=0,int asActor=0,float aimLength=-1f) {
            To(tick);
            int id=asActor!=0?asActor:Combat.ActorForPeer(peer);
            float cursor=aimLength==-1f ? (flag==InputFlags.Ability2?3f:5.5f) : aimLength;
            Combat.Press(peer,tick,new NativeTrainingInput{Actor=new GameObjectId((uint)id,1),Direction=aim,AimLength=cursor,HasAimLength=true,Pressed=flag});
        }
        public int Count(VesperCue.Action kind) {return Combat.Cues.Count(c=>c.Kind==kind);}
        public void Assert(int hp,int spends,int marks,string message) {
            Check(Combat.Health==hp && Count(VesperCue.Action.ForkSpent)==spends && Count(VesperCue.Action.Mark)==marks,message);
        }
    }

    static void Check(bool valid,string message) {
        if(!valid) throw new InvalidOperationException(message);
    }

    static void OneBank(string kit) {
        var f=new Fixture(kit);
        f.Cast(100,InputFlags.Ability2,north);
        var plant=f.Combat.Cues.Single();
        Check(plant.Kind==VesperCue.Action.Undertone && plant.X==0f && plant.Y==3f,"fork placement");
        f.Positions[0]=new Vector2(-2f,3f);
        f.Cast(117,InputFlags.Ability1,east);
        f.Positions[0]=new Vector2(-6f,0f); // Moving after casting cannot drag a bolt.
        f.To(150);
        f.Assert(52,1,1,"one bank and exactly one hit");
        var bend=f.Combat.Cues.Single(c=>c.Kind==VesperCue.Action.ForkSpent);
        var mark=f.Combat.Cues.Single(c=>c.Kind==VesperCue.Action.Mark);
        Check(mark.Marks==1 && mark.X==0 && mark.Y==4 && mark.Tick>=bend.Tick && bend.Heading==plant.Heading,"mark and cue fields");
        f.Positions[0]=new Vector2(-2f,3f);
        f.Cast(151,InputFlags.Ability1,east);
        f.To(180);
        f.Assert(52,1,1,"spent fork cannot bank a second Chime");
    }

    static void MissAndExpiry(string kit) {
        var f=new Fixture(kit);
        f.Positions[0]=new Vector2(0f,0f);
        f.Cast(100,InputFlags.Ability2,east); // Fork (3,0), pointing away from dummy.
        f.Positions[0]=new Vector2(3f,-2f);
        f.Cast(117,InputFlags.Ability1,north);
        f.To(150); f.Assert(60,1,0,"outgoing miss still spends fork");
        f=new Fixture(kit);
        f.Cast(100,InputFlags.Ability2,north);
        f.Positions[0]=new Vector2(-2f,3f);
        f.Cast(103,InputFlags.Ability1,east); // Enters fork radius on tick 116, before arming.
        f.To(116); f.Assert(60,0,0,"fork cannot fire early");
        f=new Fixture(kit);
        f.Cast(100,InputFlags.Ability2,north);
        f.Positions[0]=new Vector2(-2f,2.51f);
        f.Cast(130,InputFlags.Ability1,east); f.To(160);
        f.Assert(60,0,0,"incoming near miss leaves fork armed");
        f.Positions[0]=new Vector2(-2f,3f);
        f.Cast(200,InputFlags.Ability1,east);
        f.To(235); f.Assert(60,0,0,"contact on exact expiry tick 213 cannot spend fork");
        f=new Fixture(kit);
        f.Cast(100,InputFlags.Ability2,north);
        f.Positions[0]=new Vector2(-2f,3f);
        f.Cast(199,InputFlags.Ability1,east);
        f.To(230); f.Assert(52,1,1,"contact one tick before expiry banks even if damage lands after expiry");
    }

    static void OwnershipAndWalls(string kit) {
        var f=new Fixture(kit);
        f.Cast(100,InputFlags.Ability2,north,0,202);
        Check(f.Count(VesperCue.Action.Undertone)==0,"peer cannot plant as another actor");
        f.Cast(101,InputFlags.Ability2,north,1);
        f.Cast(102,InputFlags.Ability2,east,1);
        Check(f.Count(VesperCue.Action.Undertone)==1,"a cooldown retry cannot replace the fork");
        f.Positions[0]=f.Positions[1]=new Vector2(-2f,3f);
        f.Cast(120,InputFlags.Ability1,east,0); f.To(150);
        f.Assert(60,0,0,"another caster cannot spend an owner's fork");
        f.Cast(151,InputFlags.Ability1,east,1); f.To(180); f.Assert(52,1,1,"owner banks");
        Check(f.Combat.Cues.Where(c=>c.Kind!=VesperCue.Action.Chime).All(c=>c.Actor==202),"owner ID replicated");
        foreach(bool incoming in new[]{true,false}) {
            f=new Fixture(kit);
            f.Cast(100,InputFlags.Ability2,north);
            f.Combat.FirstWallDistance=(p,d,s)=> {
                // A vertical wall across the incoming lane or a horizontal wall across the outgoing lane.
                if(incoming && d.X>.99f && Math.Abs(p.Y-3f)<.01f) return (-1f-p.X)/d.X;
                if(!incoming && d.Y>.99f && Math.Abs(p.X)<.01f) return (3.2f-p.Y)/d.Y;
                return float.PositiveInfinity;
            };
            f.Positions[0]=new Vector2(-2f,3f);
            f.Cast(117,InputFlags.Ability1,east); f.To(150);
            f.Assert(60,incoming?0:1,0,incoming?"wall blocks incoming leg":"wall blocks banked leg");
        }
        f=new Fixture(kit);
        f.Cast(100,InputFlags.Ability2,north);
        f.Combat.FirstWallDistance=(p,d,s)=>d.Y>0f && p.Y<=2.8f ? (2.8f-p.Y)/d.Y : float.PositiveInfinity;
        f.Positions[0]=new Vector2(-2f,2.7f);
        f.Cast(117,InputFlags.Ability1,east); f.To(150);
        f.Assert(60,0,0,"a grazing note cannot bank through the wall separating it from the fork");
    }

    static void RangeAndPriority(string kit) {
        var f=new Fixture(kit);
        f.Positions[0]=new Vector2(0f,-4f);
        f.Cast(100,InputFlags.Ability2,north);
        f.Positions[0]=new Vector2(-5f,-1f);
        f.Cast(117,InputFlags.Ability1,east); f.To(150);
        f.Assert(52,1,1,"two extra units of bank range can reach a target outside the original eight");
        f=new Fixture(kit);
        f.Positions[0]=new Vector2(0f,-7.8f);
        f.Cast(100,InputFlags.Ability2,north);
        f.Positions[0]=new Vector2(-1f,-4.8f);
        f.Cast(117,InputFlags.Ability1,east); f.To(150);
        f.Assert(60,1,0,"outgoing distance remains capped at eight");
        f=new Fixture(kit);
        f.Positions[0]=new Vector2(0f,3f);
        f.Cast(100,InputFlags.Ability2,north);
        f.Positions[0]=new Vector2(0f,0f);
        f.Cast(117,InputFlags.Ability1,north); f.To(150);
        f.Assert(52,0,1,"dummy intercepting the incoming note preserves the fork");
    }

    static void RingTheEcho(string kit) {
        var f=new Fixture(kit,true);
        var players=f.Players;
        players.SetRites(0,"Aftertone");
        players.DisplaceTo(0,new Vector2(-3f,2f));
        f.Cast(100,InputFlags.Ability2,east);  // (0,2), aimed east, on the eventual Ring path
        players.DisplaceTo(0,new Vector2(0f,0f));
        f.Cast(120,InputFlags.Ability3,east);
        Check((players.OriginForPeer(0)-new Vector2(5.5f,0f)).Length()<.001f,"outward dash");
        var west=new Vector2(-1f,0f);
        f.Cast(122,InputFlags.Ability1|InputFlags.Ability3,west);
        f.Cast(123,InputFlags.Ability1,west);
        Check(f.Count(VesperCue.Action.RingEcho)==1 && f.Count(VesperCue.Action.Backbeat)==0 &&
            f.Count(VesperCue.Action.Chime)==0,"shared cooldown and simultaneous echo reservation");
        players.DisplaceTo(0,new Vector2(0f,5.5f)); // Release heading must follow actual endpoint.
        f.To(133);
        Check(f.Count(VesperCue.Action.EchoRelease)==0 && f.Combat.Health==60,"12 tick windup");
        f.To(150); f.Assert(52,0,1,"Ring ignores tuning forks and damages one dummy once");
        var released=f.Combat.Cues.Single(c=>c.Kind==VesperCue.Action.EchoRelease);
        Check(released.Tick==134 && released.Heading==VesperCue.Angle(0f,1f),"release position sampled on release tick");
        f=new Fixture(kit,true);
        f.Cast(100,InputFlags.Ability3,north);
        f.Cast(101,InputFlags.Ability1,new Vector2(0f,-1f));
        f.Cast(107,InputFlags.Interrupt,east);
        f.To(120); f.Assert(60,0,0,"interrupted Ring cannot deal damage");
        Check(f.Count(VesperCue.Action.EchoRelease)==0,"interrupted cast never releases");
        f.Cast(121,InputFlags.Ability1,new Vector2(0f,-1f));
        Check(f.Count(VesperCue.Action.Chime)==1 && f.Count(VesperCue.Action.RingEcho)==1,"interrupt spends echo");
        f=new Fixture(kit,true);
        f.Cast(100,InputFlags.Ability3,north,aimLength:2f);
        f.Cast(101,InputFlags.Ability1,new Vector2(0f,-1f),aimLength:2f);
        f.To(132); f.Assert(60,0,0,"Ring stops at release position before the farther dummy");
    }

    static void OwnedReturns(string kit) {
        var f=new Fixture(kit,true);
        f.Players.SetRites(0,"Aftertone");
        f.Players.SetRites(1,"Quickstep");
        f.Cast(100,InputFlags.Ability3,north,0);
        f.Cast(100,InputFlags.Ability3,north,1);
        var noAim=new Vector2(0f,0f);
        f.Cast(104,InputFlags.Ability3,noAim,1);
        f.Cast(105,InputFlags.Ability3,noAim,0);
        f.Cast(106,InputFlags.Ability3,noAim,0);
        f.Assert(48,0,1,"only Aftertone returns, one crossing, one mark");
        Check(f.Count(VesperCue.Action.Backbeat)==1 && f.Combat.Cues.Last().Actor==200 &&
            f.Players.OriginForPeer(0).Length()<.001f && Math.Abs(f.Players.OriginForPeer(1).Y-5.5f)<.001f,"peer-specific loadouts, displacement and cue owner");
        var move=new NativeTrainingInput{Actor=new GameObjectId(202,1),Movement=east,Held=InputFlags.Move,Ack=1};
        f.Players.Accept(1,106,move);
        f.To(107);
        Check(Math.Abs(f.Players.OriginForPeer(1).X-(2f+5f/30f))<.001f,"equipped Quickstep increases walking speed");
        f=new Fixture(kit,true);
        f.Players.SetRites(1,"Aftertone");
        f.Cast(100,InputFlags.Ability3,north,1);
        f.Players.DisplaceTo(1,new Vector2(2f,6.5f));
        f.Cast(103,InputFlags.Ability3,noAim,1);
        Check(f.Count(VesperCue.Action.Backbeat)==0,"out of range preserves echo");
        f.Players.DisplaceTo(1,new Vector2(2f,4f));
        f.Cast(104,InputFlags.Ability3,noAim,1);
        Check(f.Count(VesperCue.Action.Backbeat)==1 && f.Combat.Cues.Last().Actor==202,"return becomes available when owner is in range");
        f=new Fixture(kit,true);
        f.Players.SetRites(0,"Aftertone");
        f.Cast(100,InputFlags.Ability3,north);
        f.Combat.FirstWallDistance=(p,d,s)=>d.Y<-.99f ? (4.8f-p.Y)/d.Y : float.PositiveInfinity;
        f.Cast(104,InputFlags.Ability3,noAim);
        f.Assert(60,0,0,"wall clips return before dummy");
        Check(Math.Abs(f.Players.OriginForPeer(0).Y-4.8f)<.001f && f.Count(VesperCue.Action.Backbeat)==1,"wall-clipped position");
    }

    static void EchoLifetimeAndReset(string kit) {
        var f=new Fixture(kit,true);
        f.Cast(100,InputFlags.Ability3,north,aimLength:4f);
        f.Cast(101,InputFlags.Ability1,new Vector2(0,-1f),aimLength:5f);
        Check(f.Count(VesperCue.Action.RingEcho)==0 && f.Count(VesperCue.Action.Chime)==1,"cursor beyond echo is an ordinary Chime");
        f.Cast(205,InputFlags.Ability3,east,aimLength:2f);
        var at=f.Players.OriginForPeer(0);
        var dir=new Vector2(-at.X,-at.Y);
        f.Cast(206,InputFlags.Ability1,dir.Normalized,aimLength:dir.Length());
        Check(f.Count(VesperCue.Action.RingEcho)==0,"fresh outward dash replaces old echo");
        f.Cast(221,InputFlags.Ability1,new Vector2(-1f,0f),aimLength:2f);
        Check(f.Count(VesperCue.Action.RingEcho)==1,"latest echo rings");
        f=new Fixture(kit,true);
        f.Cast(100,InputFlags.Ability3,north);
        f.Cast(220,InputFlags.Ability1,new Vector2(0f,-1f));
        Check(f.Count(VesperCue.Action.RingEcho)==0 && f.Count(VesperCue.Action.Chime)==1,"exact echo expiry");
        f=new Fixture(kit,true);
        f.Players.SetRites(0,"Aftertone");
        f.Cast(100,InputFlags.Ability1,north);
        f.To(119); f.Assert(52,0,1,"old target marks");
        f.Cast(120,InputFlags.Ability1,north);
        f.Cast(121,InputFlags.Ability3,north);
        f.Combat.ResetDummy();
        f.To(145);
        Check(f.Combat.Health==60,"reset clears in-flight bolts");
        f.Cast(146,InputFlags.Ability3,new Vector2(0,0));
        Check(f.Combat.Health==48 && f.Combat.Cues.Last().Kind==VesperCue.Action.Mark && f.Combat.Cues.Last().Marks==1,
              "reset clears old marks but preserves active echo and loadout");
        f.Cast(150,InputFlags.Ability3,east);
        Check(f.Count(VesperCue.Action.EchoStep)==1,"reset preserved outward cooldown");
    }

    static void TollgateGeometry(string kit) {
        var f=new Fixture(kit,true);
        f.Cast(100,InputFlags.Ability4,north,aimLength:4f);
        f.To(111);
        f.Players.DisplaceTo(1,new Vector2(0f,3f)); f.Cast(112,InputFlags.Ability3,north,peer:1);
        f.To(115); f.Assert(60,0,0,"stationary dummy and moving ally leave gate intact");
        var world=f.Combat;
        world.MoveDummyTo(new Vector2(0f,4.5f),116,false,false);
        f.Assert(60,0,0,"dummy spawned on the gate has no prior side");
        world.MoveDummyTo(new Vector2(0f,4f),117,false,false);
        world.MoveDummyTo(new Vector2(.5f,4f),118,false,false);
        world.MoveDummyTo(new Vector2(.5f,4.4f),119,false,false);
        f.Assert(60,0,0,"walking along then returning to same side cannot cross");
        world.MoveDummyTo(new Vector2(2f,4.4f),120,false,false);
        world.MoveDummyTo(new Vector2(2f,3.5f),121,false,false);
        f.Assert(60,0,0,"bypassing finite gate end");
        world.MoveDummyTo(new Vector2(0f,5f),122,true,false);
        world.MoveDummyTo(new Vector2(0f,3f),123,false,true);
        f.Assert(60,0,0,"blink and invulnerability crossings do not spend");
        world.MoveDummyTo(new Vector2(0f,4f),124,false,false);
        world.MoveDummyTo(new Vector2(0f,5f),125,false,false);
        f.Assert(54,0,1,"opposite exit from a shared exact-line sample crosses once");
        world.MoveDummyTo(new Vector2(0f,3f),126,false,false);
        Check(f.Count(VesperCue.Action.GateSpent)==1 && world.Health==54,"spent gate stays spent");
        f=new Fixture(kit,true);
        f.Cast(100,InputFlags.Ability4,north,aimLength:4.5f);
        f.Combat.MoveDummyTo(new Vector2(0f,5.5f),110,false,false);
        f.To(201);
        f.Combat.MoveDummyTo(new Vector2(0f,3f),201,false,false);
        f.Assert(60,0,0,"early and exact-expiry crossings do not trigger");
    }

    static void DiscordInteraction(string kit) {
        var f=new Fixture(kit,true);
        f.Cast(90,InputFlags.EXAbility1,north);
        Check(f.Count(VesperCue.Action.Discord)==0 && f.Support.EnergyForPeer(0)==0,"Discord checks energy before casting");
        // Earn energy on the first generation through real confirmed Chime impacts.
        for(int tick=100;tick<180;tick+=20) f.Cast(tick,InputFlags.Ability1,north);
        f.To(182);
        Check(f.Support.EnergyForPeer(0)==32 && f.Combat.Health==28,"four ordinary hits generate energy");
        f.Combat.ResetDummy();
        f.Cast(190,InputFlags.Ability1,north); f.Cast(210,InputFlags.Ability1,north);
        f.Cast(215,InputFlags.Ability4,north,aimLength:4.75f);
        f.Cast(230,InputFlags.EXAbility1,north);
        f.Cast(231,InputFlags.Ability2,north);
        f.To(256);
        var disc=f.Combat.Cues.Single(c=>c.Kind==VesperCue.Action.DiscordDisc);
        Check(disc.Marks==1 && f.Support.EnergyForPeer(0)==23 && f.Combat.Health==32 &&
              f.Count(VesperCue.Action.Undertone)==0,"Discord spends 25 energy and one owner mark; shared M2 cooldown");
        Check((f.Combat.DummyPosition-NativeVesperCombat.TrainingDummyPosition).Length()<.001f,
              "pulse waits eighteen ticks from impact");
        f.To(disc.Tick+18);
        Check(f.Count(VesperCue.Action.DiscordPulse)==1 && f.Count(VesperCue.Action.GateSpent)==1 &&
              f.Combat.Health==26 && f.Combat.Cues.Last().Marks==2 &&
              Math.Abs(f.Combat.DummyPosition.Y-5.5f)<.001f,"Discord displacement really crosses Tollgate and restores one mark");
        f=new Fixture(kit,true);
        f.Support.GainEnergy(0,25);
        f.Cast(100,InputFlags.Ability1,north,peer:1); // peer 1 has x=2, aim corrected below
        f.Players.DisplaceTo(1,new Vector2(0f,0f));
        f.Cast(122,InputFlags.Ability1,north,peer:1);
        f.Cast(150,InputFlags.EXAbility1,north);
        f.To(190);
        Check(f.Count(VesperCue.Action.DiscordDisc)==0 && f.Combat.Health==40,"Discord cannot spend another caster's mark");
        f=new Fixture(kit,true);
        f.Support.GainEnergy(0,25);
        f.Cast(100,InputFlags.Ability1,north);
        f.Cast(123,InputFlags.EXAbility1,north);
        f.To(144);
        f.Combat.MoveDummyTo(new Vector2(2f,4f),145,false,false);
        f.To(175);
        Check(f.Combat.Health==40 && (f.Combat.DummyPosition-new Vector2(2f,4f)).Length()<.001f,
              "enemy outside disc radius avoids knockback and pulse deals no damage");
    }

    static void LongMemory(string kit) {
        var f=new Fixture(kit,true);
        f.Players.DisplaceTo(1,new Vector2(0f,0f));
        f.Players.SetRites(1,"Long Memory");
        f.Cast(100,InputFlags.Ability1,north);
        f.Cast(100,InputFlags.Ability1,north,peer:1);
        f.To(140);
        var marks=f.Combat.Cues.Where(c=>c.Kind==VesperCue.Action.Mark).ToArray();
        Check(marks.Length==2 && marks[0].DurationTicks==270 && marks[1].DurationTicks==330,"Long Memory belongs to the equipped caster");
        f.Cast(387,InputFlags.Ability7,north);
        f.Cast(387,InputFlags.Ability7,north,peer:1);
        var rejected=f.Combat.Cues.Where(c=>c.Kind==VesperCue.Action.Unprimed).ToArray();
        Check(rejected.Length==2 && rejected[0].Marks==0 && rejected[1].Marks==1,"only the extended mark survives the ordinary deadline");
    }

    static void NativeChoreography(string kit,string mode) {
        var f=new Fixture(kit,true);
        f.Players.SetRites(0,"Aftertone"); f.Players.SetRites(1,"Quickstep");
        var last=new InputFlags[2];
        const int start=560;
        for(int tick=start-5;tick<start+221;tick++) {
            f.To(tick);
            for(int peer=0;peer<2;peer++) {
                var raw=new ClientInputData();
                int own=f.Players.ActorForPeer(peer);
                VesperOffenseInput.Apply(mode,tick,start,own,f.Players.OriginForPeer(peer),ref raw);
                var input=new NativeTrainingInput { Actor=new GameObjectId((uint)own,1), Ack=tick,
                    Direction=raw.AimDirection, AimLength=raw.AimLength, Movement=raw.InputDirection,
                    Hover=raw.HoveredGameObject, Held=raw.InputFlags, Pressed=raw.InputFlags & ~last[peer] };
                last[peer]=raw.InputFlags;
                if(f.Players.Accept(peer,tick,input) && input.Pressed!=0) f.Combat.Press(peer,tick,input);
            }
        }
        if(mode=="knell") {
            var fail=f.Combat.Cues.Single(c=>c.Kind==VesperCue.Action.KnellFailed);
            var release=f.Combat.Cues.Single(c=>c.Kind==VesperCue.Action.KnellRelease);
            var plant=f.Combat.Cues.Single(c=>c.Kind==VesperCue.Action.Undertone);
            Check(f.Combat.Health==0 && f.Count(VesperCue.Action.Knell)==2 && fail.Marks==3 &&
                  Math.Abs(plant.X-1.25f)<.001f && release.Tick==start+195 && release.Marks==0,
                  "native cancellation, rejected early retry and successful release choreography");
        } else if(mode=="gate") {
            Check(f.Combat.Health==10 && Math.Abs(f.Combat.DummyPosition.Y-5.5f)<.001f &&
                  f.Count(VesperCue.Action.Tollgate)==1 && f.Count(VesperCue.Action.DiscordPulse)==1 &&
                  f.Count(VesperCue.Action.GateSpent)==1 && f.Support.EnergyForPeer(0)==7,
                  "native gate choreography end state");
        } else {
            Check(f.Combat.Health==40 && f.Count(VesperCue.Action.EchoStep)==3 &&
                  f.Count(VesperCue.Action.RingEcho)==1 && f.Count(VesperCue.Action.EchoRelease)==1 &&
                  f.Count(VesperCue.Action.Backbeat)==1 && f.Combat.Cues.Last().Marks==2 &&
                  Math.Abs(f.Players.OriginForPeer(0).Y-5.5f)<.001f &&
                  Math.Abs(f.Players.OriginForPeer(1).Y-5.5f)<.001f,"native echo choreography end state");
        }
    }

    static void DuelChoreography(string kit) {
        var players=new NativeVesperPlayers(2);
        var support=new NativeVesperSupport(players);
        var duel=new NativeVesperDuel(kit,players,support);
        var last=new InputFlags[2];
        var health=new System.Collections.Generic.List<double>();
        health.Add(190);
        const int start=510;
        for(int tick=start-5;tick<start+495;tick++) {
            players.Advance(tick);
            duel.Advance(tick);
            for(int peer=0;peer<2;peer++) {
                int actor=players.ActorForPeer(peer);
                var raw=new ClientInputData();
                VesperOffenseInput.Apply("duel",tick,start,actor,players.OriginForPeer(peer),ref raw);
                var sample=new NativeTrainingInput{Actor=new GameObjectId((uint)actor,1), Ack=tick,
                    Direction=raw.AimDirection,AimLength=raw.AimLength,Movement=raw.InputDirection,
                    Hover=raw.HoveredGameObject,Held=raw.InputFlags,Pressed=raw.InputFlags & ~last[peer]};
                last[peer]=raw.InputFlags;
                if(players.Accept(peer,tick,sample) && sample.Pressed!=0) duel.Press(peer,tick,sample);
            }
            if(tick==start+31) Check(support.HealthForPeer(1)==190 && duel.Cues.Count(c=>c.Kind==VesperCue.Action.BellDrop && c.Actor==202)==1 &&
                !duel.Cues.Any(c=>c.Kind==VesperCue.Action.Mark),"opponent's Hush fully absorbed first hit; no mark");
            if(tick==start+98) Check(support.HealthForPeer(0)==182 && support.HealthForPeer(1)==190 &&
                (players.OriginForPeer(1)-new Vector2(2f,2f)).Length()<.001f,"enemy shot and movement; a shot to former position misses");
            double hp=support.HealthForPeer(1);
            if(hp!=health.Last()) health.Add(hp);
        }
        Check(health.SequenceEqual(new double[]{190,182,174,166,130,122,114,106,70,62,54,46,10,2,0}),"complete opponent health ledger");
        var win=duel.Cues.Single(c=>c.Kind==VesperCue.Action.DuelWon);
        Check(duel.Finished && duel.WinnerPeer==0 && win.Actor==200 && win.Flags==202 && support.HealthForPeer(0)==182,"one round win");
        int count=duel.Cues.Count;
        duel.Press(1,1100,new NativeTrainingInput{Actor=new GameObjectId(202,1),Direction=new Vector2(-1,-1),Pressed=InputFlags.Ability1});
        duel.Advance(1200);
        Check(duel.Cues.Count==count && support.HealthForPeer(0)==182,"round stops after victory");
    }

    static void DuelGateAndDiscord(string kit) {
        var players=new NativeVesperPlayers(2);
        players.DisplaceTo(1,new Vector2(0f,4f));
        var support=new NativeVesperSupport(players);
        var duel=new NativeVesperDuel(kit,players,support);
        support.GainEnergy(0,25);
        for(int tick=0;tick<110;tick++) {
            players.Advance(tick); duel.Advance(tick);
            var flag=InputFlags.None;
            if(tick==1 || tick==25) flag=InputFlags.Ability1;
            if(tick==32) flag=InputFlags.Ability4;
            if(tick==53) flag=InputFlags.EXAbility1;
            if(flag!=InputFlags.None)
                duel.Press(0,tick,new NativeTrainingInput{Actor=new GameObjectId(200,1),Direction=north,AimLength=4.75f,Pressed=flag});
        }
        var mark=duel.Cues.Last(c=>c.Kind==VesperCue.Action.Mark);
        Check(Math.Abs(players.OriginForPeer(1).Y-5.5f)<.001f && players.OriginForPeer(0).Length()<.001f &&
            support.HealthForPeer(1)==156 && support.HealthForPeer(0)==190 && mark.Actor==200 && mark.Marks==2 &&
            duel.Cues.Count(c=>c.Kind==VesperCue.Action.GateSpent)==1,"Discord displaces the hostile champion through the offensive owner's gate");
        duel.Press(1,110,new NativeTrainingInput{Actor=new GameObjectId(202,1),Direction=new Vector2(0f,-1f),Pressed=InputFlags.Ability7});
        var rejected=duel.Cues.Last();
        Check(rejected.Kind==VesperCue.Action.Unprimed && rejected.Actor==202 && rejected.Marks==0,"challenger cannot consume marks on themself");
    }

    static Fixture PrimeKnell(string kit) {
        var f=new Fixture(kit,true);
        for(int t=10;t<=50;t+=20) f.Cast(t,InputFlags.Ability1,north);
        f.To(72);
        Check(f.Combat.Health==36 && f.Combat.Cues.Last().Marks==3,"Knell setup has three confirmed marks");
        return f;
    }

    static void KnellWindupAndRelease(string kit) {
        var f=PrimeKnell(kit);
        f.Cast(100,InputFlags.Ability7,east);
        f.Cast(101,InputFlags.Ability7,east);
        f.To(111);
        var begin=f.Combat.Cues.Single(c=>c.Kind==VesperCue.Action.Knell);
        Check(begin.Tick==100 && begin.Marks==3 && begin.Heading==VesperCue.Angle(0,1) &&
            f.Combat.Health==36 && f.Count(VesperCue.Action.KnellRelease)==0,"windup reserves target but leaves marks and health intact");
        f.To(112);
        var release=f.Combat.Cues.Single(c=>c.Kind==VesperCue.Action.KnellRelease);
        Check(release.Tick==112 && release.Marks==0 && f.Combat.Health==0 && release.X==0 && release.Y==4,"release spends once at twelve ticks");
        foreach(string failure in new[]{"interrupt","distance","cover","immunity","dead caster"}) {
            f=PrimeKnell(kit);
            f.Cast(100,InputFlags.Ability7,north);
            f.To(105);
            if(failure=="interrupt") f.Cast(105,InputFlags.Interrupt,north);
            else if(failure=="distance") f.Players.DisplaceTo(0,new Vector2(-7,-7));
            else if(failure=="cover") f.Combat.FirstWallDistance=(a,d,r)=>1f;
            else if(failure=="immunity") f.Combat.TargetImmuneAt=t=>t==112;
            else f.Combat.AliveForPeer=p=>false;
            f.To(112);
            var rejection=f.Combat.Cues.Single(c=>c.Kind==VesperCue.Action.KnellFailed);
            Check(f.Combat.Health==36 && f.Count(VesperCue.Action.KnellRelease)==0 &&
                rejection.Marks==(failure=="dead caster"?0:3),"failed release: "+failure);
            if(failure=="dead caster") continue;
            f.Players.DisplaceTo(0,new Vector2(0,0));
            f.Combat.FirstWallDistance=NativeVesperPlayers.FirstWallDistance;
            f.Combat.TargetImmuneAt=null;
            f.Cast(rejection.Tick+59,InputFlags.Ability7,north);
            Check(f.Count(VesperCue.Action.Knell)==1,"failed release blocks early retry");
            f.Cast(rejection.Tick+60,InputFlags.Ability7,north);
            f.To(rejection.Tick+72);
            Check(f.Combat.Health==0 && f.Count(VesperCue.Action.KnellRelease)==1,"retry opens exactly two seconds after failure");
        }
        f=PrimeKnell(kit);
        var third=f.Combat.Cues.Last(c=>c.Kind==VesperCue.Action.Mark);
        f.Cast(third.Tick+third.DurationTicks-12,InputFlags.Ability7,north);
        f.To(third.Tick+third.DurationTicks);
        Check(f.Combat.Health==36 && f.Combat.Cues.Last().Kind==VesperCue.Action.KnellFailed &&
            f.Combat.Cues.Last().Marks==0,"marks expire at start of release tick");
        f=PrimeKnell(kit);
        f.Support.GainEnergy(0,1);
        f.Cast(99,InputFlags.EXAbility1,north);
        f.Cast(100,InputFlags.Ability7,north);
        f.To(112);
        Check(f.Combat.Health==24 && f.Combat.Cues.Last().Kind==VesperCue.Action.KnellFailed &&
            f.Combat.Cues.Last().Marks==2,"Discord impacts before same-tick release; surviving marks retained");
        f=PrimeKnell(kit);
        f.Cast(100,InputFlags.Ability7,north);
        f.Combat.ResetDummy();
        f.To(130);
        Check(f.Combat.Health==60 && f.Count(VesperCue.Action.KnellRelease)==0,"locked target cannot be replaced by a respawn");
    }

    static void UndertoneCursorRange(string kit) {
        foreach(float cursor in new[]{0f,.75f,3f,5f,20f}) {
            var f=new Fixture(kit,true);
            f.Cast(100,InputFlags.Ability2,east,aimLength:cursor);
            var placed=f.Combat.Cues.Single();
            Check(placed.Kind==VesperCue.Action.Undertone && placed.X==Math.Min(cursor,5f) && placed.Y==0,"native cursor respected incl. zero and clamped to five");
        }
        var legacy=new Fixture(kit,true);
        legacy.Combat.Press(0,100,new NativeTrainingInput{Actor=new GameObjectId(200,1),Direction=north,Pressed=InputFlags.Ability2});
        Check(legacy.Combat.Cues.Single().Y==3f,"missing legacy cursor uses old three-unit throw");
    }

    static void IllaoiDuel(string kit,string maps) {
        var players=new NativeVesperPlayers(2);
        players.LoadTrainingMap(maps);
        var support=new NativeVesperSupport(players);
        var duel=new NativeVesperDuel(kit,players,support,true);
        var last=new InputFlags[2];
        const int start=480;
        int shown=0,walkAfterWarning=-1;
        for(int tick=start-1;tick<start+950;tick++) {
            for(int peer=0;peer<2 && !duel.Finished;peer++) {
                int actor=players.ActorForPeer(peer);
                var raw=new ClientInputData();
                VesperOffenseInput.Apply("illaoi",tick,start,actor,players.OriginForPeer(peer),ref raw);
                if(peer==1 && tick>=start+540 && tick<start+611 && raw.InputDirection.Length()>.01f && walkAfterWarning<0)
                    walkAfterWarning=tick;
                var sample=new NativeTrainingInput{Actor=new GameObjectId((uint)actor,1),Ack=tick,Direction=raw.AimDirection,
                    Movement=raw.InputDirection,AimLength=raw.AimLength,HasAimLength=true,Hover=raw.HoveredGameObject,
                    Held=raw.InputFlags,Pressed=raw.InputFlags & ~last[peer]};
                last[peer]=raw.InputFlags;
                if(players.Accept(peer,tick,sample) && sample.Pressed!=0) duel.Press(peer,tick,sample);
            }
            if(!duel.Finished) players.Advance(tick);
            duel.Advance(tick);
            foreach(var cue in duel.Cues.Skip(shown)) VesperOffenseInput.ObserveIllaoiCue(cue);
            shown=duel.Cues.Count;
        }
        var front=duel.Cues.Where(c=>c.Kind==VesperCue.Action.IdolSlam).ToArray();
        var flank=duel.Cues.Where(c=>c.Kind==VesperCue.Action.TentacleSlam).ToArray();
        var calls=duel.Cues.Where(c=>c.Kind==VesperCue.Action.IdolCall).ToArray();
        var walls=duel.Cues.Where(c=>c.Kind==VesperCue.Action.TentacleCall).ToArray();
        Check(front.Length==5 && flank.Length==5 && calls.Length==5 && walls.Length==5,"five casts create five distinct pairs of locked lanes");
        for(int i=0;i<5;i++) {
            Check(front[i].Tick==calls[i].Tick+12 && flank[i].Tick==walls[i].Tick+30 &&
                calls[i].Tick==walls[i].Tick && walls[i].Heading==flank[i].Heading &&
                walls[i].X==flank[i].X && walls[i].Y==flank[i].Y,"telegraphs and impact origins/timing remain fixed");
            double a=(walls[i].Heading-calls[i].Heading)*2*Math.PI/65536f;
            Check(Math.Abs(Math.Cos(a))<.51f,"real tentacle intersects at least sixty degrees across idol line");
        }
        Check(front.Select(c=>(c.Flags&128)!=0).SequenceEqual(new[]{true,false,false,true,false}) &&
              flank.Select(c=>(c.Flags&128)!=0).SequenceEqual(new[]{false,true,false,true,false}),
              "native counterplay includes first hit only, second hit only, both dodged, both hit and both evaded on foot");
        Check(walkAfterWarning>calls[4].Tick && walkAfterWarning<front[4].Tick &&
            !duel.Cues.Any(c=>c.Kind==VesperCue.Action.EchoStep && c.Tick>=calls[4].Tick),
            "final dodge starts after receiving the cue and uses walking alone");
        Check(duel.Finished && duel.WinnerPeer==0 && support.HealthForPeer(0)==182 && support.HealthForPeer(1)==0 &&
              duel.Cues.Count(c=>c.Kind==VesperCue.Action.DuelWon)==1,"mixed native round decided by authoritative HP");
        Check(!duel.Cues.Any(c=>c.Actor==200 && (c.Kind==VesperCue.Action.Chime || c.Kind==VesperCue.Action.Hush)),"Illaoi never casts Vesper");
        players=new NativeVesperPlayers(2);players.LoadTrainingMap(maps);
        support=new NativeVesperSupport(players);duel=new NativeVesperDuel(kit,players,support,true);
        var idol=new GameObjectId(200,1);
        var vesper=new GameObjectId(202,1);
        duel.Press(0,1,new NativeTrainingInput{Actor=idol,Direction=east,AimLength=.1f,Pressed=InputFlags.Ability4});
        duel.Press(0,2,new NativeTrainingInput{Actor=idol,Direction=east,AimLength=2f,Pressed=InputFlags.Ability4});
        duel.Press(0,3,new NativeTrainingInput{Actor=idol,Direction=east,Pressed=InputFlags.Ability5});
        duel.Press(1,3,new NativeTrainingInput{Actor=idol,Direction=east,Pressed=InputFlags.Ability1});
        duel.Press(1,3,new NativeTrainingInput{Actor=vesper,Hover=vesper,Pressed=InputFlags.Ability5,Held=InputFlags.SelfCast});
        for(int t=4;t<=35;t++) duel.Advance(t);
        Check(duel.Cues.Count(c=>c.Kind==VesperCue.Action.NoAnsweringWall)==1 &&
            duel.Cues.Count(c=>c.Kind==VesperCue.Action.IdolCall)==1 && !duel.Cues.Any(c=>c.Kind==VesperCue.Action.IdolStrike) &&
            !duel.Cues.Any(c=>c.Kind==VesperCue.Action.Hush && c.Actor==200),"refused wall selection is free; mixed champions cannot cast as one another");
        Check(support.HealthForPeer(1)==166 && duel.Cues.Count(c=>c.Kind==VesperCue.Action.BellDrop)==1,
            "Hush absorbs the first lane, then the second contacts separately");
        // One-client partner plays through normal player input and the same duel handler.
        players=new NativeVesperPlayers(2); players.LoadTrainingMap(maps);
        support=new NativeVesperSupport(players);duel=new NativeVesperDuel(kit,players,support,true);
        for(int t=0;t<200;t++) {
            if(t==18) duel.Press(0,t,new NativeTrainingInput{Actor=new GameObjectId(200,1),Direction=east,AimLength=2f,Pressed=InputFlags.Ability4});
            duel.SparInput(t); players.Advance(t); duel.Advance(t);
        }
        Check(support.HealthForPeer(0)<190 && duel.Cues.Any(c=>c.Kind==VesperCue.Action.Chime && c.Actor==202) &&
              (players.OriginForPeer(1)-new Vector2(2f,0f)).Length()>.4f,"server-controlled Vesper moved and cast genuine Chimes");
    }

    public static int Main(string[] args) {
        PrivateInputRegression.Run();
        OneBank(args[0]); MissAndExpiry(args[0]); OwnershipAndWalls(args[0]); RangeAndPriority(args[0]);
        Console.WriteLine("PASS: spent fork, one mark and damage, misses, arming/expiry, ownership, cooldown, walls, range cap and target priority.");
        RingTheEcho(args[0]); OwnedReturns(args[0]); EchoLifetimeAndReset(args[0]);
        Console.WriteLine("PASS: authoritative dash and Quickstep, cursor-selected Ring, interrupt, release sampling, shared echo spend, per-player Aftertone, wall clipping, expiry, replacement and dummy reset.");
        TollgateGeometry(args[0]); DiscordInteraction(args[0]); LongMemory(args[0]);
        Console.WriteLine("PASS: finite Tollgate crossings, ally/blink/immunity/expiry exceptions, shared energy and cooldown, owner marks, Discord counterplay and push-through-gate interaction, Long Memory.");
        VesperSupportRegression.Run(args[0]);
        NativeChoreography(args[0],"echo"); NativeChoreography(args[0],"gate"); NativeChoreography(args[0],"knell");
        Console.WriteLine("PASS: two independent sampled ClientInputData choreographies for echo and gate.");
        DuelChoreography(args[0]); DuelGateAndDiscord(args[0]);
        Console.WriteLine("PASS: native duel choreography: opposing champions trade damage, shielding prevents a mark, moving target avoids old aim, HP drops to zero and one round winner is emitted.");
        KnellWindupAndRelease(args[0]); UndertoneCursorRange(args[0]);
        Console.WriteLine("PASS: cursor-placed Undertone and Death Knell windup, release, interruption, range, cover, immunity, target lifetime, mark expiry, impact ordering and retry timing.");
        IllaoiDuel(args[0],args[1]);
        Console.WriteLine("PASS: Illaoi idol and crossing wall response, both independent damage timings and avoidance, native input choreography and an active sparring partner.");
        IllaoiKitRegression.Run(args[1]);
        IllaoiStepMotionRegression.Run();
        IllaoiKitInputRegression.Run(args[0],args[1]);
        return 0;
    }
}
