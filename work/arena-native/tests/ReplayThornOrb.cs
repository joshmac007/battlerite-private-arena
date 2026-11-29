using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayThornOrb
{
    public sealed class Pose {public float x,y,aimX,aimY;public double Health,Energy;}
    public sealed class Orb {public double? health;public float[] position;}
    public sealed class Step {public int tick,millis;public float[] position;}
    public sealed class Enemy {public int champion;public int[] actor;public float x,y;}
    public sealed class Motion {public double duration,blend;public int end,controlEnd;public Step[] track;public float[] endpoint;}
    public sealed class Cast {public string recording,map;public int tick,phase;public int[] owner;public bool orbHit,gripped;public Pose before,after;public Orb orbBefore,orbAfter;public Motion movement;public Enemy[] enemies;}
    public sealed class Evidence {public Cast[] cases;}
    static Vector2 Position(float[] v){return v==null?new Vector2():new Vector2(v[0],v[1]);}

    internal static void Run(string game,string original,string toxicFile,string output){
        var json=new JavaScriptSerializer();
        var evidence=json.Deserialize<Evidence>(File.ReadAllText(original));
        var poisons=json.Deserialize<ReplayToxic.Evidence>(File.ReadAllText(toxicFile));
        var bakko=StockBakkoRules.Load(game);var thorn=StockThornRules.Load(game);var potion=TeamArenaWorld.PotionRules.Load(game);
        var freya=TeamArenaWorld.ElectricRules.Load(game);
        var ids=Enumerable.Range(0,4).Select(i=>new GameObjectId((uint)(200+i),1)).ToArray();
        var starts=new[]{new Vector2(-5,2),new Vector2(-8,2),new Vector2(7,4),new Vector2(8,4)};
        var results=new List<object>();int targets=0,orbHits=0,damage=0,pulls=0,resources=0;
        double maxPositionError=0;
        foreach(var c in evidence.cases){
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,starts,Path.Combine(game,@"Battlerite\Maps"),c.map,new Vector2(),
                bakko,bakko.MaxHealth,bakko.SpellRadius,0,new[]{ArenaChampion.Thorn,ArenaChampion.Lucie,ArenaChampion.Bakko,ArenaChampion.Freya},
                thorn,new[]{new int[0],new[]{TeamArenaWorld.WeakeningToxic},new int[0],new int[0]},potionRules:potion,electricRules:freya);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            while(tick<=room.Match.PhaseStartTick+600)room.Advance(tick++);
            var orb=room.Orb;
            if(orb==null)throw new InvalidDataException("Missing map orb");
            var rec=poisons.recordings.Single(r=>r.recording==c.recording);
            bool weakened=rec.shots.Any(s=>s.target!=null && s.target.SequenceEqual(c.owner) && s.rites.Contains(TeamArenaWorld.WeakeningToxic)
                && s.effects.Any(e=>e.applied<=c.tick && c.tick<e.end));
            Action<int,Vector2> primary=(seat,dir)=>room.Submit(seat,tick,new NativeTrainingInput{Actor=ids[seat],Ack=room.Match.LastTick,
                Direction=dir,Pressed=InputFlags.Ability1});
            if(weakened){
                primary(1,new Vector2(1,0));
                for(int i=0;i<25;i++)room.Advance(tick++);
            }
            var far=new Vector2(10,4);room.Movement.AdvanceFlight(1,far,far,1);
            StockThornCombat.Release released=null;
            room.ThornReleased+=(seat,r)=>released=r;
            for(int phase=0;phase<c.phase;phase++){
                primary(0,new Vector2(0,1));
                for(int i=0;i<22;i++)room.Advance(tick++);
            }
            var pos=new Vector2(c.after.x,c.after.y);room.Movement.AdvanceFlight(0,pos,pos,1);
            room.Movement.AdvanceFlight(3,far,far,1);
            foreach(var e in c.enemies){
                int seat=e.champion==(int)ArenaChampion.Freya?3:1;
                var center=new Vector2(e.x,e.y);room.Movement.AdvanceFlight(seat,center,center,1);
            }
            orb.Position=Position(c.orbBefore==null?null:c.orbBefore.position);
            orb.Health=c.orbBefore==null?0:c.orbBefore.health??bakko.RuneHealth;
            var aim=new Vector2(c.after.aimX,c.after.aimY);
            if(aim.LengthSquared()<.01f)throw new InvalidDataException("Missing recorded aim");
            // Leave a healing deficit to reveal incorrect healing or energy on orb-only hits.
            room.Vitals.PeriodicHit(0,tick,15,-1);
            released=null;primary(0,aim.Normalized);
            double hp=0,energy=0;
            for(int age=0;age<25 && released==null;age++){
                hp=room.Vitals.HealthForPeer(0);energy=room.Vitals.EnergyForPeer(0);room.Advance(tick++);
            }
            if(released==null || released.Phase!=c.phase)throw new InvalidDataException("Primary chain failed at "+c.tick);
            if(released.HitOrb==c.orbHit)targets++;
            double healthError=0;
            if(c.orbHit && released.HitOrb){
                orbHits++;
                healthError=Math.Abs(orb.Health-c.orbAfter.health.Value);
                if(healthError<.101)damage++;
                if(Math.Abs(room.Vitals.HealthForPeer(0)-hp-(c.after.Health-c.before.Health))<.101 &&
                   room.Vitals.EnergyForPeer(0)-energy==c.after.Energy-c.before.Energy)resources++;
            }
            double healChange=room.Vitals.HealthForPeer(0)-hp,energyChange=room.Vitals.EnergyForPeer(0)-energy;
            var path=new List<object>();
            if(c.movement!=null){
                var m=c.movement;double start=(tick-1)/30.0;
                foreach(var s in m.track){
                    if(s.millis!=0)room.Advance(tick++,start+s.millis/1000.0);
                    double diff=(orb.Position-Position(s.position)).Length();
                    maxPositionError=Math.Max(maxPositionError,diff);
                    path.Add(new{s.tick,x=orb.Position.X,y=orb.Position.Y,error=diff});
                    if((orb.PushSeconds>0)!=(s.tick<m.end))throw new InvalidDataException("Orb pull recovery at "+s.tick);
                }
                if(released.GrippedOrb && Math.Abs(orb.GripBlend.Value-m.blend)<.005 && (orb.PushEnd-Position(m.endpoint)).Length()<.025)pulls++;
            }
            results.Add(new{c.tick,c.phase,expectedOrb=c.orbHit,actualOrb=released.HitOrb,released.GrippedOrb,weakened,healthError,
                championsHit=released.Targets,healChange,energyChange,path});
        }
        File.WriteAllText(output,json.Serialize(new{version=410,casts=results.Count,targets,orbHits,damage,resources,pulls,maxPositionError,results,
            scope="Normal Thorn primary inputs with recorded owner aim, enemy release positions, pre-hit orb states and world clocks. Earlier chain swings are cast away from the orb. An opposing Lucie applies the recorded Weakening Toxic. Other casts and movement during the windup are omitted."}));
        Console.WriteLine("Thorn orb: {0}/{1} target selections, {2} orb hits, {3} health, {4} resource deltas, {5} grip, max error {6:F3}.",
            targets,results.Count,orbHits,damage,resources,pulls,maxPositionError);
        if(targets!=results.Count || targets<55 || orbHits!=7 || damage!=7 || resources!=7 || pulls!=1 || maxPositionError>.025)
            throw new InvalidDataException("Thorn's primary orb encounters diverged");
    }
}
