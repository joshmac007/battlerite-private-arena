using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayTrickOrb {
    public sealed class Step {public double millis;public float[] orb,blocker;}
    public sealed class Card {public int type,end;public int[] target;}
    public sealed class Vitals {public double Health,MaxRecoveryHealth,Energy;}
    public sealed class Contact {public int tick;public int[] cards;public Card[] otherCardTargets;public Vitals ownerBefore,ownerAfter;public double healthBefore,healthAfter;public double? blockerHealthAfter;}
    public sealed class Pose {public float[] origin,heading;}
    public sealed class Volley {public Pose bodyPose;public int launch,orbEnd,casterTeam;public int? blockerType,blockerTeam;public Vitals ownerAtLaunch,blockerAtLaunch;public bool basePair;public float[] origin,heading;public int[] target;public Card[] cards;public Contact[] contacts;public Step[] path;}
    public sealed class Source {public string map;public Volley[] cases;}
    static Vector2 Point(float[] xy){return new Vector2(xy[0],xy[1]);}
    static void SetVitals(TeamArenaWorld room,int seat,int tick,Vitals initial){
        room.Vitals.PeriodicHit(seat,tick,room.Vitals.MaxHealthForPeer(seat)-initial.MaxRecoveryHealth,-1,true);
        room.Vitals.PeriodicHit(seat,tick,initial.MaxRecoveryHealth-initial.Health,-1);
        room.Vitals.GainEnergy(seat,(int)initial.Energy);
        if(Math.Abs(room.Vitals.HealthForPeer(seat)-initial.Health)>.05 ||
           Math.Abs(room.Vitals.RecoveryForPeer(seat)-initial.MaxRecoveryHealth)>.05)
            throw new InvalidDataException("Could not recreate original health");
    }
    public static void Run(string game,string input,string output){
        var json=new JavaScriptSerializer();
        var data=json.Deserialize<Source>(File.ReadAllText(input));
        var rules=TeamArenaWorld.MirrorRules.Load(game);var bakko=StockBakkoRules.Load(game);
        var sirius=TeamArenaWorld.SunriseRules.Load(game);
        var sword=TeamArenaWorld.SwordRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var results=new List<object>();int compared=0,matched=0,exactTicks=0,exactDamage=0,exactBreaks=0,blockerContacts=0;
        int resourceChecks=0,resourceMatches=0;
        foreach(var c in data.cases){
            var dir=Point(c.heading).Normalized;
            var body=Point(c.origin)-dir*(float)rules.Cards.Offset;
            bool prestige=c.cards.Any(p=>p.type==rules.Prestige.Left || p.type==rules.Prestige.Right);
            bool stacked=c.cards.Any(p=>p.type==rules.Cards.ImageLeft || p.type==rules.Cards.ImageRight);
            bool ally=c.blockerTeam==c.casterTeam;
            if(c.blockerType.HasValue && c.blockerType!=(int)ArenaChampion.Sirius && c.blockerType!=(int)ArenaChampion.Raigon)throw new InvalidDataException("Unexpected blocker type");
            var room=new TeamArenaWorld(ally?new[]{1,1,2,2}:new[]{1,2,1,2},ids,new[]{body,new Vector2(18,4),new Vector2(18,-4),new Vector2(-18,6)},
                Path.Combine(game,@"Battlerite\Maps"),data.map,new Vector2(),bakko,240,.55,0,
                new[]{ArenaChampion.Zander,(ArenaChampion)(c.blockerType??(int)ArenaChampion.Sirius),ArenaChampion.Bakko,ArenaChampion.Bakko},mirrorRules:rules,sunriseRules:sirius,swordRules:sword,
                equippedRites:new[]{stacked?new[]{TeamArenaWorld.StackedDeckRite}:null,null,null,null});
            int tick=0;while(room.Orb==null && tick<3000)room.Advance(tick++);
            var orb=room.Orb;if(orb==null)throw new InvalidDataException("Map orb missing");
            Vector2 inputDir=dir;float cursorRange=5;
            Action<InputFlags> press=key=>{
                if(!room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=inputDir,
                    HasAimLength=true,AimLength=cursorRange,Pressed=key}))throw new InvalidDataException("Input refused");
            };
            if(!c.basePair){
                if(prestige){
                    room.Vitals.GainEnergy(0,rules.Prestige.Cost);
                    var from=body-dir*3;room.Movement.AdvanceFlight(0,from,from,1);
                    cursorRange=3;press(InputFlags.Ability7);
                }else press(InputFlags.Ability3);
                for(int i=0;i<35;i++)room.Advance(tick++);
                var m=room.Mirrors[0];
                if(prestige?!m.Prestige.Alive:!m.HasImage)throw new InvalidDataException("Image missing "+c.launch);
                var emitter=prestige?m.Prestige.Position:m.ImagePosition;
                if((emitter-body).Length()>.025)throw new InvalidDataException("Image placement "+c.launch);
                var cursor=body+dir*2;
                var real=cursor+new Vector2(-dir.Y,dir.X)*12;
                if(c.bodyPose!=null){
                    var axis=Point(c.bodyPose.heading).Normalized;
                    real=Point(c.bodyPose.origin)-axis*(float)rules.Cards.Offset;
                    var delta=body-real;float det=axis.X*dir.Y-axis.Y*dir.X;
                    if(Math.Abs(det)<.00001)throw new InvalidDataException("Parallel cast rays");
                    float distance=(delta.X*dir.Y-delta.Y*dir.X)/det;
                    if(distance<=0)throw new InvalidDataException("Aim behind caster");
                    cursor=real+axis*distance;
                }
                room.Movement.AdvanceFlight(0,real,real,1);
                inputDir=(cursor-real).Normalized;cursorRange=(cursor-real).Length();
            }
            if(c.path[0].blocker!=null){
                var start=Point(c.path[0].blocker);room.Movement.AdvanceFlight(1,start,start,1);
            }
            orb.Position=Point(c.path[0].orb);orb.Health=c.contacts[0].healthBefore;
            int release=-1,destruction=-1;
            var hits=new Dictionary<int,int>();var allyHits=new Dictionary<int,int>();var hp=new Dictionary<int,double>();
            room.BoltCreated+=card=>release=room.Match.LastTick;
            room.BoltRemoved+=(card,flight)=>{
                int when=c.launch+room.Match.LastTick-release;
                if(card.OrbTarget==orb)hits.Add(card.Type,when);
                if(card.Target==1)allyHits.Add(card.Type,when);
            };
            room.OrbDestroyed+=(item,card)=>{if(item==orb)destruction=c.launch+room.Match.LastTick-release;};
            SetVitals(room,0,tick,c.ownerAtLaunch);
            if(c.blockerAtLaunch!=null)SetVitals(room,1,tick,c.blockerAtLaunch);
            double health=room.Vitals.HealthForPeer(0);
            var resources=new List<object>();
            press(InputFlags.Ability1);
            for(int age=0;age<20 && release<0;age++)room.Advance(tick++);
            if(release<0)throw new InvalidDataException("Missing launch "+c.launch);
            for(int age=1;age<=c.path.Length+1;age++){
                var frame=c.path[Math.Min(age,c.path.Length-1)];
                if(room.Orb==orb)orb.Position=Point(frame.orb);
                if(frame.blocker!=null){
                    var pos=Point(frame.blocker);room.Movement.AdvanceFlight(1,pos,pos,1);
                }
                double extra=Math.Max(0,age-c.path.Length+1)/30.0;
                double beforeHealth=room.Vitals.HealthForPeer(0),beforeEnergy=room.Vitals.EnergyForPeer(0);
                room.Advance(tick++,release/30.0+frame.millis/1000.0+extra);
                hp[c.launch+age]=orb.Health;
                var contact=Array.Find(c.contacts,h=>h.tick==c.launch+age);
                if(contact!=null){
                    bool separateVolley=contact.otherCardTargets.Any(other=>!c.cards.Any(own=>own.type==other.type && own.end==other.end));
                    double heal=room.Vitals.HealthForPeer(0)-beforeHealth,energy=room.Vitals.EnergyForPeer(0)-beforeEnergy;
                    double retailHeal=contact.ownerAfter.Health-contact.ownerBefore.Health,retailEnergy=contact.ownerAfter.Energy-contact.ownerBefore.Energy;
                    if(!separateVolley){
                        resourceChecks++;
                        if(Math.Abs(heal-retailHeal)<.05 && Math.Abs(energy-retailEnergy)<.01 && (c.bodyPose==null || contact.blockerHealthAfter.HasValue && Math.Abs(room.Vitals.HealthForPeer(1)-contact.blockerHealthAfter.Value)<.05))resourceMatches++;
                    }
                    resources.Add(new{contact.tick,separateVolley,heal,retailHeal,energy,retailEnergy,blockerHealth=c.bodyPose!=null?(double?)room.Vitals.HealthForPeer(1):null});
                }
            }
            var expected=c.cards.Where(p=>p.target!=null && p.target.SequenceEqual(c.target)).ToDictionary(p=>p.type,p=>p.end);
            bool targets=expected.Keys.OrderBy(k=>k).SequenceEqual(hits.Keys.OrderBy(k=>k));
            bool timing=targets && expected.All(p=>p.Value==hits[p.Key]);
            bool damage=c.contacts.All(h=>hp[h.tick]==h.healthAfter);
            bool blockerTiming=c.cards.Where(p=>p.target!=null && !p.target.SequenceEqual(c.target))
                .All(p=>allyHits.ContainsKey(p.type) && allyHits[p.type]==p.end);
            if(blockerTiming)blockerContacts+=allyHits.Count;
            bool lethal=c.contacts.Any(h=>h.healthAfter<=0);
            if(lethal && destruction==c.orbEnd)exactBreaks++;
            double healed=room.Vitals.HealthForPeer(0)-health;
            compared++;if(targets)matched++;if(timing)exactTicks++;if(damage)exactDamage++;
            results.Add(new{c.launch,emitter=c.basePair?"Zander":prestige?"The Prestige":"Mirror Image",expected=c.cards.Select(p=>new{p.type,orbTick=expected.ContainsKey(p.type)?(int?)p.end:null}),
                observed=hits.Select(p=>new{type=p.Key,tick=p.Value}),targets,timing,damage,blockerTiming,
                blockerHits=allyHits.Select(p=>new{type=p.Key,tick=p.Value}),originalBreak=lethal?(int?)c.orbEnd:null,
                privateBreak=destruction<0?(int?)null:destruction,healed,ownerResources=resources,health=c.contacts.Select(h=>new{h.tick,retail=h.healthAfter,observed=hp[h.tick]})});
        }
        int expectedBreaks=data.cases.Count(c=>c.contacts.Any(h=>h.healthAfter<=0));
        int expectedBlockers=data.cases.Sum(c=>c.cards.Count(p=>p.target!=null && !p.target.SequenceEqual(c.target)));
        int originalCardHits=data.cases.Sum(c=>c.contacts.Sum(h=>h.cards.Length));
        File.WriteAllText(output,json.Serialize(new{gameplayVersion=410,compared,originalCardHits,matched,exactTicks,exactDamage,exactBreaks,blockerContacts,resourceChecks,resourceMatches,results,
            scope="Normal M1 input from the body or a live Mirror Image or Prestige copy. Each case uses original launch health, recovery ceiling and energy, emitter pose, orb and intervening champion positions, and snapshot clock. Simultaneous body and Prestige hits use a shared aim point reconstructed from both headings. Isolated copy cases place the body out of range."}));
        Console.WriteLine("Trick Shot orb: {0}/{1} card selections, {2} exact timing, {3} exact health.",matched,compared,exactTicks,exactDamage);
        if(compared<31 || matched!=compared || exactTicks!=compared || exactDamage!=compared ||
           exactBreaks!=expectedBreaks || blockerContacts!=expectedBlockers || resourceMatches!=resourceChecks || resourceChecks!=data.cases.Sum(c=>c.contacts.Length))
            throw new InvalidDataException("Orb contact regression. See "+output);
    }
}
