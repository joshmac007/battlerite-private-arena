using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayRiposte {
    public sealed class State {
        public float x,y,aimX,aimY;
        public double Health;
        public double? unhitable;
        public Vector2 Position { get { return new Vector2(x,y); } }
    }
    public sealed class Enemy { public int[] id; public int kind; public State after,before; public bool bulwark,electricShield; public double[] returnedStuns; }
    public sealed class Hit { public int[] target; public int tick; public double duration; }
    public sealed class Pulse { public int tick; public State caster; public Enemy[] enemies; }
    public sealed class Knockback { public int tick; public int[] owner; }
    public sealed class Spin { public int start,end; public Pulse[] pulses; public Hit[] hits; public Knockback[] electricShieldKnockbacks; }
    public sealed class Cast { public Spin spin; }
    public sealed class Recording { public string recording,map; public int version; public Cast[] cases; }
    public sealed class Evidence { public Recording[] recordings; }
    public sealed class Result {
        public string recording;
        public int spin,tick,actor,generation,champion;
        public double distance,priorTargetDistance,radius,privateDamage,originalHealthLoss;
        public bool originalStun,privateStun,wall,bulwark;
        public double[] originalReturnedStuns,privateReturnedStuns;
        public int? electricShieldKnockbackTick;
        public double? unhitable;
    }
    internal static void Run(string game,string original,string output){
        var codec=new JavaScriptSerializer();
        var records=codec.Deserialize<Evidence>(File.ReadAllText(original)).recordings;
        var bakko=StockBakkoRules.Load(game);
        var sword=TeamArenaWorld.SwordRules.Load(game);
        var electric=TeamArenaWorld.ElectricRules.Load(game);
        var definitions=StockBakkoRules.ReadObjects(game,Path.Combine(game,@"Battlerite\Gameplay.go.bin"));
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var spawn=new[]{new Vector2(0,0),new Vector2(10,3),new Vector2(-12,-5),new Vector2(14,6)};
        var rows=new List<Result>();
        int casts=0;
        foreach(var record in records)foreach(var cast in record.cases){
            var spin=cast.spin;
            if(spin==null)continue;
            casts++;
            foreach(var actor in spin.pulses.SelectMany(p=>p.enemies).GroupBy(e=>Tuple.Create(e.id[0],e.id[1]))){
                var first=actor.First();
                double radius=double.Parse(StockBakkoRules.Find(definitions,first.kind,"States","SpellCollisionRadius"),CultureInfo.InvariantCulture);
                var shieldOwner=spin.pulses.SelectMany(p=>p.enemies).FirstOrDefault(e=>e.electricShield);
                int freya=shieldOwner==null?-1:shieldOwner.id.SequenceEqual(first.id)?1:3;
                var champions=new[]{ArenaChampion.Raigon,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko};
                if(freya>=0)champions[freya]=ArenaChampion.Freya;
                var room=new TeamArenaWorld(new[]{1,2,1,2},ids,spawn,Path.Combine(game,@"Battlerite\Maps"),record.map,new Vector2(),
                    bakko,240,radius,0,champions,swordRules:sword,electricRules:electric,equippedRites:new[]{new[]{TeamArenaWorld.RiposteRite},null,null,null});
                int tick=0;
                while(room.Match.Phase!=ArenaMatchPhase.Fighting && tick<3000)room.Advance(tick++);
                Action<Enemy> raiseGuard=e=>{
                    var aim=new Vector2(e.after.aimX,e.after.aimY);
                    if(!room.Submit(1,tick,new NativeTrainingInput{Actor=ids[1],Ack=room.Match.LastTick,Direction=aim,CursorDirection=aim,Pressed=InputFlags.Ability4}))
                        throw new InvalidDataException("Bulwark input refused.");
                };
                if(first.bulwark && spin.pulses[0].enemies.Contains(first)){
                    raiseGuard(first);
                    for(int i=0;i<12 && !room.Defense[1].Guarding;i++)room.Advance(tick++);
                    if(!room.Defense[1].Guarding)throw new InvalidDataException("Missing Bulwark.");
                }
                Action pressQ=()=>{
                    var aim=new Vector2(1,0);
                    if(!room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=aim,CursorDirection=aim,Pressed=InputFlags.Ability4}))
                        throw new InvalidDataException("Raigon Q refused.");
                };
                pressQ();
                for(int i=0;i<10 && !room.Swords[0].Parry.Active;i++)room.Advance(tick++);
                if(!room.Combat[3].Combat.MeleeDenied(0))throw new InvalidDataException("Parry did not block fixture contact.");
                Action<InputFlags> electricInput=key=>{
                    if(!room.Submit(freya,tick,new NativeTrainingInput{Actor=ids[freya],Ack=room.Match.LastTick,Pressed=key,Direction=new Vector2(1,0)}))
                        throw new InvalidDataException("Freya input refused.");
                };
                if(freya>=0 && spin.pulses[0].enemies.Any(e=>e.electricShield)){
                    electricInput(InputFlags.Ability4);
                    for(int i=0;i<10 && !room.Electric[freya].Active;i++)room.Advance(tick++);
                }
                pressQ();
                for(int i=0;i<10 && room.Swords[0].Parry.SpinStart<0;i++)room.Advance(tick++);
                int start=room.Swords[0].Parry.SpinStart;
                if(start<0)throw new InvalidDataException("Recast did not release.");
                var stuns=new Dictionary<int,double>();
                var returns=new List<StockBakkoDefense.Status>();
                if(room.Defense[1]!=null)room.Defense[1].SpawnStatus+=s=>{if(s.Target==0 && s.Type==bakko.StunObject)returns.Add(s);};
                room.AshkaStatus+=(seat,target,type,ability,duration,pos)=>{
                    if(target==1 && ability==sword.Parry.Riposte.Ability && type==sword.Parry.Stun)stuns.Add(room.Match.LastTick,duration);
                };
                int ended=-1;
                room.RipostePhase+=(seat,type,on,duration)=>{if(type==sword.Parry.Riposte.Object && !on)ended=room.Match.LastTick;};
                foreach(var pulse in spin.pulses){
                    int due=start+pulse.tick-spin.start;
                    var enemy=pulse.enemies.SingleOrDefault(e=>e.id.SequenceEqual(first.id));
                    var guard=pulse.enemies.SingleOrDefault(e=>e.electricShield);
                    if(guard!=null && !room.Electric[freya].Active)electricInput(InputFlags.Ability4);
                    if(guard==null && freya>=0 && room.Electric[freya].Active)electricInput(InputFlags.Interrupt);
                    if(enemy!=null && enemy.bulwark && !room.Defense[1].Guarding)raiseGuard(enemy);
                    while(tick<due)room.Advance(tick++);
                    if(enemy==null){room.Advance(tick++);continue;}
                    if(guard!=null){
                        if(!room.Electric[freya].Active)throw new InvalidDataException("Missing original Electric Shield.");
                        room.Combat.Move(freya,new StockBakkoCombat.Point(guard.before.x,guard.before.y));
                        room.Movement.AdvanceFlight(freya,guard.after.Position,guard.after.Position,1);
                    }
                    if(!enemy.bulwark && room.Defense[1]!=null && room.Defense[1].Guarding)room.Defense[1].Cancel(tick);
                    var center=pulse.caster.Position;var target=enemy.after.Position;
                    room.Combat.Move(1,new StockBakkoCombat.Point(enemy.before.x,enemy.before.y));
                    room.Movement.AdvanceFlight(0,center,center,1);
                    room.Movement.AdvanceFlight(1,target,target,1);
                    var offset=target-center;
                    bool wall=offset.Length()>.001 && room.Movement.WallDistance(center,offset.Normalized,offset.Length())<=offset.Length()-radius;
                    double hp=room.Vitals.HealthForPeer(1);
                    room.Advance(tick++);
                    var expected=spin.hits.SingleOrDefault(h=>h.tick==pulse.tick && h.target.SequenceEqual(first.id));
                    double seconds;
                    bool stunned=stuns.TryGetValue(due,out seconds);
                    if(expected!=null && stunned && Math.Abs(expected.duration-seconds)>.001)throw new InvalidDataException("Riposte stun duration diverged.");
                    rows.Add(new Result{recording=record.recording,spin=spin.start,tick=pulse.tick,actor=first.id[0],generation=first.id[1],champion=first.kind,
                        distance=offset.Length(),radius=radius,wall=wall,unhitable=enemy.after.unhitable,originalStun=expected!=null,privateStun=stunned,
                        priorTargetDistance=(enemy.before.Position-center).Length(),bulwark=enemy.bulwark,originalReturnedStuns=enemy.returnedStuns,
                        privateReturnedStuns=returns.Where(s=>s.Tick==due).Select(s=>s.DurationSeconds).ToArray(),
                        electricShieldKnockbackTick=spin.electricShieldKnockbacks.Where(k=>k.tick<=pulse.tick).Select(k=>(int?)k.tick).FirstOrDefault(),
                        privateDamage=hp-room.Vitals.HealthForPeer(1),originalHealthLoss=enemy.before.Health-enemy.after.Health});
                }
                if(ended-start!=spin.end-spin.start)throw new InvalidDataException("Spin duration diverged at "+spin.start);
            }
        }
        var eligible=rows.Where(r=>r.unhitable==0).ToArray();
        int matches=eligible.Count(r=>r.privateStun==r.originalStun);
        var blocks=rows.Where(r=>r.originalReturnedStuns.Length!=0 || r.privateReturnedStuns.Length!=0).ToArray();
        int blockMatches=blocks.Count(r=>r.originalReturnedStuns.SequenceEqual(r.privateReturnedStuns));
        var differences=eligible.Where(r=>r.originalStun!=r.privateStun).OrderBy(r=>r.recording).ThenBy(r=>r.tick).ThenBy(r=>r.actor).ToArray();
        int actualHits=eligible.Count(r=>r.privateStun && r.originalStun);
        if(casts==0 || eligible.Length==0)throw new InvalidDataException("No observed eligible Riposte targets.");
        File.WriteAllText(output,codec.Serialize(new{originalVersions=records.Where(r=>r.cases.Any(c=>c.spin!=null)).Select(r=>r.version).Distinct(),
            privateVersion=410,casts,bodySamples=rows.Count,publiclyHittable=eligible.Length,matches,actualHits,originalHits=eligible.Count(r=>r.originalStun),
            bulwarkStunResults=blocks.Length,bulwarkMatches=blockMatches,firstDivergence=differences.FirstOrDefault(),
            scope="Recreate both target poses per pulse using the recorded champion radius on the recorded map. Supply a block to open Q. Reproduce observed Bulwarks with Bakko and Electric Shield with Freya, including the adjacent target of the same spin. Other defenses, simultaneous abilities and damage modifiers are omitted. Unhittable and unknown states are reported separately.",rows}));
        Console.WriteLine("Riposte: {0} casts, {1}/{2} publicly hittable target results, {3} total samples.",casts,matches,eligible.Length,rows.Count);
        if(blocks.Length==0 || blockMatches!=blocks.Length)throw new InvalidDataException("Bulwark stun mismatch. See the pulse report.");
        if(differences.Length!=0)
            throw new InvalidDataException("New Riposte target discrepancy. See the pulse report.");
    }
}
