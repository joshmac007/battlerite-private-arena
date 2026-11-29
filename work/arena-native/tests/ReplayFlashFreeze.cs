using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayFlashFreeze {
    public sealed class Cast {
        public int onset,release,land,end;
        public int[] rites,ms;
        public float[] origin,center;
    }
    public sealed class Evidence {public string map;public Cast[] cases;}
    internal static void Run(string game,string original,string output){
        var json=new JavaScriptSerializer();
        var data=json.Deserialize<Evidence>(File.ReadAllText(original));
        var frost=TeamArenaWorld.FrostBoltRules.Load(game);
        var bakko=StockBakkoRules.Load(game);
        var ids=Enumerable.Range(201,4).Select(i=>new GameObjectId((uint)i,1)).ToArray();
        var roster=new[]{ArenaChampion.Alysia,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko};
        var rows=new List<object>();
        int releaseMatches=0,landMatches=0,endMatches=0,damageMatches=0,shieldMatches=0;
        double maxCenterError=0;
        foreach(var c in data.cases){
            var origin=new Vector2(c.origin[0],c.origin[1]);
            var center=new Vector2(c.center[0],c.center[1]);
            var aim=center-origin;
            var posts=new[]{origin,center,center,center+new Vector2(6,0)};
            var rites=c.rites.Where(id=>TeamArenaWorld.SupportsRite(ArenaChampion.Alysia,id)).ToArray();
            var room=new TeamArenaWorld(new[]{1,2,1,2},ids,posts,Path.Combine(game,@"Battlerite\Maps"),data.map,
                new Vector2(),bakko,240,.6,0,roster,equippedRites:new[]{rites,null,null,null},frostRules:frost);
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
            int current=c.onset,release=-1,land=-1,end=-1;
            double centerError=double.PositiveInfinity;
            room.FlashObject+=(star,type,add)=>{
                if(type==frost.Flash.Throw && add){release=current;centerError=(star.Center-center).Length();}
                if(type==frost.Flash.Area){if(add)land=current;else end=current;}
            };
            room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Pressed=InputFlags.Ability5,
                Direction=aim.Normalized,HasAimLength=true,AimLength=aim.Length()});
            double baseClock=(tick-1)/30.0;
            for(int n=1;release<0 && n<c.ms.Length;n++){
                current=c.onset+n-1;
                room.Movement.AdvanceFlight(0,origin,origin,1);
                room.Advance(tick++,baseClock+(c.ms[n]-c.ms[0])*.001);
            }
            if(release<0)throw new InvalidDataException("Missing Flash Freeze at "+c.onset);
            double releasedClock=room.Frost[0].Release;
            int releaseIndex=c.release-c.onset+1;
            double initialHp=room.Vitals.HealthForPeer(1),impactDamage=0,allyShield=0;
            for(current=c.release+1;current<=c.end+3;current++){
                int index=current-c.onset+1,last=c.ms.Length-1;
                double elapsed=(c.ms[Math.Min(index,last)]-c.ms[releaseIndex]+Math.Max(0,index-last)*34)*.001;
                for(int i=1;i<4;i++)room.Movement.AdvanceFlight(i,posts[i],posts[i],1);
                room.Advance(tick++,releasedClock+elapsed);
                if(current==land){impactDamage=initialHp-room.Vitals.HealthForPeer(1);allyShield=room.PrismShield(2);}
            }
            if(release==c.release)releaseMatches++;
            if(land==c.land)landMatches++;
            if(end==c.end)endMatches++;
            if(impactDamage==18)damageMatches++;
            if(allyShield==30)shieldMatches++;
            maxCenterError=Math.Max(maxCenterError,centerError);
            rows.Add(new{c.onset,originalRelease=c.release,release,originalLand=c.land,land,originalEnd=c.end,end,centerError,impactDamage,allyShield});
        }
        File.WriteAllText(output,json.Serialize(new{cases=rows.Count,releaseMatches,landMatches,endMatches,maxCenterError,damageMatches,shieldMatches,rows,
            scope="The normal E input receives the recorded launch position and intended endpoint. Flight and zone clocks align at release. Enemy and ally stand at the impact center for controlled damage and shield checks. This comparison does not reproduce original player movement or prior status effects."}));
        Console.WriteLine("Flash Freeze: {0} casts, exact releases {1}, landings {2}, zone ends {3}, max center error {4:F4}, clean hits {5}, ally shields {6}",rows.Count,releaseMatches,landMatches,endMatches,maxCenterError,damageMatches,shieldMatches);
        if(rows.Count!=48 || maxCenterError>.02 || damageMatches!=rows.Count || shieldMatches!=rows.Count || landMatches<46 || endMatches<45)
            throw new InvalidDataException("Incomplete Flash Freeze trajectory or controlled impact");
    }
}
