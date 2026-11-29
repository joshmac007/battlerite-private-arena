using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayEntangle {
    public sealed class Pose {public float x,y,Health,unhittable;public float? Shield;}
    public sealed class Enemy {public int[] actor;public int champion;public Pose[] track;}
    public sealed class Toxic {public int onset,release,hit;public float[] direction;public Pose caster;}
    public sealed class Walk {public int tick;public double fraction;}
    public sealed class Root {
        public int[] target;public int end;public int? clarityRelease;public float[] clarityCenter,clarityOrigin;
        public Dictionary<string,object[]> reason;public Pose[] casterVitals,targetVitals;
    }
    public sealed class Cast {
        public int onset,release,hit;public int[] clock,rites;public float[] origin,direction;
        public Pose caster;public Pose[] casterTrack;public Enemy[] enemies;public Root root;public Toxic toxic;public Walk[] movement;public ReplayToxic.OrbPose[] orb;public Dictionary<string,object[]> shotRemoval;
    }
    public sealed class Recording {public string map,recording;public Cast[] cases;}
    static void Place(TeamArenaWorld room,int seat,Vector2 point){room.Movement.AdvanceFlight(seat,point,point,1);}
    static int Seat(int champ){return champ==(int)ArenaChampion.Lucie?0:2;}
    static object Baseline(TeamArenaWorld room,GameObjectId[] ids,StockThornRules rules){
        int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        for(int i=0;i<3;i++)room.Advance(tick++);
        Action<InputFlags> press=flags=>room.Submit(1,tick,new NativeTrainingInput{Actor=ids[1],Ack=room.Match.LastTick,
            Pressed=flags,Direction=new Vector2(1,0)});
        Place(room,1,new Vector2(-4,1));Place(room,2,new Vector2(-1,1));Place(room,0,new Vector2(7,7));
        room.Vitals.Hit(1,tick,60,false,-1);
        int shots=0,release=-1,hit=-1,end=-1,reason=0;
        room.BoltCreated+=s=>{if(s.Type==rules.Roots.Effect){shots++;release=room.Match.LastTick;}};
        room.AshkaStatus+=(src,dst,type,ability,duration,point)=>{if(type==rules.Roots.Debuff && dst==2)hit=room.Match.LastTick;};
        room.RootStatusEnded+=(target,type,why)=>{end=room.Match.LastTick;reason=why;};
        press(InputFlags.Ability5);room.Advance(tick++);press(InputFlags.Interrupt);room.Advance(tick++);
        if(room.Thorn[1].Winding || room.Thorn[1].RootReady!=0 || shots!=0)throw new InvalidDataException("Canceled Entangle spent cooldown");
        double source=room.Vitals.HealthForPeer(1),victim=room.Vitals.HealthForPeer(2);
        press(InputFlags.Ability5);
        for(int i=0;i<115;i++){
            if(hit>=0 && tick==hit+8)press(InputFlags.Ability5);
            room.Advance(tick++);
        }
        double heal=room.Vitals.HealthForPeer(1)-source,loss=victim-room.Vitals.HealthForPeer(2);
        if(shots!=1 || hit<0 || end-hit!=65 || reason!=-1711836732 || room.Thorn[1].RootReady-release!=300 ||
           Math.Abs(heal-16)>.02 || Math.Abs(loss-8)>.02)throw new InvalidDataException("Unmodified Entangle duration, cooldown, healing or damage");
        return new{shots,release,hit,end,heal,loss,cooldownTicks=room.Thorn[1].RootReady-release,cancelBeforeRelease=true};
    }
    static object SpreadCase(string game,string map,StockThornRules rules,StockBakkoRules bakko,bool equipped,bool bothInRange){
        var picks=new[]{ArenaChampion.Bakko,ArenaChampion.Thorn,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko};
        var ids=Enumerable.Range(200,6).Select(i=>new GameObjectId((uint)i,1)).ToArray();
        var posts=new[]{new Vector2(-1,4),new Vector2(-4,1),new Vector2(-1,1),new Vector2(1,2),
            new Vector2(-1,bothInRange?-3f:-3.1f),new Vector2(1,-1)};
        var loadout=picks.Select((p,i)=>i==1 && equipped?new[]{StockThornRules.CreepingRoots}:new int[0]).ToArray();
        var room=new TeamArenaWorld(new[]{1,2,1,2,1,2},ids,posts,Path.Combine(game,@"Battlerite\Maps"),map,new Vector2(),
            bakko,bakko.MaxHealth,bakko.SpellRadius,0,picks,rules,loadout);
        int tick=0;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        for(int peer=0;peer<posts.Length;peer++)Place(room,peer,posts[peer]);
        room.Advance(tick++);
        room.Vitals.Hit(1,tick,70,false,-1);
        int shots=0,fullHit=0;
        var hits=new Dictionary<int,int>();
        var ended=new Dictionary<int,int>();
        room.BoltCreated+=shot=>{
            if(shot.Type!=rules.LesserRoots.Effect)return;
            if(shot.Source!=1 || shot.FiredFrom!=2 || shot.Speed!=17)throw new InvalidDataException("Lesser projectile source or speed");
            shots++;
        };
        room.AshkaStatus+=(source,target,type,ability,duration,point)=>{
            if(type==rules.Roots.Debuff && target==2)fullHit++;
            if(type==rules.LesserRoots.Debuff){
                if(source!=1 || duration!=1.65 || room.EntangleShield(target)!=20)throw new InvalidDataException("Lesser root source, duration or shield");
                hits.Add(target,room.Match.LastTick);
            }
        };
        room.RootStatusEnded+=(target,type,reason)=>{if(type==rules.LesserRoots.Debuff)ended.Add(target,reason);};
        room.Submit(1,tick,new NativeTrainingInput{Actor=ids[1],Ack=room.Match.LastTick,Pressed=InputFlags.Ability5,Direction=new Vector2(1,0)});
        for(int i=0;i<45 && fullHit==0;i++)room.Advance(tick++);
        if(fullHit!=1)throw new InvalidDataException("Missing primary root for spread case");
        room.Vitals.Hit(2,tick,20,true,1);
        var before=posts.Select((p,i)=>room.Vitals.HealthForPeer(i)).ToArray();
        for(int i=0;i<80;i++){
            // Break the root at the range boundary before it has pulsed. A lesser root cannot start a new spread.
            if(hits.ContainsKey(4) && !ended.ContainsKey(4))room.Vitals.Hit(4,tick,20,true,1);
            room.Advance(tick++);
        }
        int expected=equipped?(bothInRange?2:1):0;
        if(shots!=expected || hits.Count!=expected || ended.Count!=expected ||
           equipped && (!ended.ContainsKey(0) || ended[0]!=-1711836732) ||
           equipped && bothInRange && (!ended.ContainsKey(4) || ended[4]!=-194620140))
            throw new InvalidDataException("Unexpected spread recipients or removal reasons: "+shots+"/"+string.Join(",",hits.Keys));
        double heal=room.Vitals.HealthForPeer(1)-before[1];
        if(Math.Abs(heal-(equipped?12:0))>.01)throw new InvalidDataException("Lesser root healing "+heal);
        foreach(var target in hits.Keys)
            if(before[target]-room.Vitals.HealthForPeer(target)!=6 || room.EntangleShield(target)!=0)throw new InvalidDataException("Lesser root damage or remaining shield");
        return new{equipped,bothInRange,shots,hitTicks=hits.Select(h=>new{seat=h.Key,tick=h.Value}).ToArray(),heal};
    }
    internal static void Run(string game,string original,string output){
        var json=new JavaScriptSerializer{MaxJsonLength=16000000};
        var recordings=json.Deserialize<Recording[]>(File.ReadAllText(original));
        var thorn=StockThornRules.Load(game);var bakko=StockBakkoRules.Load(game);
        var potion=TeamArenaWorld.PotionRules.Load(game);var electric=TeamArenaWorld.ElectricRules.Load(game);
        var picks=new[]{ArenaChampion.Lucie,ArenaChampion.Thorn,ArenaChampion.Freya,ArenaChampion.Bakko};
        var ids=Enumerable.Range(200,4).Select(i=>new GameObjectId((uint)i,1)).ToArray();
        var rows=new List<object>();int releases=0,hits=0,matchedTimes=0,cleanses=0,expiries=0,breaks=0,orbHits=0,walls=0,misses=0;
        int verifiedPulses=0,walkSamples=0;double maxWallError=0,walkError=0;
        foreach(var rec in recordings)foreach(var c in rec.cases){
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{new Vector2(-7,2),new Vector2(7,0),new Vector2(-7,-2),new Vector2(12,5)},
                Path.Combine(game,@"Battlerite\Maps"),rec.map,new Vector2(),bakko,bakko.MaxHealth,bakko.SpellRadius,0,picks,thorn,
                new[]{new[]{TeamArenaWorld.Potency,TeamArenaWorld.WeakeningToxic},c.rites.Where(id=>TeamArenaWorld.SupportsRite(ArenaChampion.Thorn,id)).ToArray(),new int[0],new int[0]},
                electricRules:electric,potionRules:potion);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            if(c.orb.Any(o=>o!=null))while(room.Orb==null)room.Advance(tick++);
            int now=c.onset-1,release=-1,impact=-1,rootTarget=-1,end=-1,reason=0,clarity=-1;
            bool wall=false;double? wallError=null,orbHealth=null;double distance=0;int toxin=-1;int? contact=null;string stoppedOn=null;
            int expected=c.root==null?-1:Seat(c.enemies.Single(e=>e.actor.SequenceEqual(c.root.target)).champion);
            var pulses=new List<int>();var healAmounts=new List<double>();
            room.BoltCreated+=s=>{if(s.Type==thorn.Roots.Effect)release=now;};
            room.BoltRemoved+=(s,seconds)=>{
                if(s.Type!=thorn.Roots.Effect)return;
                distance=s.Travel;if(s.OrbTarget!=null)orbHealth=s.OrbTarget.Health;
                impact=now;contact=s.Target;wall=s.WallPoint.HasValue;
                stoppedOn=wall?"wall":s.OrbTarget!=null?"orb":s.ImageTarget!=null?"image":contact.HasValue?"champion":"range";
                if(wall && c.shotRemoval.ContainsKey("262886846")){
                    var v=(System.Collections.IList)c.shotRemoval["262886846"][1];
                    wallError=(s.WallPoint.Value-new Vector2(Convert.ToSingle(v[0]),Convert.ToSingle(v[1]))).Length();
                }
            };
            room.AshkaStatus+=(s,t,type,ability,duration,point)=>{if(type==thorn.Roots.Debuff)rootTarget=t;if(type==potion.Toxic.Debuff && t==1)toxin=now;};
            room.RootStatusEnded+=(t,type,r)=>{end=now;reason=r;};
            room.ClarityDispelled+=(f,type,t,owner)=>{if(type==thorn.Roots.Debuff)clarity=now;};
            var direction=ReplayBlaze.Vec(c.direction).Normalized;
            Place(room,1,new Vector2(c.caster.x,c.caster.y));
            room.Vitals.Hit(1,tick,80,false,-1);
            double clockOffset=tick/30.0-c.clock[0]/1000.0;
            for(int n=0;n<c.clock.Length;n++,now++){
                int trackIndex=Math.Max(0,Math.Min(c.casterTrack.Length-1,now-c.release+1));
                var caster=c.casterTrack[trackIndex];Place(room,1,new Vector2(caster.x,caster.y));
                if(room.Orb!=null && impact<0){
                    var orb=c.orb[Math.Max(0,Math.Min(c.orb.Length-1,now-c.release))];
                    room.Orb.Health=orb==null?0:orb.health??bakko.RuneHealth;
                    room.Orb.Position=orb==null || orb.position==null?new Vector2():ReplayBlaze.Vec(orb.position);
                }
                foreach(var e in c.enemies){
                    var p=e.track[Math.Max(0,Math.Min(e.track.Length-1,now-c.release+1))];
                    Place(room,Seat(e.champion),p!=null && p.Health>0 && p.unhittable==0?new Vector2(p.x,p.y):new Vector2(35,0));
                }
                if(now==c.onset)room.Submit(1,tick,new NativeTrainingInput{Actor=ids[1],Ack=room.Match.LastTick,Pressed=InputFlags.Ability5,Direction=direction});
                if(c.toxic!=null && c.root==null){
                    if(now==c.toxic.onset)room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Pressed=InputFlags.Ability1,Direction=ReplayBlaze.Vec(c.toxic.direction).Normalized});
                    if(now==c.toxic.release)Place(room,0,new Vector2(c.toxic.caster.x,c.toxic.caster.y));
                }
                if(c.root!=null && c.root.clarityRelease.HasValue){
                    if(now==c.root.clarityRelease.Value-2){
                        var aim=ReplayBlaze.Vec(c.root.clarityCenter)-ReplayBlaze.Vec(c.root.clarityOrigin);
                        room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Pressed=InputFlags.Ability4,
                            Direction=aim.Normalized,AimLength=aim.Length(),HasAimLength=true});
                    }
                    if(now==c.root.clarityRelease.Value)Place(room,0,ReplayBlaze.Vec(c.root.clarityOrigin));
                }
                if(c.root!=null && now==c.root.end && c.root.reason.ContainsKey("-194620140"))
                    room.Vitals.Hit(expected,tick,24,true,1);
                double before=room.Vitals.HealthForPeer(1);
                double clock=clockOffset+c.clock[n]/1000.0;
                var walk=c.movement.SingleOrDefault(w=>w.tick==now);
                if(walk!=null){walkSamples++;walkError+=Math.Abs(walk.fraction-room.Thorn[1].MovementFractionAt(clock));}
                room.Advance(tick++,clock);
                double gain=room.Vitals.HealthForPeer(1)-before;
                if(gain>.001){pulses.Add(now);healAmounts.Add(gain);}
            }
            if(release==c.release)releases++;
            if(c.root!=null && rootTarget==expected && contact==expected){
                hits++;if(impact==c.hit)matchedTimes++;
                if(c.root.clarityRelease.HasValue && end==c.root.end && clarity==end)cleanses++;
                if(c.root.reason.ContainsKey("-194620140") && end==c.root.end && reason==-194620140)breaks++;
                if(c.root.reason.ContainsKey("-1711836732") && end==c.root.end && reason==-1711836732)expiries++;
                // This clean retail encounter has no simultaneous changes to the caster's health.
                if(c.release==18602){
                    for(int i=1;i<c.root.casterVitals.Length;i++){
                        double delta=c.root.casterVitals[i].Health-c.root.casterVitals[i-1].Health;
                        int at=pulses.IndexOf(c.hit+i-1);
                        if(delta>0 && at>=0 && Math.Abs(healAmounts[at]-delta)<.02)verifiedPulses++;
                    }
                }
            }else if(c.root==null){
                if(c.shotRemoval.ContainsKey("262886846") && wallError.HasValue && Math.Abs(impact-c.hit)<=1){walls++;maxWallError=Math.Max(maxWallError,wallError.Value);}
                if(c.shotRemoval.ContainsKey("-1913042087") && stoppedOn=="range" && Math.Abs(impact-c.hit)<=1)misses++;
                if(c.shotRemoval.ContainsKey("-613507725") && stoppedOn=="orb" && impact==c.hit && c.toxic!=null && toxin==c.toxic.hit
                    && orbHealth.HasValue && Math.Abs(orbHealth.Value-c.orb.Last().health.Value)<.02)orbHits++;
            }
            rows.Add(new{c.release,privateRelease=release,c.hit,privateImpact=impact,expected,rootTarget,stoppedOn,distance,orbHealth,toxin,wallError,retailEnd=c.root==null?-1:c.root.end,end,reason,clarity,pulses,healAmounts});
        }
        var baseRoom=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{new Vector2(-7,2),new Vector2(7,0),new Vector2(-7,-2),new Vector2(12,5)},
            Path.Combine(game,@"Battlerite\Maps"),recordings[0].map,new Vector2(),bakko,bakko.MaxHealth,bakko.SpellRadius,0,picks,thorn,
            electricRules:electric,potionRules:potion);
        var baseline=Baseline(baseRoom,ids,thorn);
        var spread=new[]{SpreadCase(game,recordings[0].map,thorn,bakko,true,true),SpreadCase(game,recordings[0].map,thorn,bakko,true,false),
            SpreadCase(game,recordings[0].map,thorn,bakko,false,true)};
        double meanWalkError=walkError/walkSamples;
        File.WriteAllText(output,json.Serialize(new{casts=rows.Count,releases,hits,matchedTimes,cleanses,expiries,breaks,walls,maxWallError,misses,orbHits,verifiedPulses,walkSamples,meanWalkError,baseline,spread,rows,
            scope="Uses recorded cast clocks, champion poses and moving orb positions. Lucie uses Q in the two retail cleanse encounters and Toxic Bolt in the orb encounter. Shield-break cases supply a breaking hit at its retail tick. Healing comparison uses a cast with four isolated health increases. Creeping Roots cases use controlled six-seat positions and inferred target selection. No original spread observed in the six indexed Thorn recordings."}));
        Console.WriteLine("Entangle: {0} releases, {1} root targets ({2} exact impact ticks), {3} cleanses, {4} natural expiries, {5} supplied shield breaks, {6} wall contacts, {7} range misses, {8} matched heal pulses, {9} orb contacts.",releases,hits,matchedTimes,cleanses,expiries,breaks,walls,misses,verifiedPulses,orbHits);
        if(releases!=29 || hits!=16 || matchedTimes!=16 || cleanses!=2 || expiries!=7 || breaks!=7 || walls!=2 || maxWallError>.05 || misses!=10 || verifiedPulses!=4 || orbHits!=1 || walkSamples<800 || meanWalkError>.13)
            throw new InvalidDataException("Entangle retail comparison diverged");
    }
}
