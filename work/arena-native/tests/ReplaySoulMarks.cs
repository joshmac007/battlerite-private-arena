using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplaySoulMarks
{
    public sealed class Pair {
        public int tick,kind;
        public double delta,distance;
        public double[] peerDelta;
    }
    public sealed class Recording {public string map; public Pair[] cases;}
    static void Near(double actual,double expected,string field){
        if(Math.Abs(actual-expected)>.051)throw new InvalidDataException(field+": expected "+expected+", got "+actual);
    }
    public static void Run(string game,string source,string output){
        var json=new JavaScriptSerializer();
        var recording=json.Deserialize<Recording>(File.ReadAllText(source));
        var rules=TeamArenaWorld.SoulRules.Load(game);
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var starts=new[]{new Vector2(0,0),new Vector2(3,0),new Vector2(0,3),new Vector2(-2,0)};
        var room=new TeamArenaWorld(new[]{1,2,2,1},ids,starts,Path.Combine(game,@"Battlerite\Maps"),recording.map,
            new Vector2(),StockBakkoRules.Load(game),260,.6,0,
            new[]{ArenaChampion.Poloma,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},soulRules:rules);
        int tick=0;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        Action<int> cast=target=>{
            var direction=(room.Movement.OriginForPeer(target)-room.Movement.OriginForPeer(0)).Normalized;
            if(!room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=direction,Pressed=InputFlags.Ability1}))
                throw new InvalidDataException("Soul Bolt input refused");
            for(int n=0;n<19;n++)room.Advance(tick++);
        };
        cast(1);cast(2);
        var results=new List<object>();
        var damageCases=new[]{3102,3898,9880,9918};
        foreach(int sample in damageCases){
            var p=recording.cases.Single(c=>c.tick==sample && c.kind==rules.Bind && c.delta<0 &&
                Math.Abs(c.delta*rules.DamageFraction-c.peerDelta[1])<.051);
            var primary=room.Movement.OriginForPeer(1);
            var other=room.Movement.DisplaceTo(2,primary+new Vector2(0,(float)p.distance));
            Near((other-primary).Length(),p.distance,"original pair distance");
            double before=room.Vitals.HealthForPeer(2);
            room.Vitals.Hit(1,room.Match.LastTick,-p.delta,true,0);
            Near(room.Vitals.HealthForPeer(2)-before,p.peerDelta[0],"impact tick");
            double struck=room.Vitals.HealthForPeer(1);
            room.Advance(tick++);
            double shared=room.Vitals.HealthForPeer(2)-before;
            Near(shared,p.peerDelta[1],"next tick");
            room.Advance(tick++);
            Near(room.Vitals.HealthForPeer(1),struck,"share fed back into first victim");
            results.Add(new{originalTick=sample,kind="Soul Bind",distance=p.distance,primary=p.delta,shared,delay=1});
        }
        var farEnemy=room.Movement.DisplaceTo(2,new Vector2(3,6));
        if((farEnemy-room.Movement.OriginForPeer(1)).Length()<=rules.BindRadius)throw new InvalidDataException("Expected separate enemies");
        double outside=room.Vitals.HealthForPeer(2);
        room.Vitals.Hit(1,room.Match.LastTick,10,true,0);room.Advance(tick++);
        Near(room.Vitals.HealthForPeer(2),outside,"outside Soul Bind radius");
        room.Vitals.Hit(0,room.Match.LastTick,100,true,1);
        room.Vitals.Hit(3,room.Match.LastTick,100,true,1);
        cast(3);
        foreach(int sample in new[]{9442,9834,10282,18214}){
            var p=recording.cases.Single(c=>c.tick==sample && c.kind==rules.Link && c.delta>0 &&
                Math.Abs(c.delta*rules.HealFraction-c.peerDelta[0])<.051);
            bool ownerIsHealed=sample!=10282;
            int target=ownerIsHealed?0:3,peer=ownerIsHealed?3:0;
            var origin=room.Movement.OriginForPeer(0);
            var ally=room.Movement.DisplaceTo(3,origin+new Vector2(-(float)p.distance,0));
            Near((ally-origin).Length(),p.distance,"original linked ally distance");
            // Each source encounter starts with room to receive the original heal.
            room.Vitals.Hit(target,room.Match.LastTick,p.delta,true,1);
            room.Vitals.Hit(peer,room.Match.LastTick,p.delta*rules.HealFraction,true,1);
            double before=room.Vitals.HealthForPeer(peer),direct=room.Vitals.HealthForPeer(target);
            room.Vitals.Heal(target,p.delta);
            double shared=room.Vitals.HealthForPeer(peer)-before;
            Near(shared,p.peerDelta[0],"same tick healing");
            Near(room.Vitals.HealthForPeer(target)-direct,p.delta,"healing fed back into first recipient");
            results.Add(new{originalTick=sample,kind="Spirit Link",distance=p.distance,primary=p.delta,shared,delay=0});
        }
        var old=room.Movement.OriginForPeer(0);
        var far=room.Movement.DisplaceTo(3,old+new Vector2(-11,0));
        if((far-old).Length()<=rules.LinkRadius)throw new InvalidDataException("Expected separate allies");
        double allyHealth=room.Vitals.HealthForPeer(3);
        room.Vitals.Heal(0,4);Near(room.Vitals.HealthForPeer(3),allyHealth,"outside Spirit Link radius");
        room.Movement.DisplaceTo(3,old+new Vector2(-2,0));room.Movement.DisplaceTo(2,new Vector2(3,3));
        for(int i=0;i<181;i++)room.Advance(tick++);
        room.Vitals.Heal(0,4);Near(room.Vitals.HealthForPeer(3),allyHealth,"expired Spirit Link");
        outside=room.Vitals.HealthForPeer(2);
        room.Vitals.Hit(1,room.Match.LastTick,10,true,0);room.Advance(tick++);
        Near(room.Vitals.HealthForPeer(2),outside,"expired Soul Bind");
        File.WriteAllText(output,json.Serialize(new{gameplayVersion=410,cases=results,outOfRangeAndExpired=true,
            scope="Soul Bolts establish the marks in the private room. Generic damage and healing reproduce the original primary delta and separation. Other simultaneous retail effects are outside this comparison."}));
        Console.WriteLine("Eight original marked health changes matched through private vitals. Range, expiry and feedback checks passed.");
    }
}
