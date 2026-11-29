using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayHeavenly {
    public sealed class Step {public int tick,ms;public float x,y;}
    public sealed class State {public double Health,unhitable;}
    public sealed class Target {public int kind;public float[] position;public State before,after;public bool snared;}
    public sealed class Cast {public int release,land,end,charges;public float[] start,direction,requested;public Step[] route;public Target[] enemies;public int[] rites;}
    public sealed class Recording {public string map,recording;public Cast[] cases;}
    public sealed class Evidence {public Recording[] recordings;}
    static Vector2 XY(float[] v){return new Vector2(v[0],v[1]);}
    internal static void Run(string game,string original,string output){
        var json=new JavaScriptSerializer();
        var recordings=json.Deserialize<Evidence>(File.ReadAllText(original)).recordings;
        var bakko=StockBakkoRules.Load(game);var sword=TeamArenaWorld.SwordRules.Load(game);
        var sirius=TeamArenaWorld.SunriseRules.Load(game);var mirror=TeamArenaWorld.MirrorRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var rows=new List<object>();int targets=0,matched=0,landed=0,recovered=0,matchedDamage=0,matchedCharge=0;
        foreach(var rec in recordings)foreach(var c in rec.cases){
            var champs=new[]{ArenaChampion.Raigon,ArenaChampion.Bakko,ArenaChampion.Sirius,ArenaChampion.Zander};
            var positions=new[]{XY(c.start),new Vector2(20,-8),new Vector2(20,8),new Vector2(-20,-8)};
            for(int j=0;j<c.enemies.Length;j++){
                champs[2+j]=(ArenaChampion)c.enemies[j].kind;
                if(c.enemies[j].before.unhitable==0)positions[2+j]=XY(c.enemies[j].position);
            }
            var room=new TeamArenaWorld(new[]{1,1,2,2},ids,positions,Path.Combine(game,@"Battlerite\Maps"),rec.map,new Vector2(),bakko,240,.55,0,champs,
                mirrorRules:mirror,sunriseRules:sirius,swordRules:sword,equippedRites:new[]{c.rites.Where(id=>id==TeamArenaWorld.OverflowingPower || id==TeamArenaWorld.RoyalDescent).ToArray(),null,null,null});
            int t=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting && t<3000)room.Advance(t++);
            if(room.Match.Phase!=ArenaMatchPhase.Fighting)throw new InvalidDataException("Room did not enter combat");
            for(int j=0;j<positions.Length;j++)room.Movement.AdvanceFlight(j,positions[j],positions[j],1);
            var strike=room.Leaps[0];var h=room.Swords[0].Heavenly;var snares=new HashSet<int>();
            room.AshkaStatus+=(source,seat,kind,ability,duration,pos)=>{if(kind==sword.Heavenly.Snare)snares.Add(seat);};
            var initialHp=c.enemies.Select((e,j)=>room.Vitals.HealthForPeer(j+2)).ToArray();
            var input=new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Pressed=InputFlags.Ability3,
                Direction=XY(c.direction),HasAimLength=true,AimLength=(XY(c.requested)-positions[0]).Length()};
            if(!room.Submit(0,t,input))throw new InvalidDataException("Space input refused");
            for(int i=0;i<60 && !strike.Flying;i++)room.Advance(t++);
            if(!strike.Flying)throw new InvalidDataException("Missing private flight at "+c.release);
            int release=strike.Release,unlock=-1;double maxError=0;int? firstPositionDifference=null;
            double releaseSeconds=release/30.0;
            foreach(var step in c.route.Where(s=>s.tick>c.release)){
                room.Advance(t,releaseSeconds+step.ms/1000.0);
                if(!h.Recovering && !strike.Flying && unlock<0)unlock=t;
                if(step.tick<=c.land){
                    double error=(room.Movement.OriginForPeer(0)-new Vector2(step.x,step.y)).Length();
                    maxError=Math.Max(maxError,error);
                    if(error>.05 && !firstPositionDifference.HasValue)firstPositionDifference=step.tick;
                }
                t++;
            }
            var hits=new List<object>();
            for(int j=0;j<c.enemies.Length;j++){
                var target=c.enemies[j];bool snared=snares.Contains(j+2);
                double retail=target.before.Health-target.after.Health,actual=initialHp[j]-room.Vitals.HealthForPeer(j+2);
                if(snared==target.snared)matched++;
                if(Math.Abs(retail-actual)<.06)matchedDamage++;
                targets++;hits.Add(new{target.kind,retailSnare=target.snared,privateSnare=snared,retailHealthLoss=retail,privateHealthLoss=actual});
            }
            if(strike.Land-release==c.land-c.release)landed++;
            if(unlock-release==c.end-c.release)recovered++;
            if(h.Charges==c.charges)matchedCharge++;
            rows.Add(new{rec.recording,c.release,retailLand=c.land-c.release,privateLand=strike.Land-release,retailRecovery=c.end-c.release,
                privateRecovery=unlock<0?(int?)null:unlock-release,maxPositionError=maxError,firstPositionDifference,retailCharge=c.charges,privateCharge=h.Charges,hits});
        }
        var report=new{gameplayVersion=410,casts=rows.Count,landed,recovered,targets,matched,matchedDamage,matchedCharge,rows,
            scope="Release-aligned casts on retail world timestamps with Royal Descent and Overflowing Power, using the recorded launch direction and target distance. Enemy positions are held at their pre-impact samples. Other rites, additional actors, simultaneous casts, original health caps and damage modifiers are omitted."};
        File.WriteAllText(output,json.Serialize(report));
        Console.WriteLine("Heavenly Strike: {0}/{1} landings, {2} recovery ends, {3}/{4} target decisions, {5} health deltas, {6} charge grants matched.",landed,rows.Count,recovered,matched,targets,matchedDamage,matchedCharge);
        if(rows.Count<36 || landed!=rows.Count || recovered!=rows.Count || matched<71 || matchedDamage<66 || matchedCharge<32)
            throw new InvalidDataException("Heavenly Strike retail comparison regressed");
    }
}
