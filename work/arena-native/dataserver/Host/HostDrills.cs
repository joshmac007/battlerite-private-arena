// Live isolated drills (DATAHOST_DRILLS=<schedule.txt>, written by mixed-test/drill_schedule.py from the offline drill plan).
//
// The schedule is shared with the scripted observers (-mixedDrillPlan): drill k starts at age start_k after the
// fight start + Settle. At that tick the host stages the drill in the sim: every live object and buff is removed,
// every champion is rebuilt from data (fresh cooldowns, vitals and the drill's battlerites for the caster) at its
// drill goal (unused seats are parked away from the lanes), facing the drill's face direction, and the drill's
// preconditions are seeded (energy, Rage, health, buffs on a target). The inputs themselves come from the real
// clients. Deaths do not end the round while drills run (the sim-backed ArenaMatch asks IsAlive, see DataHostHook).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DataHost.Sim;
using MathCore;

namespace DataHost.Host
{
    sealed partial class HostSim
    {
        public const int DrillSettle=30;
        int[] seedTypes,seedTeams,seedIndex;
        public sealed class DrillSeat{public int Seat;public string Role;public Vector2 Goal,Face;public string[] Rites=new string[0];}
        public sealed class Drill{public int K,Start,Window;public string Id;public readonly List<DrillSeat> Seats=new List<DrillSeat>();public readonly List<string> Pre=new List<string>();}
        public List<Drill> Drills;
        int nextDrill;
        public bool DrillMode{get{return Drills!=null;}}
        public bool DrillsDone;
        static readonly Vector2[] Parked={new Vector2(-8,-9),new Vector2(8,-9),new Vector2(-8,9),new Vector2(8,9),new Vector2(0,-10),new Vector2(0,10)};

        // The caster's battlerites for the whole session (every drill in one schedule shares them; drill_schedule.py --loadout).
        public int[] SessionRites(){
            if(Drills==null || Drills.Count==0)return null;
            var row=Drills[0].Seats.FirstOrDefault(x=>x.Role=="caster");if(row==null)return null;
            var l=new List<int>();foreach(var r in row.Rites){var t=Sim.Data.Catalog.Find(r);if(t!=null)l.Add(t.Id);}
            return l.ToArray();
        }
        public void LoadDrills(string path)
        {
            var list=new List<Drill>();var ic=CultureInfo.InvariantCulture;
            foreach(var line in File.ReadAllLines(path)){
                var f=line.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);if(f.Length<2)continue;
                int k=int.Parse(f[1]);
                if(f[0]=="drill"){list.Add(new Drill{K=k,Id=f[2],Start=int.Parse(f[3]),Window=int.Parse(f[4])});continue;}
                var d=list[k];
                if(f[0]=="seat")d.Seats.Add(new DrillSeat{Seat=int.Parse(f[2]),Role=f[3],Goal=new Vector2(float.Parse(f[4],ic),float.Parse(f[5],ic)),Face=new Vector2(float.Parse(f[6],ic),float.Parse(f[7],ic)),
                    Rites=f[9]=="-"?new string[0]:f[9].Split(',')});
                else if(f[0]=="pre")d.Pre.Add(f[2]);
            }
            Drills=list;
            log("{\"event\":\"drills-loaded\",\"file\":"+HostMirror.Json(path)+",\"drills\":"+list.Count+"}");
        }

        // Called every fighting tick before Step with the age since fight start + settle.
        public void DrillTick(int age,int tick,int ms)
        {
            if(Drills==null)return;
            if(Drills.Count>0){var last=Drills[Drills.Count-1];if(age>=last.Start+last.Window+30 && !DrillsDone){DrillsDone=true;log("{\"event\":\"drills-done\",\"tick\":"+tick+"}");}}
            for(int q=0;q<timedPre.Count;q++)if(timedPre[q].Key<=tick){var tp=timedPre[q].Value;timedPre.RemoveAt(q--);
                try{Sim.BeginFrame(tick,ms);ApplyPre(tp.Item1,tp.Item2,tp.Item3,tick);log("{\"event\":\"drill-timed-pre\",\"tick\":"+tick+",\"pre\":"+HostMirror.Json(tp.Item2)+"}");}
                catch(Exception ex){log("{\"event\":\"drill-timed-pre-failed\",\"error\":"+HostMirror.Json(ex.Message)+"}");}}
            while(nextDrill<Drills.Count && Drills[nextDrill].Start<=age){
                var d=Drills[nextDrill++];
                if(d.Start==age)try{Stage(d,tick,ms);}catch(Exception ex){log("{\"event\":\"drill-stage-failed\",\"drill\":"+HostMirror.Json(d.Id)+",\"error\":"+HostMirror.Json(ex.ToString())+"}");}
            }
        }

        void Stage(Drill d,int tick,int ms)
        {
            // Same champion entities for the whole session (rebuilding them desynced the client's ability table: it then
            // predicted only M1). MatchSim.ResetRound clears objects, buffs, displacements, orbs and recast windows and resets
            // vitals, cooldowns and charges in place; the caster's battlerites are the session loadout (one session per loadout).
            Sim.BeginFrame(tick,ms);
            var counts=Sim.Champions.ToDictionary(c=>c.Seat,c=>c.Fields.AbilityCastCount);
            var positions=new Dictionary<int,Vector2>();
            for(int seat=0;seat<seats;seat++){var row=d.Seats.FirstOrDefault(x=>x.Seat==seat);positions[seat]=row!=null?row.Goal:Parked[seat%Parked.Length];}
            Sim.ResetRound(positions);
            var built=new Dictionary<string,SimChampion>();
            foreach(var c in Sim.Champions){
                int n;if(counts.TryGetValue(c.Seat,out n))c.Cast.SetCastCount(n);   // AbilityCastCount stays monotonic for the client
                var row=d.Seats.FirstOrDefault(x=>x.Seat==c.Seat);
                if(row!=null && (row.Face.X!=0 || row.Face.Y!=0))c.Aim=row.Face;
                if(row!=null)built[row.Role]=c;
            }
            timedPre.Clear();
            foreach(var p0 in d.Pre){
                // at:<age>:<pre>: applied <age> ticks after the drill start (ServerInterruptCounter drills: a stun that lands mid-windup,
                // or right after the client predicted a cast so the server refuses it)
                if(p0.StartsWith("at:")){var bits=p0.Split(new[]{':'},3);int at;if(bits.Length==3 && int.TryParse(bits[1],out at)){timedPre.Add(new KeyValuePair<int,Tuple<Drill,string,Dictionary<string,SimChampion>>>(tick+at,Tuple.Create(d,bits[2],built)));continue;}}
                ApplyPre(d,p0,built,tick);
            }
            log("{\"event\":\"drill-start\",\"k\":"+d.K+",\"drill\":"+HostMirror.Json(d.Id)+",\"tick\":"+tick+",\"window\":"+d.Window+"}");
        }
        readonly List<KeyValuePair<int,Tuple<Drill,string,Dictionary<string,SimChampion>>>> timedPre=new List<KeyValuePair<int,Tuple<Drill,string,Dictionary<string,SimChampion>>>>();
        void ApplyPre(Drill d,string p,Dictionary<string,SimChampion> built,int tick)
        {
            {
                // energy:caster=25  rage:caster=10  health:ally=20  buff:enemy:Static=6
                // charged:caster[=1]: the charged ability (Sirius Crescent Strike) ready or not (DrillPre prints value 0 without "=0")
                if(p.StartsWith("charged:")){
                    SimChampion cw;var who0=p.Substring(8).Split('=');
                    if(built.TryGetValue(who0[0],out cw) && cw.Cast.Charged!=null)cw.Cast.SetChargedReady(tick,who0.Length>1 && who0[1]!="0");
                    else Gap("drill:chargedNotApplied");
                    return;
                }
                var kv=p.Split('=');if(kv.Length!=2)return;
                var lhs=kv[0].Split(':');double v;if(!double.TryParse(kv[1],NumberStyles.Float,CultureInfo.InvariantCulture,out v))return;
                if(lhs[0]=="buff" && lhs.Length==3){
                    SimChampion tgt;if(!built.TryGetValue(lhs[1],out tgt))return;
                    var bt=Sim.Data.Catalog.Find(lhs[2]);SimChampion caster;built.TryGetValue("caster",out caster);
                    // Source ability: retail buffs always carry the AbilityType that applied them (never 0); use the drill's
                    // tested ability for a precondition buff.
                    int srcAbility=0;var parts=d.Id.Split('.');if(parts.Length>1){var at=Sim.Data.Catalog.Find(parts[1]);if(at!=null)srcAbility=at.Id;}
                    if(bt==null || Sim.ApplyExternalBuff(tgt,bt.Id,v,caster,srcAbility)==null)Gap("drill:buffNotApplied:"+lhs[2]);
                    return;
                }
                SimChampion who;if(lhs.Length<2 || !built.TryGetValue(lhs[1],out who))return;
                if(lhs[0]=="energy")who.V.Energy=v;
                else if(lhs[0]=="rage")who.V.Rage=(int)v;
                else if(lhs[0]=="health")who.V.Health=v<0?who.V.MaxHealth+v:v;   // negative = MaxHealth + v (Matrix: self-heal drills start at MaxHealth - 60)
                else Gap("drill:unknownPrecondition:"+lhs[0]);
            }
        }
        readonly Dictionary<string,int> hostGaps=new Dictionary<string,int>();
        void Gap(string k){int n;hostGaps.TryGetValue(k,out n);hostGaps[k]=n+1;log("{\"event\":\"drill-gap\",\"gap\":"+HostMirror.Json(k)+"}");}
    }
}
