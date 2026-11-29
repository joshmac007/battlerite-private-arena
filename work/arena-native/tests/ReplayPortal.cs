using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplayPortal {
    public sealed class Step {public bool ownerUnavailable,partnerUnavailable;public int ms;public float[] owner,partner;}
    public sealed class Aim {public int tick;public float[] position;}
    public sealed class Pose {public int tick;public World world;}
    public sealed class World {public float x,y;}
    public sealed class Traveler {public int[] target;public int start,end;public Aim[] destinations;public Pose[] trajectory;}
    public sealed class Cast {public int release,opens,closes,partnerType;public int[] owner;public float[] start,requested,position;public Traveler[] travelers;public Step[] steps;}
    public sealed class Recording {public string map,recording;public Cast[] cases;}
    public sealed class Evidence {public Recording[] recordings;}
    sealed class Passage {public int seat,entry,exit;public double shield,landingError;public double sumSquared,maximum;public int samples;}
    static Vector2 Point(float[] p){return new Vector2(p[0],p[1]);}
    public static void Run(string game,string input,string output){
        var json=new JavaScriptSerializer{MaxJsonLength=16000000};
        var data=json.Deserialize<Evidence>(File.ReadAllText(input));
        var mirror=TeamArenaWorld.MirrorRules.Load(game);var bakko=StockBakkoRules.Load(game);var sirius=TeamArenaWorld.SunriseRules.Load(game);
        var sword=TeamArenaWorld.SwordRules.Load(game);var rules=mirror.Portal;
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var rows=new List<object>();int casts=0,expected=0,correct=0,exactEntries=0,exactExits=0,exactAreas=0,shields=0;double worstLanding=0,worstPath=0;
        foreach(var recording in data.recordings)foreach(var c in recording.cases){
            var start=Point(c.start);var room=new TeamArenaWorld(new[]{1,1,2,2},ids,new[]{start,new Vector2(16,5),new Vector2(18,4),new Vector2(20,-5)},
                Path.Combine(game,@"Battlerite\Maps"),recording.map,new Vector2(),bakko,240,.55,0,
                new[]{ArenaChampion.Zander,(ArenaChampion)c.partnerType,ArenaChampion.Bakko,ArenaChampion.Bakko},mirrorRules:mirror,sunriseRules:sirius,swordRules:sword,
                equippedRites:new int[][]{new[]{TeamArenaWorld.ShowdownRite},null,null,null});
            int tick=0;while(room.Match.Phase!=ArenaMatchPhase.Fighting && tick<3000)room.Advance(tick++);
            int release=-1,opened=-1,closed=-1;double placement=-1;
            var trips=new List<Passage>();var original=c.travelers.ToDictionary(t=>t.target.SequenceEqual(c.owner)?0:1);
            Func<int> frame=()=>c.release+room.Match.LastTick-release;
            room.PortalFrame+=(owner,target,type,update)=>{
                if(update)return;
                if(type==rules.Throw)release=room.Match.LastTick;
                if(type==rules.Area){opened=frame();placement=(room.Mirrors[0].Portal.Position-Point(c.position)).Length();}
                if(type==rules.Travel)trips.Add(new Passage{seat=target,entry=frame(),exit=-1});
            };
            room.PortalRemoved+=(seat,type)=>{
                if(type==rules.Area)closed=frame();
                if(type==rules.Travel)trips.Last(t=>t.seat==seat).exit=frame();
            };
            Action<int,Vector2,InputFlags> aim=(seat,delta,pressed)=>{
                var length=delta.Length();
                if(!room.Submit(seat,tick,new NativeTrainingInput{Actor=ids[seat],Ack=room.Match.LastTick,Pressed=pressed,
                    Direction=length>.0001f?delta.Normalized:new Vector2(1,0),AimLength=length,HasAimLength=true}))throw new InvalidDataException("Portal input refused");
            };
            room.Movement.AdvanceFlight(0,start,start,1);
            aim(0,Point(c.requested)-start,InputFlags.Ability4);
            for(int i=0;i<15 && release<0;i++)room.Advance(tick++);
            if(release<0)throw new InvalidDataException("Missing Q throw");
            for(int i=1;i<c.steps.Length;i++){
                int t=c.release+i;var step=c.steps[i];
                for(int seat=0;seat<2;seat++){
                    if(!room.InPortal(seat)){
                        var prev=c.steps[i-1];var xy=seat==0?prev.owner:prev.partner;
                        if(seat==0?step.ownerUnavailable:step.partnerUnavailable)xy=null;
                        var position=xy==null?new Vector2(30,10):Point(xy);
                        room.Movement.AdvanceFlight(seat,position,position,1);
                    }else if(original.ContainsKey(seat)){
                        var dest=original[seat].destinations.LastOrDefault(a=>a.tick<=t);
                        if(dest!=null)aim(seat,Point(dest.position)-room.PortalTrips[seat].Origin,0);
                    }
                }
                room.Advance(tick++,release/30.0+step.ms/1000.0);
                foreach(var trip in trips){
                    if(trip.exit==t)trip.shield=room.PortalShield(trip.seat);
                    Traveler truth;
                    if(!original.TryGetValue(trip.seat,out truth) || t<trip.entry || trip.exit>=0 && t>trip.exit)continue;
                    var pose=truth.trajectory.FirstOrDefault(p=>p.tick==t);
                    if(pose!=null){
                        var err=(new Vector2(pose.world.x,pose.world.y)-room.Movement.OriginForPeer(trip.seat)).Length();
                        trip.samples++;trip.sumSquared+=err*err;trip.maximum=Math.Max(trip.maximum,err);
                    }
                    if(t==trip.exit){
                        var last=truth.trajectory.Last().world;
                        trip.landingError=(new Vector2(last.x,last.y)-room.Movement.OriginForPeer(trip.seat)).Length();
                    }
                }
            }
            bool seats=trips.Select(p=>p.seat).SequenceEqual(c.travelers.Select(v=>v.target.SequenceEqual(c.owner)?0:1));
            if(seats)correct++;
            if(opened==c.opens && closed==c.closes && placement>=0 && placement<.025)exactAreas++;
            casts++;expected+=original.Count;
            var comparisons=new List<object>();
            foreach(var p in trips){
                Traveler v;original.TryGetValue(p.seat,out v);
                if(v!=null && v.start==p.entry)exactEntries++;
                if(v!=null && v.end==p.exit)exactExits++;
                if(v!=null && p.shield==rules.ShieldValue)shields++;
                worstLanding=Math.Max(worstLanding,p.landingError);worstPath=Math.Max(worstPath,p.maximum);
                comparisons.Add(new{p.seat,p.entry,p.exit,originalEntry=v==null?(int?)null:v.start,originalExit=v==null?(int?)null:v.end,p.shield,p.landingError,p.maximum,p.samples,
                    rms=p.samples==0?(double?)null:Math.Sqrt(p.sumSquared/p.samples)});
            }
            rows.Add(new{recording.recording,c.release,opened,c.opens,closed,c.closes,placement,seats,expectedTravelers=c.travelers.Length,trips=comparisons});
        }
        File.WriteAllText(output,json.Serialize(new{casts,expected,correctTravelerSequences=correct,exactEntries,exactExits,exactAreas,shields,worstLanding,worstPath,rows,
            scope="Original world clocks, previous published actor positions, unrelated untargetability and published destination samples are inputs. Private simulation chooses the entrants and drives their travel, landing and shield. Original illusion inputs are unavailable."}));
        Console.WriteLine("Portal: {0}/{1} traveler sequences; {2}/{3} exact entries and {4}/{3} exact exits.",correct,casts,exactEntries,expected,exactExits);
        if(casts<16 || expected<16 || correct!=casts || exactEntries!=expected || exactExits!=expected || exactAreas!=casts || shields!=expected || worstLanding>.25 || worstPath>.32)throw new InvalidDataException("Portal traveler comparison diverged");
    }
}
