using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayThunderclap {
    public sealed class Pose { public float x,y; public double Health; public double? Energy,Shield; public Vector2 XY {get{return new Vector2(x,y);}} }
    public sealed class Flags { public bool? IsUnHitable,IsTravelling; }
    public sealed class Enemy { public int[] entity; public int champion; public Pose pose,before; public Flags flags; public bool marked; }
    public sealed class Effect { public int type,tick; public int[] target; }
    public sealed class Potion { public int rite,start; }
    public sealed class Cast {
        public int release,end,onset; public int? impact; public int[] millis,rites; public float[] origin,aim;
        public Pose casterBefore; public bool electricShieldAtPreviousTick; public Enemy[] enemies; public Effect[] effects;
        public Dictionary<string,Flags> ownerFlags;
        public Potion[] stimulant;
    }
    public sealed class Recording { public string recording,map; public Cast[] casts; }
    public sealed class Evidence { public Recording[] recordings; }
    internal static void Run(string game,string original,string output){
        var codec=new JavaScriptSerializer{MaxJsonLength=16000000};
        var originalData=codec.Deserialize<Evidence>(File.ReadAllText(original));
        var bakko=StockBakkoRules.Load(game);var electric=TeamArenaWorld.ElectricRules.Load(game);
        var ashka=StockAshkaRules.Load(game);var thorn=StockThornRules.Load(game);
        var potion=TeamArenaWorld.PotionRules.Load(game);
        var ids=Enumerable.Range(0,4).Select(i=>new GameObjectId((uint)(200+i*2),1)).ToArray();
        var rows=new List<object>();int exactRelease=0,exactTargets=0,referenceHits=0,observedHits=0,exactFlags=0;
        int damageMatches=0,healthAndShieldMatches=0,stimulantHitMatches=0,shieldCasts=0,exactShields=0;
        foreach(var rec in originalData.recordings)foreach(var cast in rec.casts){
            var enemies=cast.enemies;
            if(enemies.Length>2)throw new InvalidDataException("Unexpected retail team size");
            var roster=new[]{ArenaChampion.Freya,ArenaChampion.Bakko,ArenaChampion.Lucie,ArenaChampion.Bakko};
            var seats=new[]{1,3};
            var far=new[]{new Vector2(2,1),new Vector2(26,4),new Vector2(-22,-5),new Vector2(26,-5)};
            for(int i=0;i<enemies.Length;i++)roster[seats[i]]=(ArenaChampion)enemies[i].champion;
            var rites=cast.rites.Where(id=>id==TeamArenaWorld.LightningRod || id==TeamArenaWorld.HammerTime || id==TeamArenaWorld.PositiveCharge).ToArray();
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,far,Path.Combine(game,@"Battlerite\Maps"),rec.map,new Vector2(),
                bakko,240,.55,0,roster,thorn,new[]{rites,new int[0],new[]{TeamArenaWorld.Stimulant},new int[0]},ashka,electricRules:electric,potionRules:potion);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            var aim=new Vector2(cast.aim[0],cast.aim[1]);
            Action<InputFlags> press=key=>{
                if(!room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Pressed=key,Direction=aim}))
                    throw new InvalidDataException("Thunderclap input refused");
            };
            int potionTick=-1;
            if(cast.stimulant.Length>0){
                // Cast from Lucie's seat and let the potion choose its recipient.
                // Keep the replay's time from Revitalize application to Thunderclap input.
                var freya=room.Movement.OriginForPeer(0);
                var from=freya+new Vector2(0,3);
                room.Movement.AdvanceFlight(2,from,from,1);
                room.AshkaStatus+=(source,target,type,ability,seconds,pos)=>{
                    if(source==2 && target==0 && type==potion.Buff)potionTick=room.Match.LastTick;
                };
                room.Submit(2,tick,new NativeTrainingInput{Actor=ids[2],Ack=room.Match.LastTick,Pressed=InputFlags.Ability2,
                    Direction=new Vector2(0,-1),HasAimLength=true,AimLength=3});
                int limit=tick+24;
                while(potionTick<0 && tick<limit)room.Advance(tick++);
                if(potionTick<0)throw new InvalidDataException("Lucie's potion missed Freya");
            }
            // Produce the observed pre-existing Static through a real Electric Shield counter.
            if(enemies.Any(e=>e.marked)){
                press(InputFlags.Ability4);
                for(int i=0;i<8 && !room.Electric[0].Active;i++)room.Advance(tick++);
                for(int i=0;i<enemies.Length;i++)if(enemies[i].marked && !room.Combat[seats[i]].Combat.MeleeDenied(0))
                    throw new InvalidDataException("Failed to establish Static");
                for(int i=0;i<35;i++)room.Advance(tick++);
            }
            if(potionTick>=0){
                int due=potionTick+cast.onset-cast.stimulant[0].start;
                while(tick<due)room.Advance(tick++);
            }
            // Reproduce the caster's observed shield presence. Its private remaining capacity is unknown.
            var caster=room.Electric[0];caster.Shield=cast.electricShieldAtPreviousTick?1:0;caster.ShieldEnd=tick+90;
            Action<int,Vector2> place=(seat,pos)=>room.Movement.AdvanceFlight(seat,pos,pos,1);
            place(0,new Vector2(cast.origin[0],cast.origin[1]));place(2,far[2]);
            for(int i=0;i<2;i++){
                if(i<enemies.Length && enemies[i].flags==null)throw new InvalidDataException("Missing landing target flags");
                place(seats[i],i<enemies.Length && enemies[i].flags.IsUnHitable!=true?enemies[i].pose.XY:far[seats[i]]);
            }
            int now=cast.onset,release=-1,shieldTick=-1,flagDifferences=0;
            var hits=new Dictionary<int,int>();var pushes=new Dictionary<int,int>();var damage=new Dictionary<int,double>();
            room.Vitals.HealthLost+=(target,t,amount)=>{damage[target]=amount;};
            room.LeapStatus+=(source,target,type,ability,length,seconds,pos,dir)=>{if(type==electric.Clap.Cast.Object)release=now;};
            room.AshkaStatus+=(source,target,type,ability,seconds,pos)=>{
                if(ability!=electric.Clap.Cast.Ability)return;
                if(type==electric.Static)hits[target]=now;
                if(type==electric.Clap.Push)pushes[target]=now;
                if(type==electric.Shield)shieldTick=now;
            };
            double baseClock=(tick-1)/30.0-cast.millis[0]/1000.0;
            double energyBefore=room.Vitals.EnergyForPeer(0);
            press(InputFlags.Ability5);
            for(;now<=cast.end;now++){
                room.Advance(tick++,baseClock+cast.millis[now-cast.onset+1]/1000.0);
                Flags flags;if(cast.ownerFlags.TryGetValue(now.ToString(),out flags) &&
                    (flags.IsUnHitable!=(room.Match.LastTick<caster.ClapLand) || flags.IsTravelling!=(room.Match.LastTick<caster.ClapEnd)))flagDifferences++;
            }
            if(release==cast.release)exactRelease++;
            if(flagDifferences==0)exactFlags++;
            bool matched=true;var comparisons=new List<object>();
            for(int i=0;i<enemies.Length;i++){
                int seat=seats[i];var enemy=enemies[i];
                var mark=cast.effects.SingleOrDefault(e=>e.type==electric.Static && e.target.SequenceEqual(enemy.entity));
                var push=cast.effects.SingleOrDefault(e=>e.type==electric.Clap.Push && e.target.SequenceEqual(enemy.entity));
                int originalMark=mark==null?-1:mark.tick,originalPush=push==null?-1:push.tick;
                int privateMark=hits.ContainsKey(seat)?hits[seat]:-1,privatePush=pushes.ContainsKey(seat)?pushes[seat]:-1;
                if(mark!=null)referenceHits++;if(privateMark>=0)observedHits++;
                matched&=privateMark==originalMark && privatePush==originalPush;
                double lost=enemy.before.Health-enemy.pose.Health,actual=damage.ContainsKey(seat)?damage[seat]:0;
                if(mark!=null && Math.Abs(lost-actual)<.051)damageMatches++;
                double shieldLoss=enemy.before.Shield.GetValueOrDefault()-enemy.pose.Shield.GetValueOrDefault();
                if(mark!=null && Math.Abs(lost+shieldLoss-actual)<.051){
                    healthAndShieldMatches++;
                    if(potionTick>=0)stimulantHitMatches++;
                }
                comparisons.Add(new{enemy.entity,enemy.champion,originalMark,privateMark,originalPush,privatePush,originalNetHealthLoss=lost,originalNetShieldLoss=shieldLoss,privateDamage=actual});
            }
            if(matched)exactTargets++;
            var originalShield=cast.effects.SingleOrDefault(e=>e.type==electric.Shield);
            if(originalShield!=null)shieldCasts++;
            if(shieldTick==(originalShield==null?-1:originalShield.tick))exactShields++;
            double energyGain=room.Vitals.EnergyForPeer(0)-energyBefore;
            rows.Add(new{rec.recording,cast.onset,cast.release,privateRelease=release,flagDifferences,matched,shieldTick,energyGain,comparisons});
        }
        File.WriteAllText(output,codec.Serialize(new{cases=rows.Count,exactRelease,exactTargets,referenceHits,observedHits,exactFlags,
            damageMatches,healthAndShieldMatches,stimulantHitMatches,shieldCasts,exactShields,rows,scope="Independent private E inputs on original world clocks. Installed collision sizes and original opponent landing positions. Recorded untargetable opponents excluded from contact. Static and shield presence supplied. Compares champion targets only. Lucie casts a private Healing Potion when retail Revitalize with Stimulant was active. Other actors, defenses, simultaneous damage and energy changes are omitted."}));
        Console.WriteLine("Thunderclap: {0}/{1} release ticks, {2} target sets, {3} travel flag timelines, {4}/{5} net health changes.",exactRelease,rows.Count,exactTargets,exactFlags,damageMatches,referenceHits);
        if(rows.Count!=33 || exactRelease!=33 || exactFlags<32 || healthAndShieldMatches!=18 || stimulantHitMatches!=4 || exactTargets!=33 || exactShields!=33)
            throw new InvalidDataException("Thunderclap retail encounter diverged; inspect case results");
    }
}
