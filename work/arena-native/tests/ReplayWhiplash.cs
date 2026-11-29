using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayWhiplash {
    static int Seat(int champion){
        if(champion==(int)ArenaChampion.Thorn)return 1;
        if(champion==(int)ArenaChampion.Lucie)return 0;
        return champion==(int)ArenaChampion.Freya?2:3;
    }
    static int AlignedPress(ReplayClutch.Cast c,int release,double duration,double rate){
        int relative=release-c.onset+1;
        int press=c.onset;
        for(int i=1;i<=relative;i++)
            if((c.clock[relative]-c.clock[i-1])*.001*rate>=duration)press=c.onset+i-1;
        return press;
    }
    internal static void Run(string game,string original,string output){
        var json=new JavaScriptSerializer{MaxJsonLength=32000000};
        var recordings=json.Deserialize<ReplayClutch.Recording[]>(File.ReadAllText(original));
        var thorn=StockThornRules.Load(game);var bakko=StockBakkoRules.Load(game);
        var potion=TeamArenaWorld.PotionRules.Load(game);var electric=TeamArenaWorld.ElectricRules.Load(game);
        var picks=new[]{ArenaChampion.Lucie,ArenaChampion.Thorn,ArenaChampion.Freya,ArenaChampion.Bakko};
        var ids=Enumerable.Range(200,4).Select(i=>new GameObjectId((uint)i,1)).ToArray();
        int coupledHits=0,coupledExtra=0;
        var coupledDifferences=new List<object>();
        var endpointErrors=new List<double>();
        var rows=new List<object>();int accepted=0,originalReleaseTicks=0,alignedSpins=0,exactStarts=0,exactUsedEnds=0,exactSpinEnds=0;
        int expectedPulses=0,exactPulses=0,extra=0,guardsTriggered=0,barbMatches=0,windowsMissing=0,windowsExtra=0;
        foreach(var record in recordings)foreach(var c in record.cases)foreach(int pass in new[]{0,1,2}){
            bool alignSpin=pass!=0;
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{new Vector2(-7,2),new Vector2(7,0),new Vector2(-7,-2),new Vector2(12,5)},
                Path.Combine(game,@"Battlerite\Maps"),record.map,new Vector2(),bakko,bakko.MaxHealth,bakko.SpellRadius,0,picks,thorn,
                new[]{new int[0],c.rites.Where(id=>TeamArenaWorld.SupportsRite(ArenaChampion.Thorn,id)).ToArray(),new int[0],new int[0]},
                electricRules:electric,potionRules:potion);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            if(c.orbs.Any(o=>o!=null))while(room.Orb==null)room.Advance(tick++);
            var window=c.recasts.SingleOrDefault(r=>r.type==thorn.Whiplash.Window);
            var spin=c.recasts.SingleOrDefault(r=>r.type==thorn.Whiplash.Effect);
            var source=c.actors.Single(a=>a.champion==(int)ArenaChampion.Thorn);
            var caster=source.samples[c.release-c.onset+1];var origin=new Vector2(caster.x,caster.y);
            var aim=ReplayBlaze.Vec(c.hand[0].xy)-origin;
            int first=AlignedPress(c,c.release,thorn.Clutch.Cast,1.28);
            int second=spin==null?-1:alignSpin?AlignedPress(c,spin.start,thorn.Whiplash.Cast,1.50):spin.onset;
            int now=c.onset-1,open=-1,close=-1,start=-1,end=-1,guards=0;
            var springReleases=new List<int>();
            room.LeapStatus+=(owner,target,type,ability,ticks,seconds,point,heading)=>{
                if(type==electric.Spring.Cast.Object)springReleases.Add(now);
            };
            var pushes=new List<Tuple<int,int>>();var barbs=new List<Tuple<int,int>>();
            var endpoints=new Dictionary<Tuple<int,int>,Vector2>();
            var geometry=new Dictionary<Tuple<int,int>,object>();
            room.WhiplashEffect+=(seat,isWindow,created,why)=>{
                if(isWindow){if(created)open=now;else close=now;}
                else if(created)start=now;else end=now;
            };
            room.AshkaStatus+=(owner,target,type,ability,duration,point)=>{
                if(type==thorn.Whiplash.Knockback && ability==thorn.Whiplash.Ability){
                    var contact=Tuple.Create(now,target);
                    pushes.Add(contact);
                    endpoints[contact]=point;
                }
                if(type==electric.Shield && owner==2)guards++;
            };
            room.Thorn[1].BarbsApplied+=(owner,target,skill)=>{if(skill==thorn.Whiplash)barbs.Add(Tuple.Create(now,target));};
            double offset=tick/30.0-c.clock[0]/1000.0;
            for(int i=0;i<c.clock.Length;i++,now++){
                if(pass==1 && spin!=null && i>0 && now>spin.start && now<=spin.end){
                    var privateCaster=room.Movement.OriginForPeer(1);
                    var originalCaster=new Vector2(source.samples[i-1].x,source.samples[i-1].y);
                    foreach(var a in c.actors){
                        int seat=Seat(a.champion);
                        if(seat!=0 && seat!=2 || a.samples[i-1]==null)continue;
                        var p=a.samples[i-1];
                        var target=room.Movement.OriginForPeer(seat);
                        var originalTarget=new Vector2(p.x,p.y);
                        var ray=originalTarget-originalCaster;
                        Vector2 normal;
                        bool blocked=ray.LengthSquared()>.000001f && room.Movement.ProjectileWallDistance(
                            originalCaster,ray.Normalized,ray.Length(),0,out normal)<ray.Length()-.0001f;
                        geometry[Tuple.Create(now,seat)]=new{distance=(target-privateCaster).Length(),
                            originalDistance=ray.Length(),casterError=(privateCaster-originalCaster).Length(),
                            targetError=(target-originalTarget).Length(),blocked};
                    }
                }
                foreach(var a in c.actors){
                    var p=a.samples[i];int seat=Seat(a.champion);
                    bool spring=seat==2 && c.springs.Any(j=>j.start<=now && now<j.end);
                    var pos=p!=null && (a==source || p.Health>0 && (p.unhittable==0 || spring))?new Vector2(p.x,p.y):new Vector2(35,0);
                    room.Movement.AdvanceFlight(seat,pos,pos,1);
                    if(a==source && p.Health<=0 && room.IsAlive(1))room.Vitals.Hit(1,tick,1000,true,0);
                }
                if(room.Orb!=null){
                    var o=c.orbs[Math.Max(0,i-1)];
                    room.Orb.PushSeconds=0;
                    room.Orb.Position=o==null?new Vector2(40,0):o.position==null?new Vector2():ReplayBlaze.Vec(o.position);
                    room.Orb.Health=o==null?0:o.health??bakko.RuneHealth;
                }
                if(now==first || now==second)room.Submit(1,tick,new NativeTrainingInput{Actor=ids[1],Pressed=InputFlags.Ability4,
                    Ack=room.Match.LastTick,Direction=aim.Normalized,HasAimLength=true,AimLength=aim.Length()});
                bool guard=c.guards.Any(g=>now==g.start-(int)Math.Ceiling(electric.Windup*30-1e-7));
                foreach(var a in c.actors){
                    int seat=Seat(a.champion);
                    if(seat!=0 && seat!=2)continue;
                    var p=a.samples[i];
                    if(p==null)continue;
                    var movement=new NativeTrainingInput{Actor=ids[seat],Ack=room.Match.LastTick,
                        Held=InputFlags.Move,Pressed=guard && seat==2?InputFlags.Ability4:0,
                        Movement=new Vector2(p.moveX.GetValueOrDefault(),p.moveY.GetValueOrDefault()),Direction=new Vector2(1,0)};
                    var jump=seat==2?c.springs.SingleOrDefault(j=>j.onset==now):null;
                    if(jump!=null){
                        var launch=a.samples[jump.start-c.onset+1];
                        movement.Pressed|=InputFlags.Ability3;
                        movement.Direction=ReplayBlaze.Vec(jump.direction).Normalized;
                        movement.HasAimLength=true;
                        movement.AimLength=(ReplayBlaze.Vec(jump.destination)-new Vector2(launch.x,launch.y)).Length();
                    }
                    room.Submit(seat,tick,movement);
                }
                // Recorded poses already include this tick's walk. Keep the input for impact effects.
                room.Movement.Advance(tick,seat=>false);
                if(pass==2 && i>0){
                    var positions=Enumerable.Repeat(new Vector2(35,0),4).ToArray();
                    foreach(var a in c.actors){
                        var p=a.samples[i-1];
                        bool spring=Seat(a.champion)==2 && c.springs.Any(j=>j.start<now && now<=j.end);
                        if(p!=null && (a==source || p.Health>0 && (p.unhittable==0 || spring)))positions[Seat(a.champion)]=new Vector2(p.x,p.y);
                    }
                    room.RestoreContactSnapshot(positions);
                }
                room.Advance(tick++,offset+c.clock[i]/1000.0);
            }
            if(!alignSpin){
                if(start>=0){accepted++;if(start==spin.start)originalReleaseTicks++;}
                continue;
            }
            if(pass==1){
                if(spin!=null && start>=0){
                    var expected=spin.hits.Where(h=>h.type==thorn.Whiplash.Knockback && h.champion.HasValue)
                        .Select(h=>Tuple.Create(h.start,Seat(h.champion.Value))).ToList();
                    coupledHits+=expected.Intersect(pushes).Count();coupledExtra+=pushes.Except(expected).Count();
                    foreach(var p in expected.Except(pushes))coupledDifferences.Add(new{c.release,tick=p.Item1,seat=p.Item2,kind="missing",geometry=geometry[p]});
                    foreach(var p in pushes.Except(expected))coupledDifferences.Add(new{c.release,tick=p.Item1,seat=p.Item2,kind="extra",geometry=geometry[p]});
                    foreach(var h in spin.hits.Where(h=>h.type==thorn.Whiplash.Knockback && h.champion.HasValue)){
                        Vector2 endpoint;
                        if(endpoints.TryGetValue(Tuple.Create(h.start,Seat(h.champion.Value)),out endpoint))
                            endpointErrors.Add((endpoint-ReplayBlaze.Vec(h.endpoint)).Length());
                    }
                }
                continue;
            }
            if(open>=0 && window==null)windowsExtra++;
            if(window!=null && open<0)windowsMissing++;
            if(window!=null && open==window.start)exactStarts++;
            if(spin!=null && start>=0){
                if(start==spin.start)alignedSpins++;
                if(close==window.end)exactUsedEnds++;
                if(end==spin.end)exactSpinEnds++;
                var expected=spin.hits.Where(h=>h.type==thorn.Whiplash.Knockback && h.champion.HasValue)
                    .Select(h=>Tuple.Create(h.start,Seat(h.champion.Value))).ToList();
                expectedPulses+=expected.Count;exactPulses+=expected.Intersect(pushes).Count();
                extra+=pushes.Except(expected).Count();barbMatches+=expected.Intersect(barbs).Count();
                guardsTriggered+=guards;
            }
            rows.Add(new{c.release,retailOpen=window==null?-1:window.start,open,retailClose=window==null?-1:window.end,close,
                retailSpin=spin==null?-1:spin.start,start,end,guards,springReleases,hits=pushes.Select(p=>new{tick=p.Item1,seat=p.Item2}).ToArray()});
        }
        File.WriteAllText(output,json.Serialize(new{accepted,originalReleaseTicks,alignedSpins,exactStarts,windowsMissing,windowsExtra,exactUsedEnds,exactSpinEnds,
            expectedPulses,exactPulses,barbMatches,extra,guardsTriggered,coupledHits,coupledExtra,coupledDifferences,
            coupledEndpointCount=endpointErrors.Count,meanEndpointError=endpointErrors.Average(),maxEndpointError=endpointErrors.Max(),
            rows,scope="Clutch releases aligned. The first run uses original recast onset. coupledHits and coupledExtra use aligned recast presses and private displacement. The final run restores original preceding champion contact positions before each step to isolate targeting. Poses, movement input, orb positions and guard starts come from the recording. The dummy-only opening is outside this room. Hit counts compare champion impacts on spins the private room can open."}));
        Console.WriteLine("Whiplash: {0} windows on retail tick, {1} missing and {2} extra; {3}/{4} original-onset releases, {5} aligned. {6} exact spin ends, {7} used-window ends. Champion pulses {8}/{9}, {10} extra, {11} matched Barbs, {12} counter shields.",exactStarts,windowsMissing,windowsExtra,originalReleaseTicks,accepted,alignedSpins,exactSpinEnds,exactUsedEnds,exactPulses,expectedPulses,extra,barbMatches,guardsTriggered);
        if(alignedSpins!=14 || windowsExtra!=0 || windowsMissing!=1 || exactPulses!=expectedPulses || extra!=0 || barbMatches!=expectedPulses || guardsTriggered<2)
            throw new InvalidDataException("Whiplash retail comparison diverged");
    }
}
