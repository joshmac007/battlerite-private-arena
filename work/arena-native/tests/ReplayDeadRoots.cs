using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayDeadRoots {
    public sealed class Sample {public int tick,ms;public float x,y;public double Energy;public Vector2 Position{get{return new Vector2(x,y);}}}
    public sealed class Evade {public int tick,ability;public float dx,dy;}
    public sealed class Enemy {public int[] actor;public int champion;public Sample[] samples;public Evade[] evasions;}
    public sealed class Effect {public int type,start,end;public Change[] changes;public double duration;}
    public sealed class Change {public int tick;public double duration;}
    public sealed class Impact {public string type;public int tick;public int[] target;}
    public sealed class TrailPoint {public int tick;public float[] position;}
    public sealed class Block {public int type,onset,start,end,shooter;public float[] direction;}
    public sealed class Orb {public int[] actor;public float[] position;public double? health;}
    public sealed class Cast {public string map;public int start,end,onset,areaEnd;public float[] origin,destination;
        public int[] rites;public Sample[] samples;public Enemy[] enemies;public Effect[] effects;public Impact[] impacts;public TrailPoint[] areaPositions;public Block[] blocks;public Orb[] orb;}
    internal static void Run(string game,string original,string output){
        var json=new JavaScriptSerializer{MaxJsonLength=8000000};var bakko=StockBakkoRules.Load(game);var thorn=StockThornRules.Load(game);
        var potion=TeamArenaWorld.PotionRules.Load(game);var electric=TeamArenaWorld.ElectricRules.Load(game);
        var picks=new[]{ArenaChampion.Thorn,ArenaChampion.Freya,ArenaChampion.Bakko,ArenaChampion.Lucie};
        var ids=Enumerable.Range(201,4).Select(i=>new GameObjectId((uint)i,1)).ToArray();var rows=new List<object>();
        int releases=0,ends=0,trails=0,rises=0,hits=0,extras=0,misses=0,orbHits=0,orbExtra=0,orbMissing=0,blockTicks=0;
        bool posesMatch=true;
        foreach(var c in json.Deserialize<Cast[]>(File.ReadAllText(original))){
            var from=new Vector2(c.origin[0],c.origin[1]);var goal=new Vector2(c.destination[0],c.destination[1]);var heading=(goal-from).Normalized;
            var starts=new[]{from,new Vector2(14,0),new Vector2(0,14),new Vector2(-14,0)};
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,starts,Path.Combine(game,@"Battlerite\Maps"),c.map,new Vector2(),
                bakko,240,bakko.SpellRadius,0,picks,thorn,new[]{c.rites.Where(i=>TeamArenaWorld.SupportsRite(ArenaChampion.Thorn,i)).ToArray(),new int[0],new int[0],new int[0]},
                potionRules:potion,electricRules:electric);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            if(c.orb.Any(o=>o!=null))while(room.Orb==null && tick<3000)room.Advance(tick++);
            room.Vitals.GainEnergy(0,100);int now=0,began=-1,stopped=-1,areaEnd=-1,emerged=-1;
            var contacts=new HashSet<string>();var expected=new HashSet<string>();var tips=new Dictionary<int,Vector2>();
            var blocked=new Dictionary<int,int>();var seenOrb=new HashSet<string>();var wantOrb=new HashSet<string>();
            TeamArenaWorld.DeadTrail activeTrail=null;
            room.DeadTrailPosition+=(trail,create)=>{if(create){began=now;activeTrail=trail;}};
            room.LeapStatusEnded+=(type,seat)=>{if(type==thorn.Dead.Effect)stopped=now;};
            room.DeadTrailGone+=trail=>areaEnd=now;
            room.BurrowEnded+=(seat,reason)=>emerged=now;
            room.DeadImpact+=(trail,seat,asset,pos)=>{
                if(asset==thorn.Dead.BlockAsset)return;
                string kind=asset==thorn.Dead.HitAsset?"travel":"pulse";
                if(seat<0)seenOrb.Add(now+"/"+kind);else contacts.Add(now+"/"+seat+"/"+kind);
            };
            room.BoltRemoved+=(shot,seconds)=>{if(shot.BlockedByTrail!=null)blocked[shot.Type]=now;};
            var lesser=c.effects.Single(e=>e.type==thorn.Burrow.Effect);
            var early=lesser.changes.FirstOrDefault(x=>Math.Abs(x.duration-lesser.duration)>.02);
            foreach(var h in c.impacts){
                var e=c.enemies.FirstOrDefault(a=>a.actor.SequenceEqual(h.target));
                if(e!=null && h.type!="projectile")expected.Add(h.tick+"/"+Array.IndexOf(picks,(ArenaChampion)e.champion)+"/"+h.type);
                else if(h.type!="projectile" && c.orb.Any(o=>o!=null && o.actor.SequenceEqual(h.target)))wantOrb.Add(h.tick+"/"+h.type);
            }
            double offset=tick/30.0-c.samples[0].ms*.001;
            foreach(var p in c.samples){
                now=p.tick;int i=now-c.samples[0].tick;int previous=Math.Max(0,i-1);
                var orb=c.orb[previous];
                if(room.Orb!=null){
                    room.Orb.Health=orb==null?0:orb.health??bakko.RuneHealth;
                    room.Orb.Position=orb==null || orb.position==null?new Vector2():new Vector2(orb.position[0],orb.position[1]);
                }
                foreach(var enemy in c.enemies){
                    int seat=Array.IndexOf(picks,(ArenaChampion)enemy.champion);
                    var pos=enemy.samples[previous].Position;room.Movement.AdvanceFlight(seat,pos,pos,1);
                    foreach(var ev in enemy.evasions.Where(a=>a.tick==now)){
                        var dir=new Vector2(ev.dx,ev.dy);
                        room.Submit(seat,tick,new NativeTrainingInput{Actor=ids[seat],Ack=room.Match.LastTick,
                            Pressed=ev.ability==717638893?InputFlags.Ability3:InputFlags.Ability5,
                            Direction=dir.LengthSquared()>.000001f?dir.Normalized:new Vector2(1,0),HasAimLength=true,AimLength=dir.Length()});
                    }
                }
                foreach(var shot in c.blocks.Where(b=>b.onset==now)){
                    int seat=Array.IndexOf(picks,(ArenaChampion)shot.shooter);
                    room.Submit(seat,tick,new NativeTrainingInput{Actor=ids[seat],Ack=room.Match.LastTick,
                        Pressed=seat==1?InputFlags.Ability2:InputFlags.Ability1,Direction=new Vector2(shot.direction[0],shot.direction[1]).Normalized});
                }
                if(now<=c.start || now>c.end){
                    var pos=now<=c.start?from:c.samples[previous].Position;room.Movement.AdvanceFlight(0,pos,pos,1);
                }
                if(now==c.onset || early!=null && now==early.tick)room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],
                    Ack=room.Match.LastTick,Pressed=now==c.onset?InputFlags.Ability7:InputFlags.Ability3,Direction=heading,HasAimLength=true,AimLength=8});
                room.Advance(tick++,offset+p.ms*.001);
                if(activeTrail!=null && areaEnd<0)tips[now]=activeTrail.Tip;
            }
            var errors=c.areaPositions.Where(p=>tips.ContainsKey(p.tick)).Select(p=>(tips[p.tick]-new Vector2(p.position[0],p.position[1])).Length()).ToArray();
            posesMatch &= errors.Length==c.areaPositions.Length && errors.Length>0 && errors.Max()<.05;
            if(began==c.start)releases++;if(stopped==c.end)ends++;if(areaEnd==c.areaEnd)trails++;if(emerged==lesser.end)rises++;
            hits+=contacts.Intersect(expected).Count();extras+=contacts.Except(expected).Count();misses+=expected.Except(contacts).Count();
            orbHits+=seenOrb.Intersect(wantOrb).Count();orbExtra+=seenOrb.Except(wantOrb).Count();orbMissing+=wantOrb.Except(seenOrb).Count();
            blockTicks+=c.blocks.Count(b=>blocked.ContainsKey(b.type) && blocked[b.type]==b.end);
            rows.Add(new{c.start,began,c.end,stopped,c.areaEnd,privateAreaEnd=areaEnd,expectedRise=lesser.end,emerged,
                tipSamples=errors.Length,maxTipError=errors.DefaultIfEmpty(999).Max(),matched=contacts.Intersect(expected).Count(),
                extra=contacts.Except(expected).ToArray(),missing=expected.Except(contacts).ToArray(),
                orbExtra=seenOrb.Except(wantOrb).ToArray(),orbMissing=wantOrb.Except(seenOrb).ToArray(),projectiles=blocked.Select(b=>new{type=b.Key,tick=b.Value}).ToArray()});
        }
        File.WriteAllText(output,json.Serialize(new{rows,releases,ends,trails,rises,hits,extras,misses,orbHits,orbExtra,orbMissing,blockTicks,
            scope="Uses retail origin, aim, clocks, pre-step enemy poses and center orb state. Inputs recreate Freya evasions and the two projectiles destroyed by the trail. Impact counts compare sourced target/tick pairs."}));
        Console.WriteLine("Dead Roots: {0} casts, {1} release ticks, {2} travel ends, {3} trail ends, {4} resurfacings; {5} champion contacts, {6} extra, {7} missing.",rows.Count,releases,ends,trails,rises,hits,extras,misses);
        if(rows.Count!=6 || releases!=6 || ends!=6 || trails!=6 || rises!=6 || !posesMatch ||
           hits!=39 || extras!=0 || misses!=0 || orbHits!=8 || orbExtra!=0 || orbMissing!=0 || blockTicks!=2)
            throw new InvalidDataException("Dead Roots diverged from an original encounter");
    }
}
