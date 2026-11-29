using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using Gameplay;
using MathCore;

// Resolves attacks against one target. Cooperative Training shares a dummy;
// a duel binds a separate instance to each live opponent.
internal sealed class NativeVesperCombat
{
    sealed class Fork {
        public Vector2 Position, Direction;
        public int Armed, Expires;
    }
    sealed class Gate {
        public Vector2 Center, Normal;
        public int Armed, Expires, LastSide;
        public bool EnteredBetweenPosts;
    }
    sealed class Disc {
        public Caster Owner;
        public int Peer, Pulse;
        public Vector2 Position, Direction;
    }
    sealed class Caster {
        public int Actor, ChimeReady, UndertoneReady, StepReady, GateReady, EchoExpires, Marks, Expires;
        public int KnellAt=-1, KnellRetry, KnellHeading;
        public Fork Fork;
        public Gate Gate;
        public Vector2 EchoPosition;
    }
    sealed class Bolt {
        public Caster Caster;
        public int Peer, Launch;
        public Vector2 Position, Direction;
        public float Remaining;
        public bool Banked, FromEcho, Released, Discord;
    }
    readonly Dictionary<int,Caster> casters = new Dictionary<int,Caster>();
    readonly List<Bolt> bolts = new List<Bolt>();
    readonly List<Disc> discs = new List<Disc>();
    public readonly Queue<VesperCue> Cues = new Queue<VesperCue>();
    readonly Vector2 spawn;
    Vector2 target;
    public Vector2 DummyPosition { get { return target; } }
    readonly bool privateVesper;
    readonly float range, knellRange, stepRange;
    readonly int damage, knellDamage, cooldown, lifetime, stepCooldown, echoLife, recallDamage;
    int lastTick, immuneTick=-1;
    const int Frequency=30, ChimeWindup=12, KnellWindup=12, KnellRetryTicks=60, ForkWindup=8, ForkArm=9, ForkLife=105, ForkCooldown=150;
    const float BoltSpeed=24f, HitRadius=.65f, ForkRadius=.45f, ForkRange=5f, BankBonus=2f, BankCap=8f;
    public static readonly Vector2 TrainingStart = new Vector2(0f,0f);
    public static readonly Vector2 TrainingDummyPosition = new Vector2(0f,4f);
    int trainingHealth;
    Func<int> readOpponentHealth;
    Func<int,int,int> hitOpponent;
    Func<Vector2,Vector2> moveOpponent;
    public int Health { get { return readOpponentHealth==null ? trainingHealth : readOpponentHealth(); } }
    public Func<int,int> ActorForPeer { get; set; }
    public Func<int,Vector2> OriginForPeer { get; set; }
    public Func<int,Vector2,Vector2> DisplaceTo { get; set; }
    public Func<int,string,bool> HasRite { get; set; }
    public Action<int,int> GrantQuickstep { get; set; }
    public Func<int,int,bool> TrySpendEnergy { get; set; }
    public Action<int,int> GainEnergy { get; set; }
    public Func<int,bool> AliveForPeer { get; set; }
    public Func<int,bool> TargetImmuneAt { get; set; }
    // Distance to the first solid on this finite segment, or positive infinity.
    public Func<Vector2,Vector2,float,float> FirstWallDistance { get; set; }

    public NativeVesperCombat(string kitFile,bool vesper)
    {
        var kit = new JavaScriptSerializer().Deserialize<Dictionary<string,double>>(File.ReadAllText(kitFile));
        range=(float)kit["ChimeRange"]; knellRange=(float)kit["KnellRange"];
        damage=(int)kit["ChimeDamage"]; knellDamage=(int)kit["KnellDamage"];
        cooldown=(int)Math.Ceiling(Frequency*kit["ChimeCooldown"]);
        lifetime=(int)Math.Ceiling(Frequency*kit["ResonanceSeconds"]);
        stepRange=(float)kit["StepDistance"];
        stepCooldown=(int)Math.Ceiling(Frequency*kit["StepCooldown"]);
        echoLife=(int)Math.Ceiling(Frequency*kit["EchoSeconds"]);
        recallDamage=(int)kit["RecallDamage"];
        trainingHealth=60;
        privateVesper=vesper;
        ActorForPeer=peer=>vesper ? 200 : 22;
        OriginForPeer=peer=>vesper ? TrainingStart : new Vector2(-20f,-0.87f);
        target=spawn=vesper ? TrainingDummyPosition : new Vector2(-23f,2f);
    }

    public void BindOpponent(Vector2 position,Func<int> readHealth,Func<int,int,int> hit,Func<Vector2,Vector2> displace)
    {
        if(readHealth==null || hit==null || displace==null) throw new ArgumentNullException("opponent");
        if(casters.Count!=0) throw new InvalidOperationException("Bind an opponent before starting the round.");
        target=position;
        readOpponentHealth=readHealth;
        hitOpponent=hit;
        moveOpponent=displace;
    }

    int DamageTarget(int tick,int amount)
    {
        if(hitOpponent!=null) return hitOpponent(tick,amount);
        int lost=Math.Min(amount,trainingHealth);
        trainingHealth-=lost;
        return lost;
    }

    public void ResetDummy()
    {
        if(readOpponentHealth!=null) throw new InvalidOperationException("A duel round has its own champion vitals.");
        trainingHealth=60;
        bolts.Clear();
        discs.Clear();
        target=spawn;
        immuneTick=-1;
        foreach(var caster in casters.Values) {
            caster.Marks=0;
            caster.Expires=0;
            if(caster.KnellAt>=0) FailKnell(caster,lastTick);
            if(caster.Gate!=null) RebaseGate(caster.Gate,target);
            Cue(VesperCue.Action.DummyReset,caster,lastTick,0,target);
        }
    }

    public void Press(int peer, int tick, NativeTrainingInput input)
    {
        int actor=ActorForPeer(peer);
        if (input.Actor.Index!=actor || input.Actor.Generation!=1 || (AliveForPeer!=null && !AliveForPeer(peer))) return;
        Caster caster;
        if (!casters.TryGetValue(peer,out caster) || caster.Actor!=actor)
            casters[peer]=caster=new Caster{Actor=actor};
        if(tick>=caster.Expires) caster.Marks=0;
        if((input.Pressed & InputFlags.Interrupt)!=0) {
            bolts.RemoveAll(b=>b.Caster==caster && b.FromEcho && tick<b.Launch);
            if(caster.KnellAt>=0) FailKnell(caster,tick);
            return;
        }
        Vector2 origin=OriginForPeer(peer);
        float length=input.Direction.Length();
        bool aimed=length>=.001f && !float.IsInfinity(length);
        int heading=aimed ? VesperCue.Angle(input.Direction.X,input.Direction.Y) : 0;
        if((input.Pressed & InputFlags.Ability7)!=0) {
            if(caster.KnellAt>=0 || tick<caster.KnellRetry) return;
            if (!KnellTargetValid(peer,caster,tick)) {
                Console.WriteLine("Death Knell unprimed peer=" + peer + " marks=" + caster.Marks);
                Cue(VesperCue.Action.Unprimed,caster,tick,heading,origin);
            } else if(privateVesper) {
                caster.KnellHeading=VesperCue.Angle(target.X-origin.X,target.Y-origin.Y);
                caster.KnellAt=tick+KnellWindup;
                Cue(VesperCue.Action.Knell,caster,tick,caster.KnellHeading,origin);
                Console.WriteLine("Death Knell windup peer="+peer+" tick="+tick);
            } else {
                caster.Marks=0;
                DamageTarget(tick,knellDamage);
                Cue(VesperCue.Action.Knell,caster,tick,heading,origin);
                Console.WriteLine("Death Knell detonated peer=" + peer + " marks=0 hp=" + Health + " tick=" + tick);
            }
            return;
        }
        var direction=aimed ? input.Direction.Normalized : new Vector2(0f,0f);
        bool hasEcho=caster.EchoExpires>tick;
        bool aimPoint=aimed && input.AimLength>0f && input.AimLength<=100f;
        if(privateVesper && hasEcho && aimPoint && (input.Pressed & InputFlags.Ability1)!=0 &&
            tick>=caster.ChimeReady && (origin+direction*input.AimLength-caster.EchoPosition).Length()<=.65f) {
            caster.EchoExpires=0;
            caster.ChimeReady=tick+cooldown;
            bolts.Add(new Bolt{Caster=caster,Peer=peer,Position=caster.EchoPosition,FromEcho=true,Launch=tick+ChimeWindup});
            Vector2 toOwner=origin-caster.EchoPosition;
            Cue(VesperCue.Action.RingEcho,caster,tick,VesperCue.Angle(toOwner.X,toOwner.Y),caster.EchoPosition);
            Console.WriteLine("Echo reserved peer="+peer+" tick="+tick);
            return;
        }
        if(privateVesper && DisplaceTo!=null && (input.Pressed & InputFlags.Ability3)!=0 &&
            Step(peer,caster,tick,origin,direction,hasEcho,aimPoint?input.AimLength:0f)) return;
        if(!aimed || Health==0) return;
        bool discord=(input.Pressed & InputFlags.EXAbility1)!=0 ||
            ((input.Pressed & InputFlags.Ability2)!=0 && (input.Held & InputFlags.EX)!=0);
        if(privateVesper && discord) {
            if(tick>=caster.UndertoneReady && TrySpendEnergy!=null && TrySpendEnergy(peer,25)) {
                caster.UndertoneReady=tick+180;
                bolts.Add(new Bolt{Caster=caster,Peer=peer,Position=origin,Direction=direction,Discord=true,Remaining=7f,Launch=tick+9});
                Cue(VesperCue.Action.Discord,caster,tick,heading,origin);
                Console.WriteLine("Discord cast peer="+peer+" tick="+tick);
            }
            return;
        }
        if(privateVesper && (input.Pressed & InputFlags.Ability4)!=0 && aimPoint && tick>=caster.GateReady) {
            float reach=Math.Min(6f,input.AimLength);
            if(WallDistance(origin,direction,reach)>reach) {
                var gate=new Gate{Center=origin+direction*reach,Normal=direction,Armed=tick+11,Expires=tick+101};
                RebaseGate(gate,target);
                caster.Gate=gate;
                caster.GateReady=tick+210;
                Cue(VesperCue.Action.Tollgate,caster,tick,heading,gate.Center);
                Console.WriteLine("Tollgate placed peer="+peer+" center="+gate.Center+" tick="+tick);
            }
        }
        if(privateVesper && (input.Pressed & InputFlags.Ability2)!=0 && tick>=caster.UndertoneReady) {
            float lengthToFork=!input.HasAimLength && input.AimLength==0f ? 3f : input.AimLength;
            if(lengthToFork<0f || float.IsNaN(lengthToFork) || float.IsInfinity(lengthToFork)) return;
            float reach=Math.Min(ForkRange,lengthToFork);
            if(WallDistance(origin,direction,reach)>reach) {
                caster.Fork=new Fork{Position=origin+direction*reach,Direction=direction,
                    Armed=tick+ForkWindup+ForkArm,Expires=tick+ForkWindup+ForkLife};
                caster.UndertoneReady=tick+ForkCooldown;
                Cue(VesperCue.Action.Undertone,caster,tick,heading,caster.Fork.Position);
                Console.WriteLine("Undertone planted peer="+peer+" tick="+tick+" point="+caster.Fork.Position);
            }
        }
        if((input.Pressed & InputFlags.Ability1)==0 || tick<caster.ChimeReady) return;
        caster.ChimeReady=tick+cooldown;
        bolts.Add(new Bolt{Caster=caster,Peer=peer,Position=origin,Direction=direction,Remaining=range,Launch=tick+ChimeWindup});
        Cue(VesperCue.Action.Chime,caster,tick,heading,origin);
        Console.WriteLine("Chime cast peer=" + peer + " tick=" + tick);
    }

    bool KnellTargetValid(int peer,Caster caster,int tick)
    {
        if(caster.Marks!=3 || tick>=caster.Expires || Health<=0 || caster.Actor!=ActorForPeer(peer) ||
            (AliveForPeer!=null && !AliveForPeer(peer)) || tick==immuneTick || (TargetImmuneAt!=null && TargetImmuneAt(tick))) return false;
        var origin=OriginForPeer(peer);
        var path=target-origin;
        float distance=path.Length();
        return distance<=knellRange && (distance<.0001f || WallDistance(origin,path.Normalized,distance)>distance);
    }

    void FailKnell(Caster caster,int tick)
    {
        caster.KnellAt=-1;
        caster.KnellRetry=tick+KnellRetryTicks;
        Cue(VesperCue.Action.KnellFailed,caster,tick,caster.KnellHeading,target);
        Console.WriteLine("Death Knell failed actor="+caster.Actor+" marks="+caster.Marks+" retry="+caster.KnellRetry+" tick="+tick);
    }

    bool Step(int peer,Caster caster,int tick,Vector2 origin,Vector2 direction,bool hasEcho,float aimLength)
    {
        bool returning=hasEcho && HasRite!=null && HasRite(peer,"Aftertone");
        float distance;
        if(returning) {
            Vector2 delta=caster.EchoPosition-origin;
            distance=delta.Length();
            if(distance>stepRange+.001f || distance<.001f) return true;
            direction=delta.Normalized;
        } else {
            if(tick<caster.StepReady || !(aimLength>0f && aimLength<=100f)) return false;
            distance=Math.Min(stepRange,aimLength);
        }
        float travel=Math.Min(distance,WallDistance(origin,direction,distance));
        if(!returning && travel<.001f) return true;
        Vector2 requested=origin+direction*travel;
        Vector2 end=DisplaceTo(peer,requested);
        int heading=VesperCue.Angle(direction.X,direction.Y);
        if(returning) {
            caster.EchoExpires=0;
            Cue(VesperCue.Action.Backbeat,caster,tick,heading,caster.EchoPosition);
            var path=end-origin;
            distance=path.Length();
            if(distance>.001f && Health>0 && Contact(origin,path.Normalized,distance,target,HitRadius)<=distance)
                DamageWithMark("Backbeat",peer,caster,tick,heading,recallDamage,true);
        } else if((end-origin).Length()>=.001f) {
            caster.StepReady=tick+stepCooldown;
            caster.EchoPosition=origin;
            caster.EchoExpires=tick+echoLife;
            if(HasRite!=null && HasRite(peer,"Quickstep") && GrantQuickstep!=null)
                GrantQuickstep(peer,tick+75);
            Cue(VesperCue.Action.EchoStep,caster,tick,heading,origin,HasRite!=null && HasRite(peer,"Aftertone") ? 1 : 0);
        }
        Console.WriteLine((returning?"Backbeat":"Echo Step")+" peer="+peer+" end="+end+" tick="+tick);
        return true;
    }

    float WallDistance(Vector2 start,Vector2 direction,float step)
    {
        if(FirstWallDistance==null) return float.PositiveInfinity;
        float wall=FirstWallDistance(start,direction,step);
        return wall>=0f && wall<=step ? wall : float.PositiveInfinity;
    }

    static float Dot(Vector2 a,Vector2 b) { return a.X*b.X+a.Y*b.Y; }
    static int Side(float d) { return d>.0001f ? 1 : d<-.0001f ? -1 : 0; }
    static bool WithinPosts(Gate gate,Vector2 point)
    {
        Vector2 delta=point-gate.Center;
        return Math.Abs(delta.X*gate.Normal.Y-delta.Y*gate.Normal.X)<=1.5f;
    }
    static void RebaseGate(Gate gate,Vector2 point)
    {
        gate.LastSide=Side(Dot(point-gate.Center,gate.Normal));
        gate.EnteredBetweenPosts=false;
    }

    static bool Crossed(Gate gate,Vector2 from,Vector2 to)
    {
        float before=Dot(from-gate.Center,gate.Normal);
        float after=Dot(to-gate.Center,gate.Normal);
        int start=Side(before), finish=Side(after);
        if(finish==0) {
            if(start!=0) {
                gate.LastSide=start;
                gate.EnteredBetweenPosts=WithinPosts(gate,to);
            } else if(!WithinPosts(gate,to)) gate.EnteredBetweenPosts=false;
            return false;
        }
        bool crossed=false;
        if(start!=0 && start!=finish) {
            float fraction=before/(before-after);
            crossed=WithinPosts(gate,from+(to-from)*fraction);
        } else if(start==0 && gate.LastSide!=0 && gate.LastSide!=finish)
            crossed=gate.EnteredBetweenPosts && WithinPosts(gate,from);
        gate.LastSide=finish;
        gate.EnteredBetweenPosts=false;
        return crossed;
    }

    // Resolve a forced movement against this world's target, then test its
    // actual path against the caster's gates after collision and displacement.
    public void MoveDummyTo(Vector2 destination,int tick,bool blink,bool invulnerable)
    {
        if(Health<=0 || float.IsNaN(destination.X) || float.IsNaN(destination.Y) ||
            float.IsInfinity(destination.X) || float.IsInfinity(destination.Y)) return;
        Vector2 from=target;
        var movement=destination-from;
        float distance=movement.Length();
        if(distance<.00001f || float.IsInfinity(distance)) return;
        var direction=movement.Normalized;
        float travel=blink ? distance : Math.Min(distance,WallDistance(from,direction,distance));
        var end=from+direction*travel;
        ObserveTargetPosition(moveOpponent==null ? end : moveOpponent(end),tick,blink,invulnerable);
    }

    public void ObserveTargetPosition(Vector2 position,int tick,bool blink=false,bool invulnerable=false)
    {
        if(invulnerable) immuneTick=tick;
        Vector2 from=target;
        if((position-from).Length()<.00001f) return;
        target=position;
        var direction=(target-from).Normalized;
        var crossed=new List<KeyValuePair<int,Caster>>();
        foreach(var entry in casters) {
            var caster=entry.Value;
            var gate=caster.Gate;
            if(gate==null) continue;
            if(blink || invulnerable || tick<gate.Armed || tick>=gate.Expires || Health==0) {
                RebaseGate(gate,target);
                continue;
            }
            if(Crossed(gate,from,target)) crossed.Add(entry);
        }
        // A long movement can cross several owners' gates. Resolve nearest first,
        // then by entity ID for a simultaneous crossing at the same location.
        crossed.Sort(delegate(KeyValuePair<int,Caster> a,KeyValuePair<int,Caster> b) {
            float da=CrossingFraction(a.Value.Gate,from,target);
            float db=CrossingFraction(b.Value.Gate,from,target);
            int order=da.CompareTo(db);
            return order!=0 ? order : a.Value.Actor.CompareTo(b.Value.Actor);
        });
        foreach(var entry in crossed) {
            if(Health==0) break;
            var caster=entry.Value;
            var gate=caster.Gate;
            caster.Gate=null;
            Cue(VesperCue.Action.GateSpent,caster,tick,VesperCue.Angle(gate.Normal.X,gate.Normal.Y),gate.Center);
            DamageWithMark("Tollgate",entry.Key,caster,tick,VesperCue.Angle(direction.X,direction.Y),6);
        }
    }

    static float CrossingFraction(Gate gate,Vector2 from,Vector2 to)
    {
        float a=Dot(from-gate.Center,gate.Normal), b=Dot(to-gate.Center,gate.Normal);
        return a==b ? 0f : a/(a-b);
    }

    // First entry into a circle, even when both endpoints lie outside it.
    static float Contact(Vector2 start,Vector2 direction,float step,Vector2 center,float radius)
    {
        Vector2 offset=center-start;
        float distSquared=offset.X*offset.X+offset.Y*offset.Y;
        if(distSquared<=radius*radius) return 0f;
        float along=offset.X*direction.X+offset.Y*direction.Y;
        if(along<0f) return float.PositiveInfinity;
        float discriminant=radius*radius-(distSquared-along*along);
        if(discriminant<0f) return float.PositiveInfinity;
        float entry=along-(float)Math.Sqrt(discriminant);
        return entry<=step ? Math.Max(0f,entry) : float.PositiveInfinity;
    }

    public void Advance(int tick)
    {
        AdvanceProjectiles(tick);
        ReleaseKnells(tick);
    }

    public void AdvanceProjectiles(int tick)
    {
        lastTick=tick;
        foreach(var caster in casters.Values) {
            if(caster.Fork!=null && tick>=caster.Fork.Expires) caster.Fork=null;
            if(caster.Gate!=null && tick>=caster.Gate.Expires) caster.Gate=null;
            if(tick>=caster.Expires) caster.Marks=0;
        }
        // Earlier accepted shots have priority on a fork if two arrive together.
        for(int i=0;i<bolts.Count;) {
            var bolt=bolts[i];
            if(casters[bolt.Peer]!=bolt.Caster || ActorForPeer(bolt.Peer)!=bolt.Caster.Actor) bolts.RemoveAt(i);
            else if(tick<bolt.Launch || !StepBolt(bolt,tick)) i++;
            else bolts.RemoveAt(i);
        }
        for(int i=0;i<discs.Count;) {
            var disc=discs[i];
            if(tick<disc.Pulse) { i++; continue; }
            discs.RemoveAt(i);
            if(casters[disc.Peer]!=disc.Owner || ActorForPeer(disc.Peer)!=disc.Owner.Actor) continue;
            var offset=target-disc.Position;
            float distance=offset.Length();
            var direction=distance>.001f ? offset.Normalized : disc.Direction;
            Cue(VesperCue.Action.DiscordPulse,disc.Owner,tick,VesperCue.Angle(direction.X,direction.Y),disc.Position);
            if(Health>0 && distance<=1.25f)
                MoveDummyTo(target+direction*1.5f,tick,false,false);
        }
    }

    public void ReleaseKnells(int tick)
    {
        foreach(var entry in casters) {
            var caster=entry.Value;
            bool survived=Health>0 && (AliveForPeer==null || AliveForPeer(entry.Key));
            if(!survived) caster.Marks=0;
            if(caster.KnellAt<0 || (survived && tick<caster.KnellAt)) continue;
            if(!KnellTargetValid(entry.Key,caster,tick)) {
                FailKnell(caster,tick);
                continue;
            }
            caster.KnellAt=-1;
            caster.Marks=0;
            caster.Expires=0;
            var path=target-OriginForPeer(entry.Key);
            DamageTarget(tick,knellDamage);
            Cue(VesperCue.Action.KnellRelease,caster,tick,VesperCue.Angle(path.X,path.Y),target);
            Console.WriteLine("Death Knell detonated peer="+entry.Key+" marks=0 hp="+Health+" tick="+tick);
        }
    }

    bool StepBolt(Bolt bolt,int tick)
    {
        if(bolt.FromEcho && !bolt.Released) {
            var path=OriginForPeer(bolt.Peer)-bolt.Position;
            bolt.Remaining=Math.Min(range,path.Length());
            if(bolt.Remaining<.001f) return true;
            bolt.Direction=path.Normalized;
            bolt.Released=true;
            Cue(VesperCue.Action.EchoRelease,bolt.Caster,tick,VesperCue.Angle(path.X,path.Y),bolt.Position);
        }
        float budget=BoltSpeed/Frequency;
        while(budget>0f && bolt.Remaining>0f) {
            float step=Math.Min(budget,bolt.Remaining);
            float wall=WallDistance(bolt.Position,bolt.Direction,step);
            float hit=Health>0 ? Contact(bolt.Position,bolt.Direction,step,target,HitRadius) : float.PositiveInfinity;
            Fork fork=bolt.Caster.Fork;
            float bend=!bolt.Banked && !bolt.FromEcho && !bolt.Discord && fork!=null && tick>=fork.Armed
                ? Contact(bolt.Position,bolt.Direction,step,fork.Position,ForkRadius) : float.PositiveInfinity;
            if(bend<=step && FirstWallDistance!=null) {
                // A grazing bolt can reach the rim from the far side of a thin wall.
                // Require a clear path across that last gap to the fork itself.
                var contact=bolt.Position+bolt.Direction*bend;
                var gap=fork.Position-contact;
                float distance=gap.Length();
                if(distance>0f && WallDistance(contact,gap.Normalized,distance)<=distance)
                    bend=float.PositiveInfinity;
            }
            // A wall wins ties with any object. A target on the fork absorbs the incoming note.
            if(wall<=step && wall<=Math.Min(hit,bend)) break;
            if(hit<=step && hit<=bend) {
                int heading=VesperCue.Angle(bolt.Direction.X,bolt.Direction.Y);
                if(bolt.Discord) {
                    int lost=DamageTarget(tick,12);
                    var caster=bolt.Caster;
                    if(lost>0 && caster.Marks>0) {
                        caster.Marks--;
                        Vector2 impact=bolt.Position+bolt.Direction*hit;
                        discs.Add(new Disc{Owner=caster,Peer=bolt.Peer,Position=impact,Direction=bolt.Direction,Pulse=tick+18});
                        Cue(VesperCue.Action.DiscordDisc,caster,tick,heading,impact);
                    }
                    Console.WriteLine("Discord hit peer="+bolt.Peer+" marks="+caster.Marks+" hp="+Health+" tick="+tick);
                } else {
                    DamageWithMark(bolt.FromEcho?"Ring the Echo":"Chime",bolt.Peer,bolt.Caster,tick,heading,damage,true);
                }
                return true;
            }
            if(bend<=step) {
                bolt.Caster.Fork=null;
                bolt.Banked=true;
                budget-=bend;
                bolt.Remaining=Math.Min(BankCap,bolt.Remaining-bend+BankBonus);
                bolt.Position=fork.Position;
                bolt.Direction=fork.Direction;
                Cue(VesperCue.Action.ForkSpent,bolt.Caster,tick,VesperCue.Angle(fork.Direction.X,fork.Direction.Y),fork.Position);
                Console.WriteLine("Undertone banked peer="+bolt.Peer+" tick="+tick);
            } else {
                bolt.Remaining-=step;
                budget-=step;
                bolt.Position+=bolt.Direction*step;
            }
        }
        if(budget==0f && bolt.Remaining>0f) return false;
        Console.WriteLine((bolt.Discord?"Discord":bolt.FromEcho?"Ring the Echo":"Chime")+" miss peer="+bolt.Peer+" tick="+tick);
        return true;
    }

    void DamageWithMark(string ability,int peer,Caster caster,int tick,int heading,int amount,bool gainEnergy=false)
    {
        int lost=DamageTarget(tick,amount);
        if(lost==0) {
            Console.WriteLine(ability+" absorbed peer="+peer+" hp="+Health+" tick="+tick);
            return;
        }
        caster.Marks=Math.Min(3,1+(tick<caster.Expires ? caster.Marks : 0));
        caster.Expires=tick+lifetime+(HasRite!=null && HasRite(peer,"Long Memory") ? 60 : 0);
        if(gainEnergy && GainEnergy!=null) GainEnergy(peer,8);
        Cue(VesperCue.Action.Mark,caster,tick,heading,target);
        Console.WriteLine(ability+" hit peer="+peer+" marks="+caster.Marks+" hp="+Health+" tick="+tick);
    }

    void Cue(VesperCue.Action kind,Caster caster,int tick,int heading,Vector2 point,int flags=0)
    {
        if(!privateVesper) return;
        Cues.Enqueue(new VesperCue{Kind=kind,Actor=caster.Actor,Tick=tick,Heading=heading,Marks=caster.Marks,
            X=point.X,Y=point.Y,Flags=flags,DurationTicks=caster.Marks>0 ? Math.Max(0,caster.Expires-tick) : 0});
    }
}
