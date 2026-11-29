using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayMace {
    public sealed class Pose {public float x,y;public Vector2 XY {get{return new Vector2(x,y);}}}
    public sealed class Vitals {public double? Health;}
    public sealed class Status {public int type,start,end;public double duration;public Vitals beforeRemoval,afterRemoval;}
    public sealed class Shot {
        public int start,end,windup;public int? targetType;public int[] owner;public double[] elapsed;
        public float[] aim;public Pose ownerAtRelease;public Pose[] travel;
        public int?[] millis;public int[] rites;public Status[] effects,markedBefore,pins;
    }
    public sealed class Recording {public string map,recording;public Shot[] shots;}
    public sealed class Evidence {public int version;public Recording[] recordings;}
    internal static void Run(string game,string original,string output){
        var codec=new JavaScriptSerializer{MaxJsonLength=16000000};
        var evidence=codec.Deserialize<Evidence>(File.ReadAllText(original));
        var electric=TeamArenaWorld.ElectricRules.Load(game);var bakko=StockBakkoRules.Load(game);
        var objects=StockBakkoRules.ReadObjects(game,Path.Combine(game,@"Battlerite\Gameplay.go.bin"));
        var ids=Enumerable.Range(0,4).Select(i=>new GameObjectId((uint)(200+i*2),1)).ToArray();
        var picks=new[]{ArenaChampion.Freya,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko};
        var spawn=new[]{new Vector2(-2,1),new Vector2(2,1),new Vector2(-5,1),new Vector2(6,-2)};
        var rows=new List<object>();int hits=0,statusMatches=0,pinMatches=0,timed=0,launches=0,impactTicks=0,unexpectedPins=0,damageBreaks=0;
        foreach(var rec in evidence.recordings)foreach(var s in rec.shots){
            if(s.millis.Any(t=>!t.HasValue)){rows.Add(new{rec.recording,s.start,unavailable="missing original clock"});continue;}
            var targetType=s.targetType??(int)ArenaChampion.Bakko;
            Func<string,float> radius=key=>float.Parse(StockBakkoRules.Find(objects,targetType,"States",key),CultureInfo.InvariantCulture);
            var loadout=(s.rites??new int[0]).Where(id=>id==TeamArenaWorld.Thunderbolt).ToArray();
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,spawn,Path.Combine(game,@"Battlerite\Maps"),rec.map,new Vector2(),
                bakko,240,radius("SpellCollisionRadius"),0,picks,equippedRites:new[]{loadout,new int[0],new int[0],new int[0]},electricRules:electric);
            room.Movement.SetArenaRadii(new[]{electric.MapRadius,radius("MapCollisionRadius"),.5f,.5f});
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            Action<int,Vector2> place=(seat,p)=>room.Movement.AdvanceFlight(seat,p,p,1);
            var aim=new Vector2(s.aim[0],s.aim[1]).Normalized;
            Action<InputFlags> press=key=>{
                if(!room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Pressed=key,Direction=aim}))
                    throw new InvalidDataException("Mace input refused");
            };
            if(s.markedBefore.Length>0){
                press(InputFlags.Ability4);
                for(int n=0;n<8 && !room.Electric[0].Active;n++)room.Advance(tick++);
                if(!room.Combat[1].Combat.MeleeDenied(0))throw new InvalidDataException("Setup counter failed to mark target");
                for(int n=0;n<32;n++)room.Advance(tick++);
            }
            place(0,s.ownerAtRelease.XY);place(2,new Vector2(45,48));place(3,new Vector2(49,48));
            place(1,s.travel.Length==0?new Vector2(40,42):s.travel[0].XY);
            int onset=s.start-s.windup,now=onset,launch=-1,contact=-1,pin=-1,peer=-1;
            var effects=new List<int>();double? pinSeconds=null;double? damage=null;
            int? pinBroken=null,actionTick=null;
            var observedPin=s.pins.SingleOrDefault();
            double? breakDamage=observedPin!=null && observedPin.beforeRemoval!=null && observedPin.afterRemoval!=null?
                observedPin.beforeRemoval.Health-observedPin.afterRemoval.Health:null;
            room.LeapStatusEnded+=(type,target)=>{if(target==1 && type==electric.Mace.WallIncap)pinBroken=now;};
            room.Combat[1].Combat.Report+=(slot,stage,amount)=>{if(stage==StockBakkoCombat.Stage.Windup && !actionTick.HasValue)actionTick=now;};
            room.Vitals.HealthLost+=(target,t,lost)=>{if(target==1 && !damage.HasValue)damage=lost;};
            room.BoltCreated+=b=>{if(b.Type==electric.Mace.Cast.Object)launch=now;};
            room.BoltRemoved+=(b,sec)=>{if(b.Type==electric.Mace.Cast.Object){contact=now;peer=b.Target??-1;}};
            room.AshkaStatus+=(owner,target,type,ability,seconds,pos)=>{
                if(target==1 && ability==electric.Mace.Cast.Ability){
                    if(type==electric.Mace.WallIncap){pin=now;pinSeconds=seconds;}else effects.Add(type);
                }
            };
            double offset=(tick-1)/30.0-s.millis[0].Value/1000.0;
            press(InputFlags.Ability2);
            int last=observedPin==null?s.end+18:Math.Max(s.end+18,observedPin.end+2);
            for(;now<=last;now++){
                if(contact<0 && s.travel.Length>0)place(1,s.travel[Math.Max(0,Math.Min(now-s.start,s.travel.Length-1))].XY);
                int index=now-onset+1;
                double ms=index<s.millis.Length?s.millis[index].Value:s.millis.Last().Value+(index-s.millis.Length+1)*1000.0/30;
                if(pin>=0 && breakDamage>0 && (now==observedPin.end-1 || now==observedPin.end+1))
                    room.Submit(1,tick,new NativeTrainingInput{Actor=ids[1],Ack=room.Match.LastTick,Pressed=InputFlags.Ability1,Direction=aim});
                room.Advance(tick,offset+ms/1000);
                if(pin>=0 && breakDamage>0 && now==observedPin.end)room.Vitals.Hit(1,tick,breakDamage.Value,true,0);
                tick++;
            }
            if(launch<0 || contact<0)throw new InvalidDataException("No complete private shot for "+s.start);
            launches++;if(launch==s.start)timed++;
            if(s.travel.Length>0 && peer==1){hits++;if(contact==s.end)impactTicks++;}
            if(s.travel.Length>0 && peer==1 && effects.OrderBy(x=>x).SequenceEqual(s.effects.Select(e=>e.type).OrderBy(x=>x)))statusMatches++;
            if(s.pins.Any(p=>p.start==pin))pinMatches++;
            if(pin>=0 && s.pins.Length==0)unexpectedPins++;
            if(breakDamage>0 && pinBroken==observedPin.end && actionTick==observedPin.end+1)damageBreaks++;
            rows.Add(new{rec.recording,s.start,s.end,launch,contact,peer,effects,originalEffects=s.effects.Select(e=>e.type),
                pin,pinSeconds,damage,loadout,originalPin=s.pins.Select(e=>e.start),originalPinSeconds=s.pins.Select(e=>e.duration),
                suppliedHealthLoss=breakDamage,pinBroken,actionTick,targetType=s.targetType});
        }
        var report=new{originalVersion=evidence.version,privateVersion=410,launches,timed,hits,impactTicks,statusMatches,pinMatches,unexpectedPins,damageBreaks,rows,scope="Cast inputs use original world clocks, aim, and shooter position. The observed victim follows recorded positions through impact, then private physics. Thunderbolt is equipped when observed. Health loss on a recorded incapacitation removal is supplied. Attack input is sent the tick before and after that loss. Other actors, damage modifiers and shields are omitted. Empty tracks check projectile travel only."};
        File.WriteAllText(output,codec.Serialize(report));
        Console.WriteLine("Storm Mace: {0} launches, {1} on the original tick; {2} hits, {3} matching status sets, {4} matched wall pins.",launches,timed,hits,statusMatches,pinMatches);
        if(evidence.version==410 && (launches<36 || timed<30 || statusMatches<22 || impactTicks<16 || pinMatches!=1 || unexpectedPins>0 || damageBreaks!=1))
            throw new InvalidDataException("Storm Mace encounters regressed");
        if(evidence.version==409 && (statusMatches<25 || damageBreaks<5))
            throw new InvalidDataException("Thunderbolt encounters regressed");
    }
}
