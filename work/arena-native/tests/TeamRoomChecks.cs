using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class TeamRoomChecks
{
    const string Map="0f4882342aed82c4aa7da471c1990591";
    static void Need(bool ok,string reason){if(!ok)throw new InvalidOperationException(reason);}
    static NativeTrainingInput Input(GameObjectId actor,int tick,Vector2 movement,InputFlags pressed)
    {
        return new NativeTrainingInput{Actor=actor,Ack=tick,Movement=movement,Direction=new Vector2(1,0),
            Held=movement.Length()>0?InputFlags.Move:InputFlags.None,Pressed=pressed};
    }
    // Simulated friends walk the map like clients: choose an unobstructed
    // sequence of directions, then send ordinary movement and attack inputs.
    static Queue<Vector2> Route(NativeVesperPlayers movement,Vector2 start,Vector2 goal,float radius)
    {
        const int side=129,center=side/2;
        int origin=center*side+center;
        var parent=new int[side*side];
        var frontier=new Queue<int>();
        parent[origin]=origin+1;
        frontier.Enqueue(origin);
        Func<int,Vector2> point=k=>start+new Vector2(k%side-center,k/side-center);
        while(frontier.Count>0) {
            int k=frontier.Dequeue();
            var p=point(k);
            if((p-goal).Length()<1.5f && movement.CanWalkSegment(p,goal,radius)) {
                var route=new Stack<Vector2>();
                while(k!=origin){route.Push(point(k));k=parent[k]-1;}
                return new Queue<Vector2>(route);
            }
            for(int y=-1;y<=1;y++) for(int x=-1;x<=1;x++) {
                int col=k%side+x,row=k/side+y;
                if(col<0 || row<0 || col>=side || row>=side) continue;
                int next=row*side+col;
                if(parent[next]!=0 || !movement.CanWalkSegment(p,point(next),radius)) continue;
                parent[next]=k+1;
                frontier.Enqueue(next);
            }
        }
        float closest=float.MaxValue;Vector2 closestPoint=start;
        for(int k=0;k<parent.Length;k++) if(parent[k]!=0 && (point(k)-goal).Length()<closest) {
            closest=(point(k)-goal).Length();closestPoint=point(k);
        }
        throw new InvalidOperationException("No walkable route between "+start+" and "+goal+"; nearest "+closestPoint);
    }
    static void Run(string game,StockBakkoRules rules,int n)
    {
        int[] teams=new int[n];
        var ids=new GameObjectId[n];
        var spawns=new Vector2[n];
        for(int i=0;i<n;i++) {
            teams[i]=i%2+1;
            ids[i]=new GameObjectId((uint)(100+3*i),1);
            int member=i/2;
            spawns[i]=new Vector2((teams[i]==1?-1:1)*(member==2?24.5f:22.25f),
                member==0?-1.5f:member==1?1.5f:0f);
        }
        // Seat 2 is the custom champion in both formats. Other seats use the
        // two Bakko moves in this private combat implementation.
        var custom=new bool[n];
        custom[2]=true;
        var room=new TeamArenaWorld(teams,ids,spawns,Path.Combine(game,@"Battlerite\Maps"),Map,
            new Vector2(0,0),rules,rules.MaxHealth,rules.SpellRadius,0,Array.ConvertAll(custom,c=>c?ArenaChampion.Illaoi:ArenaChampion.Bakko));
        int tick=0,combatHits=0,firstImpacts=0,timeouts=0;
        int[] sequence=new int[n];
        room.Hit+=(owner,target,slot,amount)=>{
            Need(teams[owner]!=teams[target] && amount>0,"invalid damage");
            combatHits++;
        };
        room.ChampionCue+=cue=>{
            Need(cue.Actor==(int)ids[2].Index,"custom ability credited to wrong champion");
            if(cue.Kind==VesperCue.Action.IdolImpact && cue.Flags==1) firstImpacts++;
        };
        for(int round=1;round<=3;round++) {
            while(room.Match.Phase!=ArenaMatchPhase.Fighting) {
                Need(tick<30000,"match never reached its combat phase");
                room.Advance(tick++);
            }
            Need(room.Match.Round==round,"round out of order");
            for(int i=0;i<n;i++) {
                Need(room.Combat[i].Health==(custom[i]?190:rules.MaxHealth) && (room.Movement.OriginForPeer(i)-spawns[i]).Length()<.001,
                    "original position and health were not restored");
            }
            for(int t=0;t<12;t++) {
                int ack=room.Match.LastTick;
                for(int i=0;i<n;i++) {
                    var move=new Vector2(teams[i]==1?1:-1,0);
                    Need(!room.Submit(i,sequence[i],Input(ids[(i+1)%n],ack,move,0)),"cross-seat input accepted");
                    var sample=Input(ids[i],ack,move,0);
                    Need(room.Submit(i,sequence[i],sample),"legitimate move refused");
                    Need(!room.Submit(i,sequence[i]++,sample),"repeated input accepted");
                }
                room.Advance(tick++);
            }
            for(int i=0;i<n;i++) Need((room.Movement.OriginForPeer(i)-spawns[i]).Length()>1f,"seat did not walk");
            bool timeout=round==2;
            var paths=new Queue<Vector2>[n];
            for(int i=0;i<n;i+=2) {
                var goal=timeout?new Vector2(0,0):room.Movement.OriginForPeer(i^1);
                paths[i]=Route(room.Movement,room.Movement.OriginForPeer(i),goal,custom[i]?.5f:(float)rules.MapRadius);
            }
            int fightStart=room.Match.PhaseStartTick;
            bool sawVortex=false;
            while(room.Match.Phase==ArenaMatchPhase.Fighting || room.Match.Phase==ArenaMatchPhase.SuddenDeath) {
                Need(tick-fightStart<9000,"fight never settled");
                if(room.Match.Phase==ArenaMatchPhase.SuddenDeath && !sawVortex) {
                    Need(timeout && room.Match.PhaseStartTick-fightStart==90*30,"unexpected timeout");
                    sawVortex=true;timeouts++;
                }
                for(int i=0;i<n;i++) {
                    if(!room.IsAlive(i)) continue;
                    var position=room.Movement.OriginForPeer(i);
                    int enemy=i^1;
                    var goal=timeout?new Vector2():room.Movement.OriginForPeer(enemy);
                    var delta=goal-position;
                    float length=delta.Length();
                    var dir=length>0?delta.Normalized:new Vector2(1,0);
                    bool attack=!timeout && teams[i]==1 && room.IsAlive(enemy) && length<1.65f &&
                        room.Movement.CanWalkSegment(position,goal);
                    var move=new Vector2();
                    if(teams[i]==1 && !attack && (timeout?length>.4f:room.IsAlive(enemy))) {
                        while(paths[i].Count>0 && (paths[i].Peek()-position).Length()<.14f) paths[i].Dequeue();
                        move=paths[i].Count>0?(paths[i].Peek()-position).Normalized:dir;
                    }
                    var input=Input(ids[i],room.Match.LastTick,move,
                        attack && tick%18==0?InputFlags.Ability1:InputFlags.None);
                    input.Direction=dir;
                    Need(room.Submit(i,sequence[i]++,input),"valid fight input refused");
                }
                room.Advance(tick++);
            }
            Need(timeout==sawVortex,"wrong round-ending condition");
            Need(room.Match.Team1Score==round && room.Match.Team2Score==0,"incorrect score after elimination");
        }
        while(room.Match.Phase!=ArenaMatchPhase.Finished) room.Advance(tick++);
        Need(room.Match.MatchWinner==1 && room.Match.Results.Count==3,"private match did not finish");
        Need(combatHits>0 && firstImpacts>0 && timeouts==1,"mixed ability or sudden-death path missing");
        Console.WriteLine("PASS {0}v{0}: {1} independent input streams on retail map {2}, {3} Bakko hits and {4} Illaoi idol impacts; three rounds including a 90-second timeout and vortex elimination; health and map spawns restored; final score 3-0.",n/2,n,Map,combatHits,firstImpacts);
    }
    static void Main(string[] args)
    {
        if(args.Length==2 && args[1]=="--ulric-hammer"){UlricHammer(args[0]);return;}
        if(args.Length==3 && args[1]=="--original-intervene"){ReplayIntervene.Run(args[0],args[2]);return;}
        if(args.Length==3 && args[1]=="--sunrise-flights"){ReplaySunrise.Run(args[0],args[2]);return;}
        if(args.Length==3 && args[1]=="--original-mirror"){ReplayMirror.Run(args[0],args[2]);return;}
        if(args.Length==3 && args[1]=="--original-grand"){ReplayGrand.Run(args[0],args[2]);return;}
        if(args.Length==4 && args[1]=="--original-prestige"){ReplayPrestige.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--original-soul-bolt"){ReplaySoulBolt.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--original-soul-marks"){ReplaySoulMarks.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--original-pixie"){ReplayPixie.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--original-other-side"){ReplayOtherSide.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--original-spirit-guide"){ReplaySpiritGuide.Run(args[0],args[2],args[3]);return;}
        if(args.Length==2 && args[1]=="--trick-shots"){ReplayMirror.TrickShots(args[0]);return;}
        if(args.Length==4 && args[1]=="--original-portal"){ReplayPortal.Run(args[0],args[2],args[3]);return;}
        if(args.Length==5 && args[1]=="--original-toxic"){ReplayToxic.Run(args[0],args[2],args[3],args[4]);return;}
        if(args.Length==5 && args[1]=="--original-barrier"){ReplayBarrier.Run(args[0],args[2],args[3],args[4]);return;}
        if(args.Length==4 && args[1]=="--original-potions"){ReplayPotions.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--original-clap"){ReplayThunderclap.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--original-mace"){ReplayMace.Run(args[0],args[2],args[3]);return;}
        if(args.Length==5 && args[1]=="--bash-and-mace"){ReplaySwordSlash.BashAndMace(args[0],args[2],args[3],args[4]);return;}
        if(args.Length==4 && args[1]=="--original-bash"){ReplaySwordSlash.Bash(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--original-crescent"){ReplaySwordSlash.Crescent(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--original-electric"){ReplayElectric.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--original-riposte"){ReplayRiposte.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--original-parry"){ReplayParry.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--original-retribution"){ReplayRetribution.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--original-wind"){ReplayWindActivation.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--original-heavenly"){ReplayHeavenly.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--original-sword"){ReplaySwordSlash.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--original-trick-orb"){ReplayTrickOrb.Run(args[0],args[2],args[3]);return;}
        if(args.Length==5 && args[1]=="--orb-rewards"){ReplayOrbRewards.Run(args[0],args[2],args[3],args[4]);return;}
        if(args.Length==5 && args[1]=="--thorn-orb"){ReplayThornOrb.Run(args[0],args[2],args[3],args[4]);return;}
        if(args.Length==4 && args[1]=="--flash-freeze"){ReplayFlashFreeze.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--glacial-prism"){ReplayGlacialPrism.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--ice-lance"){ReplayIceLance.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--ice-lance-bars"){ReplayIceLance.CompareCastBars(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--frost-bolt"){ReplayFrostBolt.Run(args[0],args[2],args[3]);return;}
        if(args.Length==3 && args[1]=="--branch-out"){ReplayThornGrip.BranchOut(args[0],args[2]);return;}
        if(args.Length==5 && args[1]=="--thorn-grip"){ReplayThornGrip.Run(args[0],args[2],args[3],args[4]);return;}
        if(args.Length==4 && args[1]=="--whiplash"){ReplayWhiplash.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--dead-roots"){ReplayDeadRoots.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--root-network"){ReplayRootNetwork.Run(args[0],args[2],args[3]);return;}
        if(args.Length==5 && args[1]=="--burrow"){ReplayBurrow.Run(args[0],args[2],args[3],args[4]);return;}
        if(args.Length==4 && args[1]=="--husk"){ReplayHusk.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--vault"){ReplaySpring.Run(args[0],args[2],args[3],true);return;}
        if(args.Length==4 && args[1]=="--spring"){ReplaySpring.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--clutch"){ReplayClutch.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--entangle"){ReplayEntangle.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--clarity"){ReplayClarity.Run(args[0],args[2],args[3]);return;}
        if(args.Length==4 && args[1]=="--blaze"){ReplayBlaze.Run(args[0],args[2],args[3]);return;}
        if(args.Length==2 && args[1]=="--sunrise-projectiles"){ReplaySunrise.Projectiles(args[0]);return;}
        if(args.Length==2 && args[1]=="--intervene"){InterveneCombo(args[0]);return;}
        if(args.Length==3 && args[1]=="--original-hammers"){ReplayUlricHammer.Run(args[0],args[2]);return;}
        if(args.Length==3 && args[1]=="--radiant-shield-fists"){RadiantShieldFists(args[0],args[2]);return;}
        if(args.Length==3 && args[1]=="--radiant-waves"){ReplayRadiantWaves.Run(args[0],args[2]);return;}
        if(args.Length==2 && args[1]=="--radiant-shield-projectiles"){RadiantShieldProjectiles(args[0]);return;}
        if(args.Length==3 && args[1]=="--original-free-fists"){FreeMoltenFists(args[0],args[2]);return;}
        if(args.Length==2 && args[1]=="--molten-fist"){
            var sample=MoltenFist(args[0],StockBakkoRules.Load(args[0]));
            Console.WriteLine(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(sample));return;
        }
        if(args.Length==2 && args[1]=="--searing-fire"){
            var result=ReplaySearingFlight.CheckSearingFire(args[0],StockBakkoRules.Load(args[0]),StockAshkaRules.Load(args[0]));
            Console.WriteLine(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(result));return;
        }
        if(args.Length==3 && args[1]=="--original-searing-flight"){ReplaySearingFlight.Originals(args[0],args[2]);return;}
        if(args.Length==3 && args[1]=="--original-channel-clocks"){ReplayFireball.RunChannels(args[0],args[2]);return;}
        if(args.Length==3 && args[1]=="--original-fireball"){ReplayFireball.Run(args[0],args[2]);return;}
        if(args.Length==3 && args[1]=="--original-fire-storm"){ReplayFireball.RunStorm(args[0],args[2]);return;}
        if(args.Length==3 && args[1]=="--original-dash"){
            ReplayDashCase.RunCases(new[]{args[0],Path.Combine(args[0],"Old","409"),args[2]});return;
        }
        if(args.Length==3 && args[1]=="--original-charge"){
            OriginalCharge(args[0],args[2]);return;
        }
        if(args.Length>1 && (args[1]=="--original-slam" || args[1]=="--original-slam-closed")){
            OriginalSlamRoom(args[0],args[1]=="--original-slam-closed");return;
        }
        var rules=StockBakkoRules.Load(args[0]);
        Run(args[0],rules,4);Run(args[0],rules,6);
        FireballChecks(args[0]);
        MoltenFist(args[0],rules);
        Flamestrike(args[0],rules);
        FireStorm(args[0],rules,false);
        FireStorm(args[0],rules,true);
        FireStorm(args[0],rules,false,true);
        FireStorm(args[0],rules,true,true);
        ReplaySearingFlight.Check(args[0],rules);
        TeamDefense(args[0],rules,StockThornRules.Load(args[0]));
        ShieldSlam(args[0],rules,false);ShieldSlam(args[0],rules,true);
        foreach(bool wall in new[]{false,true})foreach(bool equipped in new[]{false,true})
            DizzyingDash(args[0],rules,wall,equipped);
        RagingRam(args[0],rules);
        OffAxisCarry(args[0],rules);
        HeroicCharge(args[0],rules,false);HeroicCharge(args[0],rules,true);
        foreach(var binding in new[]{InputFlags.Ability3,InputFlags.EXAbility1,InputFlags.Ability3|InputFlags.EX})
            Leap(args[0],rules,binding);
    }
    static void FireballChecks(string game)
    {
        var rules=StockAshkaRules.Load(game);
        var caster=new StockAshkaCombat(rules,0,1);
        var origin=new StockBakkoCombat.Point(0,0);
        var east=new StockBakkoCombat.Point(1,0);
        var enemies=new List<StockThornCombat.Body>{
            new StockThornCombat.Body{Peer=0,Team=1,Alive=true,Radius=.6,Position=origin},
            new StockThornCombat.Body{Peer=1,Team=2,Alive=true,Radius=.6,Position=east*4}
        };
        bool wall=true;
        caster.Terrain=(p,h,len)=>wall && h.X>0 && p.X<=1 && p.X+len>=1?1-p.X:double.PositiveInfinity;
        int launched=0,hits=0,stopped=0,redirects=0;
        caster.Launched=shot=>{launched++;Need(shot.Skill.Projectile==(launched==2?417957450:645237674),"Fireball chain/reset");};
        caster.Stopped=(f,target,seconds)=>{stopped++;Need(seconds>=0 && seconds<=f.Skill.Range/f.Skill.Speed,"Fireball travel bounds");};
        caster.Impact=(source,target,skill)=>{hits++;Need(source==1 && target==0 && skill.Damage==15 && skill.Gain==6,"Fireball reflected credit");};
        caster.Input(0,east,false,true);caster.Input(6,east,true,false);
        for(int i=0;i<15;i++)caster.Advance(i,origin,enemies);
        Need(launched==0 && caster.ReadyTick==0,"Canceled Fireball released or played its cooldown");
        caster.Input(15,east,false,true);
        for(int i=15;i<=35;i++)caster.Advance(i,origin,enemies);
        Need(launched==1 && stopped==1 && hits==0 && caster.SelectedPhase(35)==1,"Fireball through terrain");
        caster.Input(35,east,false,true);Need(!caster.Winding,"Fireball started during group cooldown");
        wall=false;
        caster.Shields=(source,p,h,length,radius)=>{
            if(source!=0 || h.X<=0 || p.X>2 || p.X+length<2)return null;
            double along=2-p.X;
            return new StockBakkoDefense.Reflect{Peer=1,Team=2,Along=along,Start=p+h*along,Heading=east*-1};
        };
        caster.Redirected=(shot,guard,seconds)=>{redirects++;Need(shot.Source==guard.Peer && seconds>0,"Fireball reflect event");};
        caster.Input(36,east,false,true);
        for(int i=36;i<110;i++)caster.Advance(i,origin,enemies);
        Need(launched==2 && redirects==1 && hits==1 && stopped==2 && caster.SelectedPhase(110)==0,"Fireball failed to return to caster");
        caster.Input(110,east,false,true);
        for(int i=110;i<169;i++)caster.Advance(i,origin,enemies);
        Need(caster.SelectedPhase(163)==1 && caster.SelectedPhase(164)==0,"Fireball idle combo reset");
        Console.WriteLine("PASS Ashka Fireball cancellation, wall hit, alternate cast, reflector credit, shared cooldown and idle reset.");
    }
    public sealed class FreeFistCase
    {
        public string Map {get;set;}
        public float[] Origin {get;set;}
        public float[] Endpoint {get;set;}
    }
    public sealed class ShieldFistCase
    {
        public string Map {get;set;}
        public float[] Origin {get;set;}
        public float[] Endpoint {get;set;}
        public int Raise {get;set;}
        public int Lower {get;set;}
        public float[][] Defender {get;set;}
        public float[][] Facing {get;set;}
        public bool Reverse {get;set;}
    }
    static void InterveneCombo(string game)
    {
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var rules=TeamArenaWorld.UlricRules.Load(game);
        var room=new TeamArenaWorld(new[]{2,2,1,1},ids,new[]{new Vector2(-3,1),new Vector2(0,1),new Vector2(2,1),new Vector2(10,6)},
            Path.Combine(game,@"Battlerite\Maps"),"37bc7bd5353c26b4e93cb844b3c67c12",new Vector2(),StockBakkoRules.Load(game),260,.6,0,
            new[]{ArenaChampion.Ulric,ArenaChampion.Bakko,ArenaChampion.Ashka,ArenaChampion.Bakko},null,
            new[]{new[]{TeamArenaWorld.HammerKit.EnchantedWeapon,TeamArenaWorld.InterveneRules.PenitenceRite},null,null,null},StockAshkaRules.Load(game),rules);
        int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        Action<InputFlags,int,int> act=(button,heading,count)=>{
            var sample=Input(ids[0],room.Match.LastTick,new Vector2(),button);
            sample.Direction=new Vector2(heading,0);sample.AimLength=5;sample.HasAimLength=true;
            Need(room.Submit(0,tick,sample),"Intervene encounter input rejected");
            for(int i=0;i<count;i++)room.Advance(tick++);
        };
        room.Vitals.Hit(0,tick,30,true,2);room.Vitals.Hit(1,tick,30,true,2);
        var hp=new[]{room.Vitals.HealthForPeer(0),room.Vitals.HealthForPeer(1),room.Vitals.HealthForPeer(2)};
        act(InputFlags.Ability1,-1,22);
        Need(room.Hammers[0].ChargedAt>tick,"Opening miss did not spend charge");
        act(InputFlags.Ability3,1,1);act(InputFlags.Interrupt,1,8);
        Need(room.Leaps[0].Ready==0 && room.FavorUntil[1]==0,"Interrupted dash generated a contact");
        int stunned=-1;
        room.AshkaStatus+=(source,target,type,ability,duration,end)=>{
            if(type==34 && target==2){Need(Math.Abs(duration-.7)<.0001,"Favor stun duration");stunned=room.Match.LastTick;}
        };
        act(InputFlags.Ability3,1,24);
        Need(room.Vitals.HealthForPeer(0)==hp[0]+9 && room.Vitals.HealthForPeer(1)==hp[1]+9,"Both allies should heal by nine");
        Need(room.FavorUntil[0]==room.FavorUntil[1] && room.FavorUntil[0]>tick && room.Leaps[0].Ready==0 &&
            room.Hammers[0].ChargedAt<tick,"Ally contact did not apply Favor, reset dash and recharge hammer");
        Need(room.Vitals.HealthForPeer(2)==hp[2]-15 && room.Vitals.Heal(2,8)==6,"Penitence damage or healing reduction");
        act(InputFlags.Ability1,1,23);
        Need(stunned>=0 && room.Vitals.HealthForPeer(2)==hp[2]-15+6-23,"Empowered follow-up failed");
        var until=room.FavorUntil[1];
        act(InputFlags.Ability3,-1,24);
        Need(room.FavorUntil[1]==until && room.Leaps[0].Ready>tick && room.Hammers[0].ChargedAt>tick,
            "Repeat dash through an ally already carrying Favor refreshed the effect");
        while(tick<=until)room.Advance(tick++);
        Need(room.Vitals.Heal(2,8)==8,"Healing reduction did not expire");
        Console.WriteLine("PASS Space cancellation, ally +9/+9, charge and dash reset, Penitence 15 damage and 25% healing reduction, empowered hammer 23 and 0.7s stun, repeat-ally exclusion and healing restoration.");
    }
    static void UlricHammer(string game)
    {
        // v410, 261124-060238.clientreplay, tick 18758. Sirius appears first in TargetsHit,
        // but the nearer enemy, Ashka, receives the stun. Seat 1 stands in for Sirius's body.
        var ids=new[]{new GameObjectId(716,3),new GameObjectId(726,3),new GameObjectId(200,1),new GameObjectId(558,3)};
        var spawns=new[]{new Vector2(-2.12611175f,.2159164f),new Vector2(-2.46991515f,-1.04325747f),
            new Vector2(12,5),new Vector2(-3.339789f,.519893169f)};
        var room=new TeamArenaWorld(new[]{2,1,2,1},ids,spawns,Path.Combine(game,@"Battlerite\Maps"),
            "37bc7bd5353c26b4e93cb844b3c67c12",new Vector2(),StockBakkoRules.Load(game),260,.6,0,
            new[]{ArenaChampion.Ulric,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Ashka},
            null,null,StockAshkaRules.Load(game),TeamArenaWorld.UlricRules.Load(game));
        int tick=0;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        var start=tick;
        int releases=0,stuns=0,releaseTick=-1;
        room.HammerReleased+=(seat,skill,targets)=>{
            Need(seat==0 && skill.Object==7318554,"Wrong caster or swing variant");
            Need(targets.SequenceEqual(new[]{1,3}),"Charged swing target list differs from the original");
            releases++;releaseTick=room.Match.LastTick;
        };
        room.AshkaStatus+=(seat,target,type,ability,duration,position)=>{
            if(type!=34)return;
            Need(seat==0 && target==3 && ability==850881741 && Math.Abs(duration-.5)<.0001,"Wrong stun target or duration");
            stuns++;
        };
        var nearHP=room.Vitals.HealthForPeer(3);var farHP=room.Vitals.HealthForPeer(1);
        var energy=room.Vitals.EnergyForPeer(0);
        var input=Input(ids[0],room.Match.LastTick,new Vector2(),InputFlags.Ability1);
        input.Direction=new Vector2(-.99f,.07f).Normalized;
        Need(room.Submit(0,tick,input),"Hammer input refused");
        while(tick<start+22)room.Advance(tick++);
        Need(releases==1 && stuns==1,"Expected one charged swing and one stun");
        Need(nearHP-room.Vitals.HealthForPeer(3)==20 && farHP-room.Vitals.HealthForPeer(1)==12,"Wrong damage split");
        Need(room.Vitals.EnergyForPeer(0)-energy==5,"Wrong energy gain on dual hit");
        Console.WriteLine("PASS Ulric v410 dual-target hammer: released at +{0}, Ashka took 20 and a 0.5s stun, secondary took 12, caster gained 5 energy.",releaseTick-start);
    }
    static void RadiantShieldProjectiles(string game)
    {
        var rules=StockBakkoRules.Load(game);var ashka=StockAshkaRules.Load(game);var thorn=StockThornRules.Load(game);
        var ulric=TeamArenaWorld.UlricRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        foreach(var attacker in new[]{ArenaChampion.Ashka,ArenaChampion.Bakko,ArenaChampion.Thorn})
        foreach(bool front in new[]{true,false}){
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{new Vector2(-3,0),new Vector2(1,0),new Vector2(10,5),new Vector2(12,5)},
                Path.Combine(game,@"Battlerite\Maps"),Map,new Vector2(),rules,260,.6,0,
                new[]{attacker,ArenaChampion.Ulric,ArenaChampion.Bakko,ArenaChampion.Bakko},thorn,null,ashka,ulric);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            var shield=Input(ids[1],room.Match.LastTick,new Vector2(),InputFlags.Ability4);
            shield.Direction=new Vector2(front?-1:1,0);
            Need(room.Submit(1,tick,shield),"Shield input refused");
            var attack=Input(ids[0],room.Match.LastTick,new Vector2(),attacker==ArenaChampion.Ashka?InputFlags.Ability1:InputFlags.Ability2);
            Need(room.Submit(0,tick,attack),"Attack input refused");
            double casterHealth=room.Vitals.HealthForPeer(0);
            int start=tick;
            int rays=0,blindTick=-1;
            room.RadiantRayLaunched+=(source,t,origin,heading)=>{Need(source==1,"Wrong wave owner");rays++;};
            room.AshkaStatus+=(source,target,type,ability,seconds,point)=>{
                if(type==ulric.Blind && target==0)blindTick=room.Match.LastTick;
            };
            while(tick<start+120){
                room.Advance(tick++);
                if(blindTick>=0){
                    float expected=tick-1<blindTick+60?.05f:1;
                    Need(Math.Abs(room.RadiantVisionFraction(0,tick-1)-expected)<.0001,"Blind duration or sight reduction");
                }
            }
            int charges=room.RadiantShields[1].Charges;
            double lost=ulric.Health-room.Vitals.HealthForPeer(1);
            Need(front?charges>0 && lost==0:charges==0 && lost>0,"Unexpected shield result for "+attacker+" front="+front+" charges="+charges+" damage="+lost);
            double waveDamage=casterHealth-room.Vitals.HealthForPeer(0);
            Need(front?rays==(charges==1?1:3) && waveDamage==12 && blindTick>=0:rays==0 && waveDamage==0 && blindTick<0,
                "Unexpected return wave for "+attacker+" front="+front+" ray count="+rays+" damage="+waveDamage);
            Console.WriteLine(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new{
                attacker=attacker.ToString(),front,charges,damageToUlric=lost,rays,waveDamage,blindTick}));
        }
    }
    static void RadiantShieldFists(string game,string file)
    {
        var json=new System.Web.Script.Serialization.JavaScriptSerializer();
        var rules=StockBakkoRules.Load(game);var ashka=StockAshkaRules.Load(game);
        var ulric=TeamArenaWorld.UlricRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        Func<float[],Vector2> vec=v=>new Vector2(v[0],v[1]);
        foreach(var c in json.Deserialize<ShieldFistCase[]>(File.ReadAllText(file))){
            var origin=vec(c.Origin);var aim=(vec(c.Endpoint)-origin).Normalized;
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{origin,vec(c.Defender[0]),new Vector2(17,0),new Vector2(18,3)},
                Path.Combine(game,@"Battlerite\Maps"),c.Map,new Vector2(),rules,260,.6,0,
                new[]{ArenaChampion.Ashka,ArenaChampion.Ulric,ArenaChampion.Bakko,ArenaChampion.Bakko},null,null,ashka,ulric);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            int? block=null,land=null;int pushes=0,rebounds=0,slows=0;
            room.AshkaStatus+=(owner,target,id,ability,seconds,endpoint)=>{
                if(ability!=ashka.Fist.Ability)return;
                if(id==ashka.FistPush)pushes++;if(id==ashka.FistSlow)slows++;
            };
            room.LeapStatus+=(owner,target,id,ability,ticks,seconds,endpoint,dir)=>{if(id==ashka.FistLaunch)rebounds++;};
            var shield=room.RadiantShields[1];
            for(int age=Math.Min(c.Raise-3,-3);age<c.Defender.Length;age++){
                int frame=Math.Max(0,age);
                room.Movement.DisplaceTo(1,vec(c.Defender[frame]));
                var input=Input(ids[1],room.Match.LastTick,new Vector2(),
                    age==c.Raise-3?InputFlags.Ability4:age==c.Lower?InputFlags.Interrupt:0);
                input.Direction=vec(c.Facing[frame])*(c.Reverse?-1:1);
                Need(room.Submit(1,tick,input),"Ulric shield input refused");
                if(age==-3){
                    var fist=Input(ids[0],room.Match.LastTick,new Vector2(),InputFlags.Ability5);fist.Direction=aim;
                    Need(room.Submit(0,tick,fist),"Ashka dash input refused");
                }
                room.Advance(tick++);
                if(age==0)Need(room.Leaps[0].Flying,"Missed the original Molten Fist release");
                if(block==null && shield.Charges>0)block=age;
                if(age>0 && land==null && !room.Leaps[0].Flying)land=age;
            }
            Console.WriteLine(json.Serialize(new{block,land,charges=shield.Charges,pushes,rebounds,slows,energy=room.Vitals.EnergyForPeer(0)}));
        }
    }
    static void FreeMoltenFists(string game,string cases)
    {
        var json=new System.Web.Script.Serialization.JavaScriptSerializer();
        var rules=StockBakkoRules.Load(game);var ashka=StockAshkaRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        foreach(var c in json.Deserialize<FreeFistCase[]>(File.ReadAllText(cases))){
            var origin=new Vector2(c.Origin[0],c.Origin[1]);
            var aim=(new Vector2(c.Endpoint[0],c.Endpoint[1])-origin).Normalized;
            var distant=origin-aim*15;
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{origin,distant,distant,distant},
                Path.Combine(game,@"Battlerite\Maps"),c.Map,new Vector2(),rules,260,.6,0,
                new[]{ArenaChampion.Ashka,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},null,null,ashka);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            var input=Input(ids[0],room.Match.LastTick,new Vector2(),InputFlags.Ability5);input.Direction=aim;
            Need(room.Submit(0,1,input),"Free Fist input refused");room.Advance(tick++);
            var poses=new List<float[]>();int takeoff=-1,land=-1;
            for(int i=0;i<16;i++){
                room.Advance(tick++);
                if(takeoff<0 && room.Leaps[0].Flying)takeoff=tick-1;
                if(takeoff<0)continue;
                var pos=room.Movement.OriginForPeer(0);poses.Add(new[]{pos.X,pos.Y});
                if(!room.Leaps[0].Flying && land<0)land=tick-1;
            }
            Console.WriteLine(json.Serialize(new{duration=land-takeoff,poses}));
        }
    }
    static object MoltenFist(string game,StockBakkoRules rules)
    {
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var ashka=StockAshkaRules.Load(game);var skill=ashka.Fist;
        var origin=new Vector2(-14.1678591f,-2.31892657f);var target=new Vector2(-12.19f,-5.02f);
        var aim=(new Vector2(-11.56f,-5.99f)-origin).Normalized;
        var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{origin,target,target,new Vector2(8,0)},
            Path.Combine(game,@"Battlerite\Maps"),"37bc7bd5353c26b4e93cb844b3c67c12",new Vector2(),rules,260,.6,0,
            new[]{ArenaChampion.Ashka,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},null,null,ashka);
        int tick=0,seq=0,release=-1,rebound=-1,push=-1,slow=-1;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        Action<InputFlags,Vector2> input=(flag,dir)=>{
            var sample=Input(ids[0],room.Match.LastTick,new Vector2(),flag);sample.Direction=dir;
            Need(room.Submit(0,++seq,sample),"Molten Fist input refused");room.Advance(tick++);
        };
        room.LeapStatus+=(source,victim,type,ability,ticks,seconds,endpoint,dir)=>{
            Need(ability==skill.Ability && source==0 && victim==0,"Fist travel ownership");
            if(type==skill.Object)release=room.Match.LastTick;
            if(type==ashka.FistLaunch)rebound=room.Match.LastTick;
        };
        room.AshkaStatus+=(source,victim,type,ability,seconds,endpoint)=>{
            Need(source==0 && victim==1 && ability==skill.Ability,"Fist status hit ally or distant target");
            if(type==ashka.FistPush)push=room.Match.LastTick;
            if(type==ashka.FistSlow)slow=room.Match.LastTick;
        };
        input(InputFlags.Ability5,aim);input(InputFlags.Interrupt,aim);
        Need(release==-1 && room.Leaps[0].FistReady==0,"Interrupted Molten Fist consumed cooldown");
        int pressed=tick;input(InputFlags.Ability5,aim);
        var poses=new List<object>();
        while(tick<pressed+26){
            room.Advance(tick++);
            if(release<0)continue;
            var caster=room.Movement.OriginForPeer(0);var victim=room.Movement.OriginForPeer(1);
            poses.Add(new{age=tick-1-release,caster=new[]{caster.X,caster.Y},target=new[]{victim.X,victim.Y},travelling=room.Leaps[0].Flying});
        }
        Need(release==pressed+3 && push==rebound && slow==push && push==release+5,"Fist clocks or statuses");
        Need((room.Movement.OriginForPeer(0)-origin).Length()<.02 && room.Leaps[0].Ready==0 &&
            room.Leaps[0].FistReady==release+270 && room.Vitals.EnergyForPeer(0)==6,"Fist return, cooldown or energy");
        Need(room.Vitals.HealthForPeer(1)==260 && (room.Movement.OriginForPeer(1)-new Vector2(-9.29f,-9.1f)).Length()<.02,"Fist knockback endpoint or damage");
        Console.WriteLine("Molten Fist contact +{0}, caster returned to {1}, target ended at {2}",push-release,room.Movement.OriginForPeer(0),room.Movement.OriginForPeer(1));
        while(tick<=room.Leaps[0].FistReady)room.Advance(tick++);
        int priorRebound=rebound;var away=aim*-1;
        input(InputFlags.Ability5,away);
        int end=tick+18;while(tick<end)room.Advance(tick++);
        Need(rebound==priorRebound && room.Vitals.EnergyForPeer(0)==6 &&
            (room.Movement.OriginForPeer(0)-(origin+away*4.5f)).Length()<.04,"Free dash rebounded or missed its endpoint");
        return new{pressToRelease=3,impactAge=priorRebound-pressed-3,originalRelease=359,poses};
    }
    static void Flamestrike(string game,StockBakkoRules rules)
    {
        // v410 recording 261124-055058, Q released at 460 and hit at 490.
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var origin=new Vector2(-19.25f,1.5f);
        var center=new Vector2(-21.19f,2.92f);
        var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{origin,center,center,origin+new Vector2(7,0)},
            Path.Combine(game,@"Battlerite\Maps"),"37bc7bd5353c26b4e93cb844b3c67c12",new Vector2(),rules,260,.7,0,
            new[]{ArenaChampion.Ashka,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},null,null,StockAshkaRules.Load(game));
        int tick=0,sequence=0,release=-1,impact=-1;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        room.Vitals.Hit(1,tick,226,true,0);
        var caster=room.Ashka[0];
        caster.AreaReleased+=(start,end)=>{
            Need((new Vector2((float)end.X,(float)end.Y)-center).Length()<.01,"Flamestrike endpoint");
            release=room.Match.LastTick;
        };
        room.AshkaStatus+=(source,target,type,ability,seconds,point)=>{
            Need(source==0 && target==1 && type==34 && ability==776026463 && seconds==.6,"Flamestrike stun attribution");
            impact=room.Match.LastTick;
        };
        Action<InputFlags> press=flag=>{
            var input=Input(ids[0],room.Match.LastTick,new Vector2(),flag);
            var aim=center-origin;
            input.Direction=aim.Normalized;input.HasAimLength=true;input.AimLength=aim.Length();
            Need(room.Submit(0,++sequence,input),"Rejected Flamestrike input");
            room.Advance(tick++);
        };
        press(InputFlags.Ability4);press(InputFlags.Interrupt);
        Need(!caster.Winding && caster.StrikeReady==0 && release==-1,"Cancelled Flamestrike spent cooldown");
        int first=tick;press(InputFlags.Ability4);
        while(tick<=first+9)room.Advance(tick++);
        Need(release==first+9 && caster.StrikeReady==release+240,"Flamestrike release or cooldown");
        while(tick<release+12)room.Advance(tick++);
        Need(caster.Post(tick-1) && !caster.Post(tick),"Flamestrike recovery");
        press(InputFlags.Ability4);
        while(tick<release+30)room.Advance(tick++);
        Need(room.Vitals.HealthForPeer(1)==34 && impact==-1,"Early Flamestrike");
        room.Advance(tick++);
        Need(impact==release+30 && room.Vitals.HealthForPeer(1)==14 && room.Vitals.EnergyForPeer(0)==5,"Flamestrike impact");
        Need(room.Vitals.HealthForPeer(2)==260 && room.Vitals.HealthForPeer(3)==260,"Flamestrike hit an ally or distant enemy");
        Console.WriteLine("PASS Flamestrike release +9, recovery +12, detonation +30, 34 to 14 HP, target stun, 5 energy, friendly exclusion and cancellation.");
    }
    static void FireStorm(string game,StockBakkoRules rules,bool wildfire,bool heat=false)
    {
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var starts=new[]{new Vector2(-3,0),new Vector2(0,0),new Vector2(0,3),new Vector2(-3,-7)};
        var roster=new[]{ArenaChampion.Ashka,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko};
        var ashka=StockAshkaRules.Load(game);
        var loadout=new List<int>();
        if(wildfire)loadout.Add(StockAshkaRules.WildfireRite);
        if(heat)loadout.Add(StockAshkaRules.HeatRite);
        int abilityId=heat?(wildfire?1373406035:1755790702):(wildfire?1359088453:5);
        int count=wildfire?4:3;
        var room=new TeamArenaWorld(new[]{1,2,1,2},ids,starts,Path.Combine(game,@"Battlerite\Maps"),Map,
            new Vector2(),rules,260,.7,0,roster,null,new[]{loadout.ToArray(),new int[0],new int[0],new int[0]},ashka);
        int tick=0,sequence=0,start,release=-1,channelEnd=-1;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        var caster=room.Ashka[0];var shots=new List<int>();var burns=new List<int>();var pushes=new List<int>();
        caster.ChannelChanged=on=>{if(on)release=room.Match.LastTick;else channelEnd=room.Match.LastTick;};
        caster.Launched=f=>{if(f.Skill==caster.Storm)shots.Add(f.StartTick);};
        room.AshkaStatus+=(source,target,type,ability,seconds,endpoint)=>{
            Need(source==0 && target==1,"friendly Fire Storm contact");
            if(type==ashka.Push || burns.Count<count)Need(ability==abilityId,"wrong Fire Storm source ability");
            if(type==ashka.Ignite)burns.Add(room.Match.LastTick);
            if(type==ashka.Push)pushes.Add(room.Match.LastTick);
        };
        Action<InputFlags> press=flag=>{
            Need(room.Submit(0,++sequence,Input(ids[0],room.Match.LastTick,new Vector2(),flag)),"rejected Ashka input");
            room.Advance(tick++);
        };
        press(InputFlags.Ability2);press(InputFlags.Interrupt);
        Need(!caster.Winding && caster.StormReady==0,"canceled Fire Storm spent cooldown");
        start=tick;press(InputFlags.Ability2);
        while(tick<=start+(wildfire?85:70)){
            int now=tick++;room.Advance(now);
            if(pushes.Count==1 && now==pushes[0]+1){
                double progress=room.Movement.OriginForPeer(1).X;
                Need(progress>.57 && progress<.60,"Fire Storm first push tick differs from original motion");
            }
        }
        Need(release-start==27 && channelEnd==release+(wildfire?44:29) && shots.SequenceEqual(new[]{1,14,29,44}.Take(count).Select(age=>release+age)),"Fire Storm channel timing");
        Need(burns.Count==count && pushes.Count==count && room.Vitals.HealthForPeer(1)==260-18*count && room.Vitals.EnergyForPeer(0)==6*count,"Storm impacts or initial Ignite pulses");
        Need(Math.Abs(room.Movement.OriginForPeer(1).X-count)<.02,"Fire Storm push distance");
        press(InputFlags.Ability2);Need(!caster.Winding,"Fire Storm bypassed cooldown");
        press(InputFlags.Ability1);
        while(tick<=start+260)room.Advance(tick++);
        Need(burns.Count==count+1 && room.Vitals.HealthForPeer(1)==237-18*count && room.Vitals.EnergyForPeer(0)==6*(count+1),"Fireball failed to refresh four Ignite pulses");
        press(InputFlags.Ability2);while(tick<caster.StartTick+30)room.Advance(tick++);
        press(InputFlags.Interrupt);int sent=shots.Count;
        for(int i=0;i<40;i++)room.Advance(tick++);
        Need(sent==count+1 && shots.Count==sent && caster.StormReady>tick,"channel interrupt released more projectiles");
        while(tick<=caster.StormReady)room.Advance(tick++);
        press(InputFlags.Ability2);
        for(int age=1;age<=40;age++){
            var before=room.Movement.OriginForPeer(0);
            Need(room.Submit(0,++sequence,Input(ids[0],room.Match.LastTick,new Vector2(0,1),InputFlags.Move)),"strafe input");
            room.Advance(tick++);
            double speed=(room.Movement.OriginForPeer(0)-before).Length()*30;
            if(heat && age==10)Need(Math.Abs(speed-1.875)<.02 && caster.Winding,"mobile windup speed");
            if(heat && age==30)Need(Math.Abs(speed-.5625)<.02 && caster.Channeling,"Heat recovery movement");
            if(heat && age==32)Need(Math.Abs(speed-.84375)<.02 && caster.Channeling,"Heat recovery blend");
            if(heat && age==38)Need(Math.Abs(speed-1.125)<.02 && caster.Channeling,"mobile channel speed");
            if(!heat && age==10)Need(!caster.Winding && !caster.Channeling,"stationary Fire Storm ignored move cancel");
        }
        Console.WriteLine("PASS Fire Storm 27-tick windup, {0} timed bolts, knockbacks, Ignite refreshes, periodic damage, independent cooldown and interrupt.",count);
    }
    static void Leap(string game,StockBakkoRules rules,InputFlags binding)
    {
        bool ex=binding!=InputFlags.Ability3;
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var starts=new[]{new Vector2(-3,0),new Vector2(2,0),new Vector2(1,1),new Vector2(-3,-7)};
        var roster=new[]{ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko};
        var room=new TeamArenaWorld(new[]{1,2,1,2},ids,starts,Path.Combine(game,@"Battlerite\Maps"),Map,
            new Vector2(),rules,260,.7,0,roster);
        int tick=0,sequence=0,release=-1,land=-1;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        var skill=ex?rules.Stomp:rules.Leap;
        room.LeapStatus+=(o,t,type,ability,duration,seconds,end,dir)=>{
            Need(o==0 && ability==skill.Ability,"wrong native leap binding");
            if(t==o){release=room.Match.LastTick;Need(type==skill.Object && Math.Abs(end.X-1)<.01,"wrong leap endpoint");}
            else {Need(t==1,"friendly fire on leap");land=room.Match.LastTick;}
        };
        Action<InputFlags> press=buttons=>{
            var input=Input(ids[0],room.Match.LastTick,new Vector2(),buttons&~InputFlags.EX);
            input.Held=buttons;input.HasAimLength=true;input.AimLength=4;
            Need(room.Submit(0,++sequence,input),"rejected leap input");room.Advance(tick++);
        };
        if(ex){press(binding);Need(!room.Leaps[0].Winding && release<0,"free War Stomp");room.Vitals.GainEnergy(0,25);}
        press(binding);press(InputFlags.Interrupt);Need(!room.Leaps[0].Winding && room.Leaps[0].Ready==0,"cancelled leap cost or cooldown");
        press(binding);
        int start=room.Leaps[0].Start;
        while(tick<=start+4)room.Advance(tick++);
        Need(release==start+3 && room.Leaps[0].Flying,"leap release or flight");
        Need(room.Vitals.Hit(0,tick,10,true,1)==0,"midair attack hit");
        while(tick<=release+(ex?23:30))room.Advance(tick++);
        Need(land-release==(ex?23:30) && !room.Leaps[0].Flying,"wrong landing tick");
        Need(room.Vitals.HealthForPeer(1)==260-skill.Damage && room.Vitals.HealthForPeer(2)==260,"wrong landing damage");
        Need(Math.Abs(room.Movement.OriginForPeer(0).X-1)<.015 && room.Leaps[0].Ready==release+270,"distance or cooldown");
        Need(room.Vitals.EnergyForPeer(0)==(ex?0:5),"leap energy");
        if(ex){
            var input=Input(ids[1],room.Match.LastTick,new Vector2(),InputFlags.Ability3);
            room.Submit(1,1,input);room.Advance(tick++);Need(!room.Leaps[1].Winding,"incapacitated defender cast");
            room.Vitals.Hit(1,tick,1,true,0);input.Ack=room.Match.LastTick;room.Submit(1,2,input);room.Advance(tick++);
            Need(room.Leaps[1].Winding,"incapacitate survived direct damage");
        }else{
            while(tick<=land+6)room.Advance(tick++);
            Need(Math.Abs(room.Movement.OriginForPeer(1).X-2.7f)<.015,"missing landing knockback");
        }
        Console.WriteLine("PASS {0}: windup cancel, aimed landing, airborne damage rejection, hit timing, energy and native input.",binding);
    }
    static void RagingRam(string game,StockBakkoRules rules)
    {
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var starts=new[]{new Vector2(-3,0),new Vector2(-3,3),new Vector2(-3,-4),new Vector2(-3,-7)};
        var roster=new[]{ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko};
        var room=new TeamArenaWorld(new[]{1,2,1,2},ids,starts,Path.Combine(game,@"Battlerite\Maps"),Map,
            new Vector2(),rules,260,.7,0,roster,null,new[]{new[]{StockBakkoRules.RagingRamRite},null,null,null});
        int tick=0;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        var events=new StockBakkoDefense.Status[2];
        for(int i=0;i<2;i++){
            int seat=i;room.Defense[i].SpawnStatus=e=>events[seat]=e;
            Need(room.Submit(i,1,Input(ids[i],room.Match.LastTick,new Vector2(),InputFlags.Ability5)),"missing E input");
        }
        for(int i=0;i<25;i++)room.Advance(tick++);
        for(int i=0;i<2;i++){
            var e=events[i];
            Need(e!=null && e.Type==(i==0?925881823:1029498819) && e.SourceAbility==(i==0?1860143224:1546404495),
                "wrong travel object on a mixed Raging Ram and base roster");
            Need(room.Defense[i].DashReadyTick-e.Tick==(i==0?210:240),"private cooldown mismatch");
            double travel=(room.Movement.OriginForPeer(i)-starts[i]).Length();
            Need(Math.Abs(travel-(i==0?6:4.8))<.015,"dash range mismatch");
        }
        Console.WriteLine("PASS Raging Ram and ordinary Bakko in one Arena, native replacements, 6/4.8 range, 7/8-second cooldowns.");
    }
    static void DizzyingDash(string game,StockBakkoRules rules,bool wall,bool equipped)
    {
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var starts=new[]{new Vector2(-2,0),new Vector2(1,0),new Vector2(-2,5),new Vector2(1,5)};
        var types=new[]{ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko};
        var room=new TeamArenaWorld(new[]{1,2,1,2},ids,starts,Path.Combine(game,@"Battlerite\Maps"),Map,
            new Vector2(),rules,260,.7,0,types,null,new[]{equipped?new[]{StockBakkoRules.DizzyingDashRite}:null,null,null,null});
        int tick=0,sequence=0;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        var east=new Vector2(1,0);
        if(wall){
            float range=room.Movement.WallDistance(starts[1],east,100);
            room.Movement.DisplaceTo(1,starts[1]+east*(range-1.1f));
            room.Movement.DisplaceTo(0,room.Movement.OriginForPeer(1)-east*3);
        }
        var statuses=new Dictionary<int,int>();
        room.Defense[0].SpawnStatus=status=>{
            Need(status.SourceAbility==rules.DashAbility,"wrong source on Shield Dash effect");
            if(status.Type==rules.DizzyingSnare)
                Need(status.Target==1 && status.DurationTicks==75,"wrong snare target or duration");
            statuses.Add(status.Type,status.Tick);
        };
        Need(room.Submit(0,++sequence,Input(ids[0],room.Match.LastTick,new Vector2(),InputFlags.Ability5)),"dash input rejected");
        room.Advance(tick++);
        for(int i=0;i<24;i++)room.Advance(tick++);
        int expectedDamage=wall?(equipped?18:12):0;
        Need(room.Vitals.HealthForPeer(1)==260-expectedDamage,"wrong wall bonus or unexpected open damage");
        Need(statuses.ContainsKey(rules.DizzyingSnare)==equipped && statuses.ContainsKey(rules.StunObject)==wall,
            "wrong rite or wall status");
        if(equipped){
            int expected=wall?statuses[rules.StunObject]:statuses[rules.DashObject]+15;
            Need(statuses[rules.DizzyingSnare]==expected,"snare must start on the last carry tick");
        }
        if(!wall){
            // Reposition into clear space to isolate walk speed from map collision.
            room.Movement.DisplaceTo(1,new Vector2(1,0));
            Func<double> walk=()=>{
                var prev=room.Movement.OriginForPeer(1);
                Need(room.Submit(1,++sequence,Input(ids[1],room.Match.LastTick,new Vector2(0,1),InputFlags.None)),"walk input rejected");
                room.Advance(tick++);return (room.Movement.OriginForPeer(1)-prev).Length();
            };
            Need(Math.Abs(walk()-(equipped?3:4)/30.0)<.001,"unexpected walk speed on release");
            if(equipped){
                int end=statuses[rules.DizzyingSnare]+75;
                while(tick<end-1)room.Advance(tick++);
                room.Movement.DisplaceTo(1,new Vector2(1,0));
                Need(Math.Abs(walk()-.1)<.001 && Math.Abs(walk()-4/30.0)<.001,"snare did not expire on the correct tick");
            }
        }
        Console.WriteLine("PASS Dizzying Dash equipped={0} wall={1} damage={2}",equipped,wall,expectedDamage);
    }
    public sealed class ChargeFixture
    {
        public string Map {get;set;}
        public float[][] Positions {get;set;}
        public int[] Health {get;set;}
        public float[] Endpoint {get;set;}
        public bool Closed {get;set;}
        public bool Mammoth {get;set;}
    }
    static void OriginalCharge(string game,string path)
    {
        var json=new System.Web.Script.Serialization.JavaScriptSerializer();
        var fixture=json.Deserialize<ChargeFixture>(File.ReadAllText(path));
        var archive=Path.Combine(game,"Old","409");
        var rules=StockBakkoRules.Load(game,Path.Combine(archive,"Gameplay.go.bin"));
        var origins=new Vector2[6];var ids=new GameObjectId[6];var roster=new ArenaChampion[6];
        var radii=new float[6];var loadouts=new int[6][];
        var teams=new[]{1,2,2,2,1,1};
        for(int i=0;i<origins.Length;i++){
            var pos=i<fixture.Positions.Length?fixture.Positions[i]:new float[]{14+i,4};
            origins[i]=new Vector2(pos[0],pos[1]);ids[i]=new GameObjectId((uint)(200+i),1);
            roster[i]=ArenaChampion.Bakko;radii[i]=i==0?(float)rules.MapRadius:.6f;
        }
        if(fixture.Mammoth)loadouts[0]=new[]{StockBakkoRules.MammothStompRite};
        var room=new TeamArenaWorld(teams,ids,origins,Path.Combine(archive,"Maps"),fixture.Map,
            new Vector2(),rules,260,.6,0,roster,null,loadouts);
        room.Movement.SetArenaRadii(radii);
        int tick=0,release=-1;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        if(fixture.Closed)room.Movement.ResetArenaRound(room.Match.LastTick,origins);
        for(int i=0;i<fixture.Health.Length;i++)room.Vitals.Hit(i,room.Match.LastTick,260-fixture.Health[i],false);
        room.Vitals.GainEnergy(0,100);
        var cmd=Input(ids[0],room.Match.LastTick,new Vector2(),InputFlags.Ability7);
        cmd.Direction=(new Vector2(fixture.Endpoint[0],fixture.Endpoint[1])-origins[0]).Normalized;
        var events=new List<int[]>();
        room.LeapStatus+=(o,t,type,ability,duration,secs,end,dir)=>{
            if(type==rules.ChargeObject)release=room.Match.LastTick;
            events.Add(new[]{type,t,duration});
        };
        Need(room.Submit(0,1,cmd),"original charge fixture input");
        int stop=tick+75;
        for(;tick<stop;tick++){
            events.Clear();room.Advance(tick);
            if(release<0)continue;
            var actors=new List<object>();
            for(int i=0;i<fixture.Positions.Length;i++){
                var pos=room.Movement.OriginForPeer(i);
                actors.Add(new {x=pos.X,y=pos.Y,hp=room.Vitals.HealthForPeer(i)});
            }
            Console.WriteLine(json.Serialize(new {age=tick-release,windup=release-room.Charges[0].Start,actors,events,
                energy=room.Vitals.EnergyForPeer(0),active=room.Charges[0].Active}));
        }
    }
    static void HeroicCharge(string game,StockBakkoRules rules,bool mammoth)
    {
        int count=mammoth?6:4;
        var ids=new GameObjectId[count];var roster=new ArenaChampion[count];var teams=new int[count];
        var starts=new Vector2[count];var rites=new int[count][];
        for(int i=0;i<count;i++){
            ids[i]=new GameObjectId((uint)(200+i),1);roster[i]=ArenaChampion.Bakko;teams[i]=i%2+1;
            starts[i]=new Vector2(-6+i,7);
        }
        starts[0]=new Vector2(-5,0);starts[1]=new Vector2(-1,0);starts[2]=new Vector2(1,1);
        starts[3]=new Vector2(2,0);
        if(mammoth){
            rites[0]=new[]{StockBakkoRules.MammothStompRite};
            // This opponent is in reach of Bakko's impact but outside a circle
            // centered on the carried fighter, as in original cast 2066.
            starts[5]=new Vector2(-1.85f,2.35f);
        }
        var room=new TeamArenaWorld(teams,ids,starts,Path.Combine(game,@"Battlerite\Maps"),Map,new Vector2(),rules,260,.6,0,roster,null,rites);
        int tick=0,sequence=0,grab=-1,area=-1,release=-1,stunTicks=-1;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        Action<InputFlags> press=flag=>{
            Need(room.Submit(0,++sequence,Input(ids[0],room.Match.LastTick,new Vector2(),flag)),"Heroic Charge input");
            room.Advance(tick++);
        };
        room.LeapStatus+=(owner,target,type,ability,duration,seconds,end,dir)=>{
            if(ability!=rules.ChargeAbility)return;
            if(type==rules.ChargeObject)release=room.Match.LastTick;
            if(type==rules.CarryObject)grab=room.Match.LastTick;
            if(type==rules.StunObject && target==1){area=room.Match.LastTick;stunTicks=duration;}
        };
        press(InputFlags.Ability7);Need(!room.Charges[0].Active,"free ultimate");
        room.Vitals.GainEnergy(0,100);press(InputFlags.Ability7);press(InputFlags.Interrupt);
        Need(!room.Charges[0].Active && room.Vitals.EnergyForPeer(0)==100,"cancelled ultimate spent energy");
        int start=tick;press(InputFlags.Ability7);
        while(tick<start+70)room.Advance(tick++);
        Need(release==start+24 && room.Vitals.EnergyForPeer(0)==0 && !room.Charges[0].Active,"ultimate release or recovery");
        Need(grab>release && area>grab && room.Vitals.HealthForPeer(1)==197,"ultimate primary 35 + 28 damage");
        Need(room.Vitals.HealthForPeer(3)==232 && room.Vitals.HealthForPeer(2)==260,"ultimate secondary or ally damage");
        if(mammoth)Need(room.Vitals.HealthForPeer(5)==232,"Heroic Charge splash must be centered on Bakko");
        Need(stunTicks==(mammoth?30:8),"ultimate stun duration");
        Console.WriteLine("PASS {0}v{0} Heroic Charge F windup 24, 100 energy, grab +{1}, impact +{2}, primary 63 and secondary 28, stun {3} ticks.",count/2,grab-release,area-release,stunTicks);
    }
    static void OffAxisCarry(string game,StockBakkoRules rules)
    {
        // Original 251029-050819: carry at 746 and pin at 749. The target
        // crosses the dash heading when it first snaps in front of the shield.
        var ids=new[]{new GameObjectId(40,1),new GameObjectId(11,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var origin=new Vector2(-20.0619411f,1.91672683f);
        var starts=new[]{origin,new Vector2(-22.83f,4.57f),new Vector2(10,0),new Vector2(14,0)};
        var roster=new[]{ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko};
        var room=new TeamArenaWorld(new[]{1,2,1,2},ids,starts,Path.Combine(game,@"Battlerite\Maps"),Map,
            new Vector2(),rules,260,.6,0,roster);
        int tick=0,release=-1,carry=-1,stun=-1;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        room.Movement.ResetArenaRound(room.Match.LastTick,starts);
        room.Movement.SetArenaRadii(new[]{(float)rules.MapRadius,.6f,.6f,.6f});
        room.Defense[0].SpawnStatus=s=>{
            if(s.Type==rules.DashObject)release=s.Tick;
            if(s.Type==rules.CarryObject)carry=s.Tick;
            if(s.Type==rules.StunObject)stun=s.Tick;
        };
        var cmd=Input(ids[0],room.Match.LastTick,new Vector2(),InputFlags.Ability5);
        cmd.Direction=(new Vector2(-24.32f,4.12f)-origin).Normalized;
        Need(room.Submit(0,1,cmd),"original off-axis dash input");
        int stop=tick+30;
        while(tick<stop)room.Advance(tick++);
        Need(release>=0 && carry-release==6 && stun-release==9,"off-axis carry contacted a wall on the wrong tick");
        Need(room.Vitals.HealthForPeer(1)==248,"off-axis wall stun damage");
        Console.WriteLine("PASS original off-axis pickup at +6 and 12-damage pin at +9 with the spawn barrier active.");
    }
    static void OriginalSlamRoom(string game,bool closeGates)
    {
        // Match 250728-060024 at release 1409. Replay positions for the dummy
        // are quantized to hundredths. Use a stationary player with its radii.
        var archive=Path.Combine(game,"Old","409");
        var rules=StockBakkoRules.Load(game,Path.Combine(archive,"Gameplay.go.bin"));
        var ids=new[]{new GameObjectId(40,1),new GameObjectId(16,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var origin=new Vector2(-21.5981522f,1.04222763f);
        var spawns=new[]{origin,new Vector2(-22.10f,4.61f),new Vector2(10,0),new Vector2(14,0)};
        var types=new[]{ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko};
        var room=new TeamArenaWorld(new[]{1,2,1,2},ids,spawns,Path.Combine(archive,"Maps"),
            "37bc7bd5353c26b4e93cb844b3c67c12",new Vector2(),rules,60,.6,0,types);
        int tick=0;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        if(closeGates)room.Movement.ResetArenaRound(room.Match.LastTick,spawns);
        int release=-1,impact=-1,stun=-1;
        room.Defense[0].SpawnStatus=s=>{
            if(s.Type==rules.SlamObject)release=s.Tick;
            if(s.Type==rules.SlamSlowObject)impact=s.Tick;
            if(s.Type==rules.SlamStunObject)stun=s.Tick;
        };
        room.Vitals.GainEnergy(0,57);
        var cmd=Input(ids[0],room.Match.LastTick,new Vector2(),InputFlags.EXAbility2);
        cmd.Direction=(new Vector2(-22.51f,6.97f)-origin).Normalized;
        Need(room.Submit(0,1,cmd),"original EX comparison input");
        Console.WriteLine("fromRelease,casterX,casterY,targetX,targetY,hp,energy,impact,stun");
        int stop=tick+40;
        for(;tick<stop;tick++){
            room.Advance(tick);
            if(release<0)continue;
            var a=room.Movement.OriginForPeer(0);var b=room.Movement.OriginForPeer(1);
            Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0},{1:R},{2:R},{3:R},{4:R},{5},{6},{7},{8}",tick-release,a.X,a.Y,b.X,b.Y,
                room.Vitals.HealthForPeer(1),room.Vitals.EnergyForPeer(0),tick==impact,tick==stun));
        }
    }
    static void ShieldSlam(string game,StockBakkoRules rules,bool wall)
    {
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var spawns=new[]{new Vector2(-2,0),new Vector2(1,0),new Vector2(-2,4),new Vector2(1,4)};
        var types=new[]{ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko};
        var room=new TeamArenaWorld(new[]{1,2,1,2},ids,spawns,Path.Combine(game,@"Battlerite\Maps"),Map,
            new Vector2(),rules,260,.7,0,types);
        int tick=0,sequence=0;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        var east=new Vector2(1,0);
        if(wall){
            float distance=room.Movement.WallDistance(spawns[1],east,100);
            Need(!float.IsInfinity(distance) && distance>3,"wall fixture requires a nearby east wall");
            room.Movement.DisplaceTo(1,spawns[1]+east*(distance-2));
            room.Movement.DisplaceTo(0,room.Movement.OriginForPeer(1)-east*3);
        }
        var targetStart=room.Movement.OriginForPeer(1);
        Action<int,InputFlags> press=(seat,flags)=>{
            var cmd=Input(ids[seat],room.Match.LastTick,new Vector2(),flags & ~InputFlags.EX);
            cmd.Held=flags;cmd.Direction=east;
            Need(room.Submit(seat,++sequence,cmd),"shield slam room input rejected");room.Advance(tick++);
        };
        Action<int> step=n=>{while(n-->0)room.Advance(tick++);};
        var effects=new Dictionary<int,int>();
        room.Defense[0].SpawnStatus=s=>{
            Need(s.SourceAbility==rules.SlamAbility,"incorrect source ability on EX effect");
            Need(s.Target==(s.Type==rules.SlamObject?0:1),"EX effect on wrong body");
            effects.Add(s.Type,s.Tick);
        };
        var flags=wall?InputFlags.Ability5|InputFlags.EX:InputFlags.EXAbility2;
        press(0,flags);Need(!room.Defense[0].Busy && effects.Count==0,"unpaid EX became a regular dash");
        room.Vitals.GainEnergy(0,25);
        press(0,flags);press(0,InputFlags.Interrupt);step(7);
        Need(room.Vitals.EnergyForPeer(0)==25 && room.Defense[0].DashReadyTick==0,"cancelled windup spent EX energy or cooldown");
        press(0,flags);step(6);
        Need(room.Vitals.EnergyForPeer(0)==0 && effects.ContainsKey(rules.SlamObject),"EX release did not pay and publish travel");
        step(4);
        Need(room.Vitals.HealthForPeer(1)==248 && room.Vitals.HealthForPeer(3)==260 &&
            effects[rules.SlamSlowObject]==effects[rules.SlamPushObject],"slam contact must damage one hostile and apply both statuses");
        if(!wall){
            press(1,InputFlags.Ability4);
            Need(!room.Defense[1].Busy,"carried knockback target could start a cast");
        }
        step(30);
        double pushed=(room.Movement.OriginForPeer(1)-targetStart).Length();
        Need(wall ? pushed<6 && effects.ContainsKey(rules.SlamStunObject) :
            Math.Abs(pushed-6)<.01 && !effects.ContainsKey(rules.SlamStunObject),"open or wall knockback incorrect");
        if(!wall){
            var north=new Vector2(0,1);
            Func<float> walk=()=>{
                var before=room.Movement.OriginForPeer(1);
                var cmd=Input(ids[1],room.Match.LastTick,north,InputFlags.None);
                Need(room.Submit(1,++sequence,cmd),"target walk packet rejected");room.Advance(tick++);
                return (room.Movement.OriginForPeer(1)-before).Length();
            };
            float slowed=walk();step(80);
            float free=walk();
            Need(slowed>0 && slowed<free*.75f && Math.Abs(free-4f/30)<.002,"fading snare did not limit and then restore movement");
        }
        press(0,InputFlags.Ability5);
        Need(!room.Defense[0].Busy && room.Defense[0].DashReadyTick>tick,"base E did not respect EX cooldown");
        Console.WriteLine("PASS Shield Slam {0} via {1}: 12 damage, knockback {2:F2}, wall stun {3}.",wall?"wall":"open",flags,pushed,wall);
    }
    static void TeamDefense(string game,StockBakkoRules rules,StockThornRules thorn)
    {
        var types=new[]{ArenaChampion.Bakko,ArenaChampion.Thorn,ArenaChampion.Illaoi,ArenaChampion.Bakko};
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var spawns=new[]{new Vector2(-1,0),new Vector2(1,0),new Vector2(-1,1),new Vector2(5,2)};
        var room=new TeamArenaWorld(new[]{1,2,1,2},ids,spawns,Path.Combine(game,@"Battlerite\Maps"),Map,
            new Vector2(),rules,260,.7,0,types,thorn);
        int tick=0,sequence=0;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting) room.Advance(tick++);
        Action<int,InputFlags,float,float> press=(seat,slot,x,y)=>{
            var cmd=Input(ids[seat],room.Match.LastTick,new Vector2(),slot);cmd.Direction=new Vector2(x,y);
            Need(room.Submit(seat,++sequence,cmd),"defense input rejected");room.Advance(tick++);
        };
        Action<int> step=count=>{for(int t=0;t<count;t++)room.Advance(tick++);};
        press(0,InputFlags.Ability1,1,0);step(1);
        press(0,InputFlags.Ability4,1,0);step(4);
        Need(room.Defense[0].Guarding,"Bulwark did not activate");
        press(1,InputFlags.Ability1,-1,0);step(16);
        Need(room.Vitals.HealthForPeer(0)==260,"frontal Root Claw penetrated Bulwark");
        step(60);
        for(int i=0;i<5;i++){press(0,InputFlags.Ability1,1,0);step(18);}
        Need(room.Vitals.EnergyForPeer(0)==30 && room.Vitals.HealthForPeer(1)==215,"axe damage or shared energy ledger incorrect");
        press(0,InputFlags.Ability6,1,0);step(6);
        Need(room.WarShout.Remaining(0)==40 && room.WarShout.Remaining(2)==40 && room.WarShout.Remaining(1)==0 &&
            room.Vitals.EnergyForPeer(0)==5,"War Shout did not shield allies or spend exactly 25 energy");
        press(1,InputFlags.Ability1,-1,0);step(17);
        Need(room.Vitals.HealthForPeer(0)==260 && room.WarShout.Remaining(0)==27,"shield did not absorb the stock 13-damage melee");
        Need(room.Vitals.PeriodicHit(0,tick,2.5,1)==0 && room.WarShout.Remaining(0)==24.5,"shield rounded a fractional pulse");
        Need(room.Vitals.Hit(0,tick,25,true,1)==.5 && room.Vitals.HealthForPeer(0)==259.5,"fractional shield overflow");
        Need(room.Vitals.Heal(0,3.25)==.5 && room.Vitals.HealthForPeer(0)==260,"healing cap lost fractional health");
        step(80);
        Need(room.WarShout.Remaining(0)==0 && room.WarShout.Remaining(2)==0,"team shield did not expire");
        int deaths=0;
        room.Vitals.Died+=(victim,source)=>{Need(victim==0 && source==1,"wrong lethal pulse owner");deaths++;};
        room.Vitals.PeriodicHit(0,tick,259.75,1);
        Need(room.IsAlive(0) && room.Vitals.HealthForPeer(0)==.25,"quarter-health target died early");
        Need(room.Vitals.PeriodicHit(0,tick,2.5,1)==.25 && !room.IsAlive(0),"lethal pulse was rounded");
        Need(room.Vitals.Heal(0,3.25)==0 && room.Vitals.PeriodicHit(0,tick,1.5,1)==0 && deaths==1,"repeated death or revived by heal");
        Console.WriteLine("PASS mixed team combat: Bulwark blocked Root Claw, War Axe earned 30 energy, and War Shout spent 25 to shield Bakko and allied Illaoi. Thorn took damage and shared no shield. Absorption and expiry verified.");
    }
}
