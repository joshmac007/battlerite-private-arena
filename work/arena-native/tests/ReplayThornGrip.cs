using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayThornGrip
{
    internal static void BranchOut(string game,string output){
        var rules=StockThornRules.Load(game);
        var cases=new List<object>();
        foreach(bool extended in new[]{false,true})foreach(double distance in new[]{1.8,4.6}){
            var caster=new StockThornCombat(rules,0,1,extended);
            var chain=extended?rules.ExtendedChain:rules.Chain;
            var ids=extended?new[]{1939205838,615128300,423680046}:new[]{924650616,2085496928,1861865761};
            var target=new StockThornCombat.Body{Peer=1,Team=2,Alive=true,Radius=.35,Position=new StockBakkoCombat.Point(distance,0)};
            var aim=new StockBakkoCombat.Point(1,0);var origin=new StockBakkoCombat.Point();
            var hits=new List<int>();var damage=new List<int>();var releases=new List<int>();int gripCount=0;
            caster.Damage=(seat,amount)=>damage.Add(amount);
            caster.Released=release=>{
                hits.Add(release.Targets.Count);releases.Add(release.Tick);
                if(release.GrippedPeer==1)gripCount++;
            };
            int tick=0;
            for(int phase=0;phase<3;phase++){
                int limit=tick+45;
                while(!caster.Press(tick,aim)){
                    if(++tick>limit)throw new InvalidDataException("Chain input rejected");
                }
                if(caster.Current.Ability!=ids[phase] || caster.SelectedPrimary(tick).Ability!=ids[phase] ||
                   caster.Index!=(extended?phase+2:phase==2?5:phase))
                    throw new InvalidDataException("Incorrect primary selection");
                while(releases.Count==phase && tick<limit)caster.Advance(tick++,origin,new[]{target});
                if(releases.Count==phase)throw new InvalidDataException("Missing claw release");
            }
            int[] expected=distance<2?new[]{13,13,extended?20:16}:extended?new[]{20}:new int[0];
            if(!damage.SequenceEqual(expected) || gripCount!=(distance<2 || extended?1:0) ||
               caster.SelectedPrimary(tick).Ability!=ids[0] || Math.Abs(chain[2].Reach-(extended?4.2:3.5))>.001)
                throw new InvalidDataException("Branch Out contact, damage, range or chain reset differs");
            cases.Add(new{extended,distance,targetRadius=target.Radius,abilities=ids,reach=chain[2].Reach,hits,damage,gripCount,releases});
        }
        File.WriteAllText(output,new JavaScriptSerializer().Serialize(new{cases,
            scope="Private casts at matched distances. The retail definitions and English tooltip establish range and bonus damage. Original Branch Out match behavior has not been observed."}));
    }
    public class Pose { public float x,y,aimX,aimY; public Vector2 Position(){return new Vector2(x,y);} }
    public sealed class Step : Pose { public int tick,ms; }
    public sealed class Clap { public int onset,release; public float[] aim,center; }
    public sealed class Cast {
        public string recording,map; public int tick,champion,pullEnd; public float[] aim,endpoint;
        public Pose caster; public Step[] track; public double duration,blend; public Clap clap;
    }
    public sealed class Enemy { public int[] actor; public int champion; public Pose before,after; }
    public sealed class Selection { public int tick; public int? guardStart; public string recording,map; public Pose caster; public int[] target; public Enemy[] enemies; }
    public sealed class Evidence { public Cast[] cases; public Selection[] selections; }
    static int Seat(int champion){return champion==(int)ArenaChampion.Freya?1:3;}

    internal static void Run(string game,string original,string blazeFile,string output){
        var json=new JavaScriptSerializer();
        var evidence=json.Deserialize<Evidence>(File.ReadAllText(original));
        var blazes=json.Deserialize<ReplayBlaze.Evidence>(File.ReadAllText(blazeFile)).cases;
        var bakko=StockBakkoRules.Load(game);var thorn=StockThornRules.Load(game);
        var potion=TeamArenaWorld.PotionRules.Load(game);var electric=TeamArenaWorld.ElectricRules.Load(game);var ashka=StockAshkaRules.Load(game);
        var ids=Enumerable.Range(200,4).Select(i=>new GameObjectId((uint)i,1)).ToArray();
        var starts=new[]{new Vector2(-5,2),new Vector2(7,1),new Vector2(-8,4),new Vector2(9,4)};
        var rows=new List<object>();var choices=new List<object>();int hits=0,exactEnd=0,matches=0;double maxEndpoint=0,maxTrack=0;
        foreach(var s in evidence.selections){
            var c=evidence.cases.SingleOrDefault(row=>row.tick==s.tick && row.recording==s.recording);
            var concurrent=c==null?null:blazes.Where(g=>g.recording==c.recording && g.shot!=null).Select(g=>g.shot)
                .SingleOrDefault(b=>b.target!=null && b.target.SequenceEqual(s.target) && b.end>=s.tick && b.end<=c.pullEnd);
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,starts,Path.Combine(game,@"Battlerite\Maps"),s.map,new Vector2(),
                bakko,bakko.MaxHealth,bakko.SpellRadius,0,new[]{ArenaChampion.Thorn,ArenaChampion.Freya,ArenaChampion.Ashka,ArenaChampion.Lucie},
                thorn,new[]{new int[0],new int[0],new[]{StockAshkaRules.MoltenCoreRite},new int[0]},ashka,potionRules:potion,electricRules:electric);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            Action<int,Vector2> swing=(seat,dir)=>room.Submit(seat,tick,new NativeTrainingInput{Actor=ids[seat],
                Ack=room.Match.LastTick,Direction=dir,Pressed=InputFlags.Ability1});
            int release=tick+44+(int)Math.Ceiling(thorn.Chain[2].Cast*30-1e-8);
            int? blazeImpact=null;
            room.AshkaStatus+=(src,dst,type,ability,seconds,position)=>{
                if(type==ashka.BlazePush && ability==ashka.Blaze.Ability && src==2 && dst==1)blazeImpact=room.Match.LastTick-release+s.tick;
            };
            int? guardInput=s.guardStart.HasValue?release-(s.tick-s.guardStart)-(int)Math.Ceiling(electric.Windup*30-1e-8):(int?)null;
            Action advance=()=>{
                if(concurrent!=null && tick==release-52)
                    room.Submit(2,tick,new NativeTrainingInput{Actor=ids[2],Ack=room.Match.LastTick,Direction=new Vector2(0,1),Pressed=InputFlags.Ability5});
                if(concurrent!=null && tick==release+concurrent.onset-s.tick){
                    var at=concurrent.caster.Position();room.Movement.AdvanceFlight(2,at,at,1);
                    swing(2,ReplayBlaze.Vec(concurrent.direction).Normalized);
                }
                if(tick==guardInput)room.Submit(1,tick,new NativeTrainingInput{Actor=ids[1],Ack=room.Match.LastTick,
                    Direction=new Vector2(-1,0),Pressed=InputFlags.Ability4});
                room.Advance(tick++);
            };
            for(int i=0;i<2;i++){
                swing(0,new Vector2(-1,0));
                for(int age=0;age<22;age++)advance();
            }
            var caster=s.caster.Position();
            room.Movement.AdvanceFlight(0,caster,caster,1);
            foreach(int seat in new[]{1,3})room.Movement.AdvanceFlight(seat,new Vector2(30,0),new Vector2(30,0),1);
            TeamArenaWorld.GripMotion motion=null;int naturalEnds=0,selected=-1;
            StockThornCombat.Release attack=null;
            room.ThornReleased+=(source,result)=>{if(source==0)attack=result;};
            room.GripStarted+=(source,target,g)=>{if(source==0){motion=g;selected=target;}};
            room.GripEnded+=(target,natural)=>{if(target==selected && natural)naturalEnds++;};
            var aim=c==null?new Vector2(s.caster.aimX,s.caster.aimY):new Vector2(c.aim[0],c.aim[1]);
            swing(0,aim);
            while(tick<release)advance();
            foreach(var e in s.enemies){
                int seat=Seat(e.champion);
                float speed=seat==1?electric.Speed:potion.WalkSpeed;
                var center=e.after.Position();
                var from=e.before==null?center:e.before.Position();
                var movement=(center-from)*(30f/speed);
                // Position changes larger than a walking step can include another ability.
                if(movement.Length()>1){from=center;movement=new Vector2();}
                room.Movement.AdvanceFlight(seat,from,from,1);
                room.Submit(seat,tick,new NativeTrainingInput{Actor=ids[seat],Ack=room.Match.LastTick,Held=InputFlags.Move,Movement=movement});
            }
            advance();
            if(attack==null || attack.Phase!=2 || attack.Tick!=release)throw new InvalidDataException("Third claw failed to release at "+s.tick);
            if(room.Electric[1].Active!=s.guardStart.HasValue)throw new InvalidDataException("Electric Shield timing at "+s.tick);
            int expected=s.target==null?-1:Seat(c.champion);
            if(expected==selected)matches++;
            choices.Add(new{s.tick,expectedSeat=expected,actualSeat=selected,guardActive=room.Electric[1].Active});
            if(c==null)continue;
            if(motion==null || expected!=selected){
                rows.Add(new{c.tick,c.champion,matchedTarget=false});
                continue;
            }
            hits++;
            int end=-1;int? firstPathMismatch=null;double pathError=0;
            var samples=new List<object>();
            double? clapCenterError=null;
            foreach(var step in c.track){
                if(c.clap!=null && step.tick==c.clap.onset)room.Submit(selected,tick,new NativeTrainingInput{Actor=ids[selected],
                    Ack=room.Match.LastTick,Direction=new Vector2(c.clap.aim[0],c.clap.aim[1]),Pressed=InputFlags.Ability5});
                if(step.ms!=0)room.Advance(tick++,motion.Clock+step.ms/1000.0);
                if(c.clap!=null && step.tick==c.clap.release){
                    var actor=room.Electric[selected];
                    if(actor.ClapLand!=tick-1+(int)Math.Ceiling(electric.Clap.Travel*30-1e-8))throw new InvalidDataException("Concurrent Thunderclap release at "+step.tick);
                    clapCenterError=(actor.ClapCenter-new Vector2(c.clap.center[0],c.clap.center[1])).Length();
                }
                if(end<0 && !room.BeingGripped(selected))end=step.tick;
                var at=room.Movement.OriginForPeer(selected);
                double error=(at-step.Position()).Length();
                if(step.tick<=c.pullEnd){
                    pathError=Math.Max(pathError,error);
                    if(error>.025 && firstPathMismatch==null)firstPathMismatch=step.tick;
                }
                samples.Add(new{step.tick,step.ms,x=at.X,y=at.Y,error});
            }
            if(naturalEnds!=1)throw new InvalidDataException("Grip cleanup at "+c.tick);
            if(concurrent!=null && blazeImpact!=concurrent.end)throw new InvalidDataException("Overlapping Blaze impact at "+c.tick);
            double endpointError=(motion.End-new Vector2(c.endpoint[0],c.endpoint[1])).Length();
            maxEndpoint=Math.Max(maxEndpoint,endpointError);maxTrack=Math.Max(maxTrack,pathError);
            if(end==c.pullEnd)exactEnd++;
            rows.Add(new{c.tick,c.champion,matchedTarget=true,endpointError,pathError,firstPathMismatch,c.pullEnd,privateEnd=end,
                durationError=motion.Duration-c.duration,blendError=motion.Blend-c.blend,clapCenterError,blazeImpact,samples});
        }
        File.WriteAllText(output,json.Serialize(new{version=410,cases=rows.Count,hits,exactEnd,maxEndpoint,maxTrack,rows,selections=choices.Count,matchedSelections=matches,choices,
            scope="Normal Thorn primary chain with opposing champions' release positions and final walking step when within walk speed. Includes the observed Electric Shield, Thunderclap and Molten Core Fireball interactions. Other casts and subsequent walking are omitted. Paths are compared through retail status expiry."}));
        Console.WriteLine("Root Grip champion targeting: {0}/{1} recorded selections.",matches,choices.Count);
        Console.WriteLine("Thorn champion pulls: {0}/{1} hits, {2} exact expiry ticks, max endpoint error {3:F3}, max trajectory error {4:F3}.",hits,rows.Count,exactEnd,maxEndpoint,maxTrack);
        if(rows.Count<8 || hits!=rows.Count || matches!=choices.Count || maxEndpoint>.025 || exactEnd!=rows.Count || maxTrack>.41)
            throw new InvalidDataException("Champion pull targeting, geometry or expiry differs from retail");
    }
}
