using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayRootNetwork {
    public sealed class Frame {
        public int tick,ms; public float x,y; public double Energy,Health,IsUnHitable,IsTravelling,IsImmaterial;
        public Vector2 Position {get{return new Vector2(x,y);}}
    }
    public sealed class Victim {public int champion,tick,end;public Frame before,after;}
    public sealed class Cast {public string map;public int start,end,impact;public float[] endpoint;public Frame[] samples;public Victim[] victims;}
    internal static void Run(string game,string evidence,string output){
        var json=new JavaScriptSerializer();
        var bakko=StockBakkoRules.Load(game);var thorn=StockThornRules.Load(game);
        var picks=new[]{ArenaChampion.Thorn,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko};
        var ids=Enumerable.Range(201,4).Select(i=>new GameObjectId((uint)i,1)).ToArray();
        var report=new List<object>();
        bool passed=true;
        foreach(var c in json.Deserialize<Cast[]>(File.ReadAllText(evidence))){
            var source=c.samples[1];var pos=source.Position;
            var dest=new Vector2(c.endpoint[0],c.endpoint[1]);var delta=dest-pos;
            var starts=new[]{pos,c.victims[0].before.Position,pos+new Vector2(10,8),c.victims[1].before.Position};
            var world=new TeamArenaWorld(new[]{1,2,1,2},ids,starts,Path.Combine(game,@"Battlerite\Maps"),c.map,
                new Vector2(),bakko,240,bakko.SpellRadius,0,picks,thorn);
            int tick=0;while(world.Match.Phase!=ArenaMatchPhase.Fighting)world.Advance(tick++);
            world.Vitals.GainEnergy(0,(int)c.samples[0].Energy);
            int now=c.start-3,began=-1,arrived=-1,ended=-1,flags=0,speedSteps=0;
            var contacts=new Dictionary<int,int>();
            world.LeapStatus+=(s,t,k,a,ticks,seconds,endpoint,dir)=>{if(k==thorn.Network.Effect)began=now;};
            world.AshkaStatus+=(s,t,k,a,seconds,end)=>{if(a==thorn.Network.Ability && k==thorn.Network.Flying){
                arrived=now;contacts[t]=now+(int)Math.Ceiling(seconds*30);}};
            world.LeapStatusEnded+=(k,t)=>{if(k==thorn.Network.Effect)ended=now;};
            var key=c.start%2==0?InputFlags.EXAbility2:InputFlags.Ability3;
            world.Submit(0,tick,new NativeTrainingInput{Actor=ids[0],Ack=world.Match.LastTick,Pressed=key,
                Held=key==InputFlags.Ability3?InputFlags.EX:0,Direction=delta.Normalized,HasAimLength=true,AimLength=delta.Length()});
            double clock=tick/30.0;
            // The replay first exposes the cast on release. Supply the input three steps before that visible frame.
            while(now<c.start-1){world.Advance(tick++,clock);now++;clock+=.033;}
            var hp=Enumerable.Range(0,4).Select(world.Vitals.HealthForPeer).ToArray();
            double offset=clock-c.samples[0].ms*.001,maxPoseError=0;
            foreach(var f in c.samples){
                now=f.tick;
                world.Advance(tick++,offset+f.ms*.001);
                if(now<c.start)continue;
                if((f.IsUnHitable==1)==world.NetworkPhased(0) && (f.IsImmaterial==1)==world.NetworkPhased(0) &&
                   (f.IsTravelling==1)==world.InRootNetwork(0))flags++;
                if(now<c.impact){
                    maxPoseError=Math.Max(maxPoseError,(world.Movement.OriginForPeer(0)-f.Position).Length());
                    speedSteps++;
                }
            }
            bool damage=true,landings=true;
            for(int i=0;i<c.victims.Length;i++){
                int seat=i*2+1;var target=c.victims[i];
                damage&=Math.Abs(hp[seat]-world.Vitals.HealthForPeer(seat)-(target.before.Health-target.after.Health))<.01;
                int landed;landings&=contacts.TryGetValue(seat,out landed) && landed==target.end;
            }
            var energy=world.Vitals.EnergyForPeer(0);
            report.Add(new{c.start,began,arrived,ended,c.impact,c.end,maxPoseError,speedSteps,flags,damage,landings,energy,originalEnergy=source.Energy});
            passed&=began==c.start && ended==c.end && arrived==c.impact && contacts.Count==2 && damage && landings &&
                flags==c.end-c.start+1 && maxPoseError<.06 && energy==source.Energy;
        }
        File.WriteAllText(output,json.Serialize(new{cases=report,scope="Retail release pose, cursor endpoint and dummy positions supplied. Private champion targets receive the impact; paths and state transitions are simulated. Owner input timing is inferred."}));
        if(!passed || report.Count!=2)throw new InvalidDataException("Root Network diverged; see the per-cast comparison");
        Console.WriteLine("Root Network: both v410 journeys, four impacts and both input bindings matched.");
    }
}
