using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayMirror
{
    public sealed class Case{
        public string Map {get;set;}
        public float[] Start {get;set;}
        public float[] FirstAim {get;set;}
        public float[] FinalAim {get;set;}
        public int[] Millis {get;set;}
        public bool StackedDeck {get;set;}
        public CardInput[] Casts {get;set;}
    }
    public sealed class CardInput{
        public int Start {get;set;}
        public int? Interrupted {get;set;}
        public float[] Body {get;set;}
        public float[] Heading {get;set;}
        public float CursorRange {get;set;}
    }
    static Vector2 Point(float[] v){return new Vector2(v[0],v[1]);}
    public static void TrickShots(string game){
        var rules=TeamArenaWorld.MirrorRules.Load(game);
        var bakko=StockBakkoRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        foreach(bool ally in new[]{false,true})
        foreach(bool stacked in new[]{false,true}){
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,
                new[]{new Vector2(-3,0),new Vector2(ally?10:1,ally?5:0),new Vector2(ally?1:10,ally?0:5),new Vector2(12,5)},
                Path.Combine(game,@"Battlerite\Maps"),"0f4882342aed82c4aa7da471c1990591",new Vector2(),bakko,260,.6,0,
                new[]{ArenaChampion.Zander,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},
                equippedRites:new[]{stacked?new[]{TeamArenaWorld.StackedDeckRite}:new int[0],null,null,null},mirrorRules:rules);
            int tick=0,target=ally?2:1;
            while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            room.Vitals.Hit(0,tick,20,true,1);
            room.Vitals.Hit(target,tick,30,true,3);
            double ownerHealth=room.Vitals.HealthForPeer(0),targetHealth=room.Vitals.HealthForPeer(target);
            int energy=room.Vitals.EnergyForPeer(0);
            var events=new List<int>();
            int release=-1;
            room.BoltCreated+=card=>{events.Add(card.Type);release=room.Match.LastTick;};
            Action<InputFlags> input=button=>{
                if(!room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=new Vector2(1,0),
                    HasAimLength=true,AimLength=4,Pressed=button}))throw new InvalidDataException("Trick Shot test input refused");
            };
            input(InputFlags.Ability1);room.Advance(tick++);
            input(InputFlags.Interrupt);room.Advance(tick++);
            if(room.Mirrors[0].CardReady!=0 || events.Count!=0)throw new InvalidDataException("Interrupted M1 spent cooldown or released cards");
            int start=tick;
            input(InputFlags.Ability1);room.Advance(tick++);
            var cast=room.Mirrors[0];
            if(!cast.CardWinding || Math.Abs(cast.LastStepAt-cast.CardStartedAt-1.0/30)>.00001)
                throw new InvalidDataException("First M1 windup tick has the wrong elapsed time");
            while(tick<=start+20)room.Advance(tick++);
            if(release!=start+10 || !events.OrderBy(id=>id).SequenceEqual(new[]{rules.Cards.Left,rules.Cards.Right}.OrderBy(id=>id)))
                throw new InvalidDataException("Base M1 projectile set or release timing changed");
            if(room.Vitals.HealthForPeer(target)!=targetHealth+(ally?10:-12) || room.Vitals.HealthForPeer(0)!=ownerHealth+4 ||
                room.Vitals.EnergyForPeer(0)!=energy+6)throw new InvalidDataException("Base M1 hit, self-heal or energy changed");
            if(ally && Math.Abs(room.Vitals.Hit(target,tick,20,true,1)-17)>.001)throw new InvalidDataException("Hearts fortify did not reduce damage");
            // Both launch points can reach the target after Space.
            events.Clear();input(InputFlags.Ability3);room.Advance(tick++);
            int deadline=tick+40;
            while(!cast.HasImage && tick<deadline)room.Advance(tick++);
            if(!cast.HasImage)throw new InvalidDataException("Missing unmodified Mirror Image");
            var targetPoint=cast.ImagePosition+new Vector2(6.5f,0);
            room.Movement.AdvanceFlight(target,targetPoint,targetPoint,1);
            if(ally){
                room.Vitals.Heal(target,100);
                if(stacked)room.Vitals.PeriodicHit(target,tick,3/(1-rules.Cards.Fortify),1);
            }
            double beforeHealth=room.Vitals.HealthForPeer(0),beforeTarget=room.Vitals.HealthForPeer(target);
            int beforeEnergy=room.Vitals.EnergyForPeer(0);
            input(InputFlags.Ability1);room.Advance(tick++);
            for(int step=0;step<30;step++)room.Advance(tick++);
            var expected=stacked?new[]{rules.Cards.Left,rules.Cards.Right,rules.Cards.Extra,rules.Cards.ImageLeft,rules.Cards.ImageRight}
                                :new[]{rules.Cards.Left,rules.Cards.Right,rules.Cards.Single};
            if(!events.OrderBy(id=>id).SequenceEqual(expected.OrderBy(id=>id)))throw new InvalidDataException("Wrong image volley");
            int rewardCards=stacked?5:2;
            double delta=room.Vitals.HealthForPeer(target)-beforeTarget;
            int gained=room.Vitals.EnergyForPeer(0)-beforeEnergy;
            if(Math.Abs(delta-(ally?(stacked?3:0):-6*expected.Length))>.001 ||
               room.Vitals.HealthForPeer(0)-beforeHealth!=2*rewardCards || gained!=(ally?(stacked?1:0):3*rewardCards))
                throw new InvalidDataException("Image hit outcome: ally="+ally+" stacked="+stacked+" target="+delta+
                    " self="+(room.Vitals.HealthForPeer(0)-beforeHealth)+" energy="+gained);
        }
        Console.WriteLine("Trick Shot: both loadouts passed enemy and ally hits, self-heal, partial and full-health energy, Hearts, interrupt and release clock.");
    }
    public static void Run(string game,string file){
        var json=new JavaScriptSerializer();
        var r=TeamArenaWorld.MirrorRules.Load(game);var bakko=StockBakkoRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        foreach(var f in json.Deserialize<Case[]>(File.ReadAllText(file))){
            var p=Point(f.Start);
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{p,p+new Vector2(8,8),p+new Vector2(10,8),p+new Vector2(12,8)},
                Path.Combine(game,@"Battlerite\Maps"),f.Map,new Vector2(),bakko,260,.6,0,
                new[]{ArenaChampion.Zander,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},
                equippedRites:new[]{f.StackedDeck?new[]{TeamArenaWorld.StackedDeckRite}:new int[0],null,null,null},mirrorRules:r);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            int press=tick,zero=tick+3,spawn=-1,depart=-1,expiry=-1;
            var c=room.Mirrors[0];
            room.MirrorCreated+=(seat,type)=>{if(type==r.Image)spawn=room.Match.LastTick-zero;};
            room.MirrorRemoved+=(seat,type)=>{if(type==r.Image)expiry=room.Match.LastTick-zero;};
            var poses=new List<float[]>();
            var cards=new List<object>();CardInput current=null;
            room.BoltCreated+=card=>cards.Add(new{age=room.Match.LastTick-zero,type=card.Type,source=card.Source,
                origin=new[]{card.Origin.X,card.Origin.Y},heading=new[]{card.Heading.X,card.Heading.Y}});
            for(int age=-3;age<f.Millis.Length;age++,tick++){
                var aim=Point(age>0?f.FinalAim:f.FirstAim)-p;
                var input=new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=aim.Normalized,AimLength=aim.Length(),
                    HasAimLength=true,Pressed=tick==press?InputFlags.Ability3:0};
                if(f.Casts!=null){
                    var next=Array.Find(f.Casts,cast=>cast.Start==age);
                    if(next!=null){current=next;input.Pressed=InputFlags.Ability1;var body=Point(next.Body);room.Movement.AdvanceFlight(0,body,body,1);}
                    if(current!=null){input.Direction=Point(current.Heading).Normalized;input.AimLength=current.CursorRange;}
                    if(current!=null && current.Interrupted==age)input.Pressed=InputFlags.Interrupt;
                }
                if(!room.Submit(0,tick,input))throw new InvalidDataException("Zander Space input refused");
                room.Advance(tick,zero/30.0+(age<0?age/30.0:f.Millis[age]/1000.0));
                if(c.Departed && depart<0)depart=age;
                if(age>=0 && age<=60){var point=room.Movement.OriginForPeer(0);poses.Add(new[]{point.X,point.Y});}
            }
            if(spawn<0 || expiry<=spawn || c.Flying || c.HasImage)throw new InvalidDataException("Mirror Image lifecycle incomplete at "+p+" spawn "+spawn+" expiry "+expiry+" last millis "+f.Millis[f.Millis.Length-1]+" travel "+c.ThrowTick);
            Console.WriteLine(json.Serialize(new{windup=c.Release-press,depart,travelEnd=c.ThrowTick-zero,spawn,expiry,
                image=new[]{c.ImagePosition.X,c.ImagePosition.Y},cooldown=c.Ready-c.Release,poses,cards}));
        }
    }
}
