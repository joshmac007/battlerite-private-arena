using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayClutch {
    public sealed class Sample {public float x,y,Health,unhittable,Team;public float? impaired,moveX,moveY;}
    public sealed class Actor {public int[] entity;public int champion;public Sample[] samples;}
    public sealed class Hand {public int tick;public float[] xy;}
    public sealed class Pull {public int? champion;public int start;public float[] destination;public double duration;}
    public sealed class Root {public int? champion;public int start,end;}
    public sealed class FollowUp {public int type,start,end,onset;public SpinHit[] hits;}
    public sealed class SpinHit {public int type,start;public int? champion;public float[] endpoint;}
    public sealed class Guard {public int onset,start,end;}
    public sealed class Spring {public int onset,start,end;public float[] destination,direction;}
    public sealed class Cast {public ReplayToxic.OrbPose[] orbs;public Guard[] guards;public Spring[] springs;public FollowUp[] recasts;public Root[] roots;public int[] rites;public int onset,release,end;public int[] clock;public Actor[] actors;public Hand[] hand;public Pull[] pulls;}
    public sealed class Recording {public string map,recording;public Cast[] cases;}
    static int Seat(int champion){
        if(champion==(int)ArenaChampion.Thorn)return 1;
        if(champion==(int)ArenaChampion.Lucie)return 0;
        return champion==(int)ArenaChampion.Freya?2:3;
    }
    static Vector2 Position(Sample s){return new Vector2(s.x,s.y);}
    internal static void Run(string game,string original,string output){
        var json=new JavaScriptSerializer{MaxJsonLength=32000000};
        var records=json.Deserialize<Recording[]>(File.ReadAllText(original));
        var thorn=StockThornRules.Load(game);
        var bakko=StockBakkoRules.Load(game);
        var electric=TeamArenaWorld.ElectricRules.Load(game);
        var potion=TeamArenaWorld.PotionRules.Load(game);
        var ids=Enumerable.Range(200,4).Select(i=>new GameObjectId((uint)i,1)).ToArray();
        var picks=new[]{ArenaChampion.Lucie,ArenaChampion.Thorn,ArenaChampion.Freya,ArenaChampion.Bakko};
        var rows=new List<object>();
        int onsetReleases=0,onsetHits=0,onsetExact=0;
        var onsetRows=new List<object>();
        int releases=0,exact=0,contacts=0,unexpected=0,missing=0,exactEnds=0,matchedEnds=0,observedPoses=0,comparedPoses=0;
        int rootStarts=0,rootEnds=0,extraRoots=0,observedImpairedTicks=0,matchedImpairedTicks=0;
        double maxPath=0,maxEndpoint=0,maxDuration=0;
        foreach(var rec in records)foreach(var cast in rec.cases)foreach(bool alignRelease in new[]{false,true}){
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{new Vector2(-7,2),new Vector2(7,0),new Vector2(-7,-2),new Vector2(12,5)},
                Path.Combine(game,@"Battlerite\Maps"),rec.map,new Vector2(),bakko,bakko.MaxHealth,bakko.SpellRadius,0,picks,thorn,new[]{new int[0],cast.rites.Where(r=>r==StockThornRules.StranglingGrasp).ToArray(),new int[0],new int[0]},
                electricRules:electric,potionRules:potion);
            int tick=0;
            while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            var source=cast.actors.Single(a=>a.champion==(int)ArenaChampion.Thorn);
            var initial=ReplayBlaze.Vec(cast.hand[0].xy);
            var origin=Position(source.samples[cast.release-cast.onset+1]);
            var aim=initial-origin;
            var poses=new Dictionary<int,Vector2>();
            var hits=new Dictionary<int,int>();var endpoints=new Dictionary<int,Vector2>();var durations=new Dictionary<int,double>();
            int now=cast.onset-1,release=-1,end=-1;
            var rooted=new Dictionary<int,int>();var freed=new Dictionary<int,int>();
            room.RootStatusEnded+=(target,type,reason)=>{
                if(type==thorn.Clutch.Immobilize && reason==-1194366619)freed.Add(target,now);
            };
            room.ClutchPosition+=(hand,created)=>{if(created)release=now;poses[now]=hand.Position;};
            room.ClutchEnded+=hand=>end=now;
            room.AshkaStatus+=(s,t,type,ability,duration,point)=>{
                if(type==thorn.Clutch.Immobilize && ability==thorn.Clutch.Ability && duration==1.5)rooted.Add(t,now);
                if(ability==thorn.Clutch.Ability && type==thorn.Clutch.Knockback){hits.Add(t,now);endpoints[t]=point;durations[t]=duration;}
            };
            double clockOffset=tick/30.0-cast.clock[0]/1000.0;
            int press=cast.onset;
            if(alignRelease){
                // Align the release for the path/contact comparison. The first run grades the original onset separately.
                int releaseIndex=cast.release-cast.onset+1;
                for(int i=1;i<=releaseIndex;i++)
                    if((cast.clock[releaseIndex]-cast.clock[i-1])*.001*1.28>=thorn.Clutch.Cast)press=cast.onset+i-1;
            }
            for(int i=0;i<cast.clock.Length;i++,now++){
                foreach(var a in cast.actors){
                    var sample=a.samples[i];
                    var pos=sample!=null && sample.Health>0 && sample.unhittable==0?Position(sample):new Vector2(35,0);
                    if(a==source)pos=Position(sample);
                    int seat=Seat(a.champion);room.Movement.AdvanceFlight(seat,pos,pos,1);
                }
                if(now==press)room.Submit(1,tick,new NativeTrainingInput{Actor=ids[1],Ack=room.Match.LastTick,
                    Pressed=InputFlags.Ability4,Direction=aim.Normalized,HasAimLength=true,AimLength=aim.Length()});
                room.Advance(tick++,clockOffset+cast.clock[i]/1000.0);
                if(alignRelease)foreach(var root in cast.roots){
                    if(!root.champion.HasValue || now<root.start || now>=root.end)continue;
                    var sample=cast.actors.Single(a=>a.champion==root.champion.Value).samples[i];
                    if(!sample.impaired.HasValue)continue;
                    observedImpairedTicks++;
                    if((sample.impaired.Value!=0)==room.MovementImpaired(Seat(root.champion.Value),tick-1))matchedImpairedTicks++;
                }
            }
            var wanted=cast.pulls.Where(p=>p.champion.HasValue).ToList();
            if(!alignRelease){
                if(release==cast.release)onsetReleases++;
                onsetHits+=hits.Count;
                onsetExact+=wanted.Count(p=>hits.ContainsKey(Seat(p.champion.Value)) && hits[Seat(p.champion.Value)]==p.start);
                onsetRows.Add(new{cast.onset,cast.release,privateRelease=release});
                continue;
            }
            var wantedRoots=cast.roots.Where(r=>r.champion.HasValue).ToArray();
            extraRoots+=rooted.Count(h=>!wantedRoots.Any(r=>Seat(r.champion.Value)==h.Key));
            foreach(var r in wantedRoots){
                int seat=Seat(r.champion.Value),t;
                if(rooted.TryGetValue(seat,out t) && t==r.start)rootStarts++;
                if(freed.TryGetValue(seat,out t) && t==r.end)rootEnds++;
            }
            if(release==cast.release)releases++;
            if(end==cast.end)exactEnds++;
            if(Math.Abs(end-cast.end)<=1)matchedEnds++;
            double pathError=0;
            foreach(var p in cast.hand){
                observedPoses++;
                Vector2 pose;
                if(!poses.TryGetValue(p.tick,out pose)){
                    var previous=poses.Keys.Where(t=>t<=p.tick).OrderByDescending(t=>t).FirstOrDefault();
                    if(previous==0 || p.tick>=end)continue;
                    pose=poses[previous];
                }
                comparedPoses++;
                pathError=Math.Max(pathError,(pose-ReplayBlaze.Vec(p.xy)).Length());
            }
            unexpected+=hits.Count(t=>!wanted.Any(p=>Seat(p.champion.Value)==t.Key));
            foreach(var p in wanted){
                int at,seat=Seat(p.champion.Value);
                if(!hits.TryGetValue(seat,out at)){missing++;continue;}
                contacts++;if(at==p.start)exact++;
                maxEndpoint=Math.Max(maxEndpoint,(endpoints[seat]-ReplayBlaze.Vec(p.destination)).Length());
                maxDuration=Math.Max(maxDuration,Math.Abs(durations[seat]-p.duration));
            }
            maxPath=Math.Max(maxPath,pathError);
            rows.Add(new{cast.release,privateRelease=release,cast.end,privateEnd=end,pathError,roots=rooted.Select(h=>new{seat=h.Key,start=h.Value,end=freed.ContainsKey(h.Key)?freed[h.Key]:-1}).ToArray(),pulls=hits.Select(h=>new{seat=h.Key,tick=h.Value}).ToArray()});
        }
        File.WriteAllText(output,json.Serialize(new{casts=rows.Count,onsetReleases,onsetHits,onsetExact,onsetRows,alignedReleases=releases,contacts,exact,unexpected,missing,exactEnds,matchedEnds,
            maxPath,maxEndpoint,maxDuration,observedPoses,comparedPoses,rootStarts,rootEnds,extraRoots,observedImpairedTicks,matchedImpairedTicks,rows,scope="Both runs use normal Q input and recorded champion poses and clocks. onsetRows start at the original onset. rows align releases to isolate the hand trajectory and collisions. Cursor range and direction reconstructed from the original hand placement. Champion contacts only. Includes Strangling Grasp. Other rites, orb and dummy pulls excluded from this comparison."}));
        Console.WriteLine("Clutch: {0}/{1} original-onset release ticks, {2}/{3} exact original-onset impacts. After aligning releases: {4}/{3} exact contacts, {5} extra and {6} missing. Ends {7} exact and {8} within one tick. Path error {9:F3}, endpoints {10:F3}, duration {11:F3}.",onsetReleases,rows.Count,onsetExact,onsetHits,exact,unexpected,missing,exactEnds,matchedEnds,maxPath,maxEndpoint,maxDuration);
        Console.WriteLine("Strangling Grasp: {0} exact champion applications, {1} exact natural expiries, {2} extra targets.",rootStarts,rootEnds,extraRoots);
        if(observedImpairedTicks!=854 || matchedImpairedTicks!=observedImpairedTicks || rootStarts!=19 || rootEnds!=19 || extraRoots!=0 || onsetReleases<29 || onsetHits!=20 || onsetExact<18 || releases!=rows.Count || contacts!=20 || exact!=20 || missing!=0 || unexpected!=0 || exactEnds<30 || matchedEnds!=rows.Count ||
           comparedPoses<observedPoses-1 || maxPath>.1 || maxEndpoint>.035 || maxDuration>.011)
            throw new InvalidDataException("Clutch comparison diverged");
    }
}
