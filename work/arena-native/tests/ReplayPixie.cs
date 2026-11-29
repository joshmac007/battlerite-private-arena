using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayPixie
{
    public sealed class Step {public int millis,tick;public float[] owner,pixie;}
    public sealed class Copy {public int release,impact;public float[] origin;public double? targetHealthChange;public double ownerHealthChange,ownerEnergyChange;}
    public sealed class Summon {public int start;public double energyChange,seconds;public int[] primaryTicks;public Step[] trajectory;public Copy[] copies;}
    public sealed class Recording {public string map;public Summon[] summons;}
    static Vector2 Point(float[] pair){return new Vector2(pair[0],pair[1]);}
    public static void Run(string game,string source,string output){
        var json=new JavaScriptSerializer();
        var replay=json.Deserialize<Recording>(File.ReadAllText(source));
        var r=TeamArenaWorld.SoulRules.Load(game);
        var p=r.Pixie;
        var tracks=new List<object>();
        if(replay.summons.Length!=9 || replay.summons.Sum(s=>s.copies.Length)!=46)
            throw new InvalidDataException("Incomplete original Pixie sample");
        foreach(var summon in replay.summons){
            if(summon.energyChange != -p.Cost || summon.seconds<p.Duration-.001 || summon.seconds>p.Duration+.04)
                throw new InvalidDataException("Original Pixie payment or lifetime");
            if(!summon.primaryTicks.SequenceEqual(summon.copies.Select(c=>c.release)))throw new InvalidDataException("Unpaired original copy");
            var steps=summon.trajectory;var position=Point(steps[0].pixie);
            var firing=summon.copies.ToDictionary(s=>s.release);
            double worstOrigin=0;
            double maximum=0,sum=0;int firstOutside=-1;
            for(int i=1;i<steps.Length;i++){
                Copy bolt;
                if(firing.TryGetValue(steps[i].tick,out bolt)){
                    if((Point(bolt.origin)-Point(steps[i-1].pixie)).Length()>.0001)throw new InvalidDataException("Original copy origin");
                    worstOrigin=Math.Max(worstOrigin,(position-Point(bolt.origin)).Length());
                }
                position=p.FollowOwner(position,Point(steps[i].owner),(steps[i].millis-steps[i-1].millis)/1000.0);
                double error=(position-Point(steps[i].pixie)).Length();
                sum+=error;maximum=Math.Max(maximum,error);
                if(error>.05 && firstOutside<0)firstOutside=steps[i].tick;
            }
            if(maximum>.05 || worstOrigin>.05)throw new InvalidDataException("Pixie tracking diverged at "+firstOutside);
            tracks.Add(new{release=summon.start,samples=steps.Length,meanError=sum/(steps.Length-1),maxError=maximum,
                copiedShots=firing.Count,maxCopiedOriginError=worstOrigin,firstOutside005=firstOutside});
        }
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var starts=new[]{new Vector2(0,0),new Vector2(3,0),new Vector2(-3,0),new Vector2(0,-6)};
        var room=new TeamArenaWorld(new[]{1,2,1,2},ids,starts,Path.Combine(game,@"Battlerite\Maps"),replay.map,
            new Vector2(),StockBakkoRules.Load(game),260,.6,0,new[]{ArenaChampion.Poloma,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},soulRules:r);
        int tick=0;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        var c=room.Souls[0];
        Action<InputFlags,Vector2,float> input=(flag,direction,length)=>{
            if(!room.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=direction,AimLength=length,HasAimLength=true,Pressed=flag}))
                throw new InvalidDataException("Poloma input refused");
        };
        Action<int> advance=count=>{for(int i=0;i<count;i++)room.Advance(tick++);};
        var up=new Vector2(0,1);
        input(InputFlags.Ability6,up,8);advance(4);
        if(c.HasPixie || c.Winding || c.PixieReady>0)throw new InvalidDataException("Unfunded Pixie");
        room.Vitals.GainEnergy(0,25);
        input(InputFlags.Ability6,up,8);advance(1);input(InputFlags.Interrupt,up,8);advance(3);
        if(c.HasPixie || c.PixieReady>0 || room.Vitals.EnergyForPeer(0)!=25)throw new InvalidDataException("Cancelled Pixie");
        input(InputFlags.Ability1,up,8);advance(1);input(InputFlags.Ability6,up,8);advance(3);
        int spawned=tick-1;
        if(!c.HasPixie || Math.Abs((c.PixiePosition-room.Movement.OriginForPeer(0)).Length()-3)>.01 ||
           room.Vitals.EnergyForPeer(0)!=0 || c.PixieReady!=spawned+450)throw new InvalidDataException("Pixie release or payment");
        room.Vitals.Hit(0,tick,50,true,1);room.Vitals.Hit(2,tick,50,true,1);
        var impacts=new List<object>();int count=0,desired=0;double beforeTarget=0,beforeOwner=0;int beforeEnergy=0;
        room.BoltCreated+=bolt=>{if(bolt.Type==p.Bolt){count++;if(Math.Abs(bolt.Range-7.8)>.001)throw new InvalidDataException("Copied range");}};
        room.BoltRemoved+=(bolt,time)=>{
            if(desired==0)return;
            var targetHealth=room.Vitals.HealthForPeer(desired);var ownerHealth=room.Vitals.HealthForPeer(0);var energy=room.Vitals.EnergyForPeer(0);
            if(bolt.Type==p.Bolt){
                int originalImpact=desired==1?3753:3277;
                var original=replay.summons.SelectMany(s=>s.copies).Single(s=>s.impact==originalImpact);
                if(bolt.Target!=desired || targetHealth-beforeTarget!=original.targetHealthChange ||
                   ownerHealth-beforeOwner!=original.ownerHealthChange || energy-beforeEnergy!=original.ownerEnergyChange)
                    throw new InvalidDataException("Copied impact differs from retail "+originalImpact+" target="+bolt.Target+" targetDelta="+(targetHealth-beforeTarget)+" ownerDelta="+(ownerHealth-beforeOwner));
                impacts.Add(new{originalImpact,targetChange=targetHealth-beforeTarget,ownerChange=ownerHealth-beforeOwner,energyChange=energy-beforeEnergy});
            }
            beforeTarget=targetHealth;beforeOwner=ownerHealth;beforeEnergy=energy;
        };
        advance(12);
        for(int target=1;target<=2;target++){
            desired=target;beforeTarget=room.Vitals.HealthForPeer(target);beforeOwner=room.Vitals.HealthForPeer(0);beforeEnergy=room.Vitals.EnergyForPeer(0);
            var aim=room.Movement.OriginForPeer(target)-room.Movement.OriginForPeer(0);
            input(InputFlags.Ability1,aim.Normalized,aim.Length());advance(24);
        }
        desired=0;while(tick<spawned+120)advance(1);
        if(!c.HasPixie)throw new InvalidDataException("Early expiry");
        advance(1);if(c.HasPixie)throw new InvalidDataException("Late expiry");
        input(InputFlags.Ability1,new Vector2(1,0),3);advance(24);
        if(count!=2 || impacts.Count!=2)throw new InvalidDataException("Unexpected number of copied bolts");
        File.WriteAllText(output,json.Serialize(new{gameplayVersion=410,trajectories=tracks,impacts,
            scope="Movement starts at each observed summon position and follows the recorded caster on the retail clock. Contacts use stationary private targets. Original cursor positions and wall placement remain unverified."}));
        Console.WriteLine("Compared nine retail tracks, both copied impact types, payment, interruption and expiry.");
    }
}
