using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayBlaze {
    public sealed class Pose { public float x,y,Health,unhittable; public double? Shield; public Vector2 Position(){return new Vector2(x,y);} }
    public sealed class Enemy { public int[] actor; public int champion; public Pose[] track; }
    public sealed class Shot {
        public int onset,release,end; public int[] target; public float[] origin,direction,wall,normal;
        public Pose caster; public Enemy[] enemies; public double energyDelta;
    }
    public sealed class Grant {public string recording,map; public int grant,end; public bool rebound,natural; public int? castOnlyOnset; public Shot shot;}
    public sealed class Evidence {public Grant[] cases;}
    internal static int Seat(int champion){
        if(champion==(int)ArenaChampion.Freya || champion==(int)ArenaChampion.Ulric)return 1;
        if(champion==(int)ArenaChampion.Lucie || champion==613085868)return 3;
        throw new InvalidDataException("Unmapped replay target "+champion);
    }
    internal static Vector2 Vec(float[] v){return new Vector2(v[0],v[1]);}
    static void Place(TeamArenaWorld room,int seat,Vector2 where){room.Movement.AdvanceFlight(seat,where,where,1);}
    static object FlightRite(string game,string map,GameObjectId[] ids,StockBakkoRules bakko,StockAshkaRules ashka,bool pure){
        var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{new Vector2(-5,0),new Vector2(10,4),new Vector2(-8,4),new Vector2(10,-4)},
            Path.Combine(game,@"Battlerite\Maps"),map,new Vector2(),bakko,bakko.MaxHealth,bakko.SpellRadius,0,
            new[]{ArenaChampion.Ashka,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},null,
            new[]{new[]{StockAshkaRules.BlazeRite},new int[0],new int[0],new int[0]},ashka);
        int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        Action<InputFlags> input=key=>room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,
            Direction=new Vector2(1,0),HasAimLength=true,AimLength=3,Pressed=key});
        if(pure)room.Vitals.GainEnergy(0,ashka.SearingFire.Cost);
        int grant=-1;room.AshkaStatus+=(src,dst,type,ability,seconds,position)=>{
            if(type==ashka.BlazeBuff && ability==(pure?ashka.SearingFire:ashka.Searing).Ability)grant=room.Match.LastTick;
        };
        input(pure?InputFlags.EXAbility1:InputFlags.Ability3);
        for(int i=0;i<80 && grant<0;i++)room.Advance(tick++);
        if(grant<0 || room.Ashka[0].SelectedPrimary(tick)!=ashka.Blaze)throw new InvalidDataException("Missing Blaze landing");
        while(room.Leaps[0].Locked(tick))room.Advance(tick++);
        input(InputFlags.Ability1);room.Advance(tick++);
        input(InputFlags.Interrupt);room.Advance(tick++);
        if(room.Ashka[0].Winding || room.Ashka[0].SelectedPrimary(tick)!=ashka.Blaze)throw new InvalidDataException("Canceled Blaze was consumed");
        int launch=-1;room.Ashka[0].Launched+=f=>{if(f.Skill==ashka.Blaze)launch=room.Match.LastTick;};
        input(InputFlags.Ability1);
        for(int i=0;i<16 && launch<0;i++)room.Advance(tick++);
        if(launch<0 || room.Ashka[0].SelectedPrimary(tick)!=(pure?ashka.PureChain[0]:ashka.Chain[0]))throw new InvalidDataException("Blaze consumption or primary restoration");
        return new{pure,grant,launch,restored=room.Ashka[0].SelectedPrimary(tick).Ability};
    }

    internal static void Run(string game,string original,string output){
        var json=new JavaScriptSerializer();
        var cases=json.Deserialize<Evidence>(File.ReadAllText(original)).cases;
        var bakko=StockBakkoRules.Load(game);var ashka=StockAshkaRules.Load(game);
        var electric=TeamArenaWorld.ElectricRules.Load(game);var potion=TeamArenaWorld.PotionRules.Load(game);
        var ulric=TeamArenaWorld.UlricRules.Load(game);
        var ids=Enumerable.Range(200,4).Select(i=>new GameObjectId((uint)i,1)).ToArray();
        var rows=new List<object>();int hits=0,contacts=0,effects=0,damageMatches=0,releases=0,natural=0,castOnly=0;
        double maxOrigin=0;int maxTiming=0;
        foreach(var c in cases){
            bool frost=c.shot!=null && c.shot.enemies.Any(e=>e.champion==613085868);
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{new Vector2(-5,0),new Vector2(c.rebound?-3:9,0),new Vector2(-9,6),new Vector2(10,8)},
                Path.Combine(game,@"Battlerite\Maps"),c.map,new Vector2(),bakko,bakko.MaxHealth,bakko.SpellRadius,0,
                new[]{ArenaChampion.Ashka,frost?ArenaChampion.Ulric:ArenaChampion.Freya,ArenaChampion.Bakko,frost?ArenaChampion.Ashka:ArenaChampion.Lucie},null,
                new[]{new[]{StockAshkaRules.MoltenCoreRite},new int[0],new int[0],new int[0]},ashka,radiantRules:ulric,electricRules:electric,potionRules:potion);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            Action<InputFlags,Vector2> press=(key,aim)=>room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Pressed=key,Direction=aim});
            int grant=-1,fistEnd=-1;bool rebound=false;
            room.AshkaStatus+=(src,target,type,ability,seconds,p)=>{
                if(type==ashka.BlazeBuff){if(src!=0 || target!=0 || ability!=ashka.Fist.Ability || seconds!=2)throw new InvalidDataException("Blaze grant");grant=room.Match.LastTick;}
            };
            room.FistDashEnded+=(seat,hit)=>{fistEnd=room.Match.LastTick;rebound=hit;};
            press(InputFlags.Ability5,new Vector2(1,0));
            for(int i=0;i<40 && grant<0;i++)room.Advance(tick++);
            if(grant<0 || fistEnd!=grant || rebound!=c.rebound || room.Ashka[0].SelectedPrimary(grant)!=ashka.Blaze)throw new InvalidDataException("Molten Core activation at "+c.grant);
            var shot=c.shot;
            if(shot==null){
                if(c.castOnlyOnset.HasValue){
                    while(tick<grant+c.castOnlyOnset.Value-c.grant)room.Advance(tick++);
                    int released=-1;
                    room.Ashka[0].Launched+=f=>{if(f.Skill==ashka.Blaze)released=room.Match.LastTick;};
                    press(InputFlags.Ability1,new Vector2(0,1));
                    for(int i=0;i<16 && released<0;i++)room.Advance(tick++);
                    if(released-grant!=c.end-c.grant || room.Ashka[0].SelectedPrimary(tick)==ashka.Blaze)
                        throw new InvalidDataException("Observed cast and buff consumption at "+c.end);
                    castOnly++;
                }else if(c.natural){
                    while(tick<=grant+60)room.Advance(tick++);
                    if(room.Ashka[0].SelectedPrimary(grant+59)!=ashka.Blaze || room.Ashka[0].SelectedPrimary(grant+60)==ashka.Blaze)
                        throw new InvalidDataException("Blaze timeout at "+c.grant);
                    natural++;
                }
                rows.Add(new{c.recording,c.grant,activation=true,rebound,retailNatural=c.natural,expiryTested=c.natural,c.castOnlyOnset});
                continue;
            }
            int shoot=grant+shot.onset-c.grant;
            while(tick<shoot)room.Advance(tick++);
            var owner=shot.caster.Position();
            Place(room,0,owner);Place(room,1,new Vector2(30,0));Place(room,3,new Vector2(30,0));
            var target=shot.target==null?null:shot.enemies.Single(e=>e.actor.SequenceEqual(shot.target));
            int expected=target==null?-1:Seat(target.champion);
            var prior=target==null?null:target.track[target.track.Length-2];
            if(prior!=null && prior.Shield.GetValueOrDefault()>0){
                // Preserve the observed Lightning Rod pool independently of its earlier landing.
                if(room.Electric[expected]==null)throw new InvalidDataException("Unsupported shield source");
                room.Electric[expected].Shield=prior.Shield.Value;room.Electric[expected].ShieldEnd=tick+60;
            }
            double healthBefore=expected<0?0:room.Vitals.HealthForPeer(expected);
            int release=-1,stop=-1,targetSeat=-1;double originError=0;double? wallError=null,normalError=null;
            var statuses=new List<int>();double beforeEnergy=room.Vitals.EnergyForPeer(0);
            room.AshkaStatus+=(src,target,type,ability,seconds,p)=>{if(ability==ashka.Blaze.Ability)statuses.Add(type);};
            room.Ashka[0].Launched+=flight=>{
                if(flight.Skill!=ashka.Blaze)throw new InvalidDataException("Wrong empowered projectile at "+shot.release);
                release=room.Match.LastTick;
                originError=(new Vector2((float)flight.Start.X,(float)flight.Start.Y)-Vec(shot.origin)).Length();
            };
            room.Ashka[0].Stopped+=(flight,victim,seconds)=>{
                stop=room.Match.LastTick;targetSeat=victim??-1;
                if(flight.WallPoint.HasValue!=(shot.wall!=null))throw new InvalidDataException("Blaze wall contact at "+shot.release);
                if(shot.wall!=null){
                    var pos=flight.WallPoint.Value;var n=flight.WallNormal.Value;
                    wallError=(new Vector2((float)pos.X,(float)pos.Y)-Vec(shot.wall)).Length();
                    normalError=(new Vector2((float)n.X,(float)n.Y)-Vec(shot.normal)).Length();
                    if(wallError>.07 || normalError>.001)throw new InvalidDataException("Blaze wall impact pose at "+shot.release);
                }
            };
            press(InputFlags.Ability1,Vec(shot.direction).Normalized);
            int expectedRelease=grant+shot.release-c.grant;
            while(tick<expectedRelease+20 && stop<0){
                foreach(var enemy in shot.enemies){
                    int idx=Math.Max(0,Math.Min(enemy.track.Length-1,tick-expectedRelease));
                    var p=enemy.track[idx];
                    Place(room,Seat(enemy.champion),p.Health>0 && p.unhittable==0?p.Position():new Vector2(30,0));
                }
                room.Advance(tick++);
            }
            if(release!=expectedRelease || stop<0)throw new InvalidDataException("Blaze cast or expiry at "+shot.release);
            releases++;maxOrigin=Math.Max(maxOrigin,originError);
            if(expected==targetSeat)contacts++;
            int impactError=stop-release-(shot.end-shot.release);maxTiming=Math.Max(maxTiming,Math.Abs(impactError));
            double energy=room.Vitals.EnergyForPeer(0)-beforeEnergy;
            double? netDamage=null;
            if(expected>=0){
                hits++;
                netDamage=healthBefore-room.Vitals.HealthForPeer(expected);
                if(Math.Abs(netDamage.Value-(prior.Health-target.track.Last().Health))<.11)damageMatches++;
                if(expected==targetSeat && statuses.SequenceEqual(new[]{ashka.Ignite,ashka.BlazePush}) && Math.Abs(energy-shot.energyDelta)<.01)effects++;
            }
            rows.Add(new{c.recording,c.grant,shot.release,expectedSeat=expected,actualSeat=targetSeat,originError,impactError,wallError,normalError,statuses,energy,netDamage});
        }
        var searing=new[]{false,true}.Select(pure=>FlightRite(game,cases[0].map,ids,bakko,ashka,pure)).ToArray();
        File.WriteAllText(output,json.Serialize(new{grants=rows.Count,natural,releases,castOnly,contacts,hits,effects,damageMatches,maxOrigin,maxTiming,rows,privateSearingChecks=searing,
            scope="Real Molten Fist inputs on open ground or an enemy reproduce the grant. The comparison supplies recorded enemy positions, targetability and the pre-hit shield pool. Alysia is represented by Ashka's identical 0.55-unit spell collider. Early buff removals outside empowered casts are not reproduced."}));
        Console.WriteLine("Blaze: {0} grants, {1} recorded cast completions, {2}/{3} projectile targets, {4}/{5} damage and {6}/{5} hit effect sets. Maximum contact timing error: {7} ticks.",
            rows.Count,releases+castOnly,contacts,releases,damageMatches,hits,effects,maxTiming);
        if(rows.Count!=50 || releases!=14 || castOnly!=3 || contacts!=releases || hits!=7 || effects!=hits || damageMatches!=hits || maxTiming>1 || maxOrigin>.025)
            throw new InvalidDataException("Blaze replay comparisons diverged");
    }
}
