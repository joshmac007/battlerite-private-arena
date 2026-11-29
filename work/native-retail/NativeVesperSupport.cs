using System;
using System.Collections.Generic;
using Gameplay;
using MathCore;

// Positions and rite selection come from the server-owned player slots.
// Training champions share a team by default. Timers are evaluated at 30 Hz.
internal sealed class NativeVesperSupport
{
    public const int MaxHealth=190, MaxEnergy=100;
    const float GuardRange=7f, PulseStep=12f/30f, PulseRadius=.30f;
    sealed class Guard
    {
        public int Selected, Members, Opens, Expires;
        public bool Linked, Active;
    }
    sealed class Bell
    {
        public int Charge, Expires;
        public Vector2 Point;
        public Vector2[] Previous;
    }
    sealed class Pulse
    {
        public Vector2 Origin, Direction;
        public float Length, Distance;
        public int Launch, Healed, Charge;
        public bool Returning;
    }
    sealed class Player
    {
        public double Health=MaxHealth;
        public double Overkill;
        public int EnergyAtDeath;
        public double RecoveryCeiling;
        public int Capacity=MaxHealth, Energy, GuardReady, PulseReady;
        public Guard Guard;
        public Bell Bell;
        public Pulse Pulse;
    }
    readonly NativeVesperPlayers players;
    readonly Player[] team;
    readonly double recoveryWindow;
    int lastTick=-1;
    public readonly Queue<VesperCue> Cues=new Queue<VesperCue>();
    public Func<int,int,bool> AreAllies {get;set;}

    public NativeVesperSupport(NativeVesperPlayers players,int[] maximumHealth=null)
        :this(players,maximumHealth,double.PositiveInfinity){}
    public NativeVesperSupport(NativeVesperPlayers players,int[] maximumHealth,double recoveryWindow)
    {
        this.players=players;
        if(!(recoveryWindow>=0))throw new ArgumentOutOfRangeException("recoveryWindow");
        this.recoveryWindow=recoveryWindow;
        AreAllies=(owner,other)=>true;
        team=new Player[players.Count];
        if(maximumHealth!=null && maximumHealth.Length!=team.Length) throw new ArgumentException("One health capacity per champion required.");
        for(int i=0;i<team.Length;i++) {
            int capacity=maximumHealth==null?MaxHealth:maximumHealth[i];
            if(capacity<=0) throw new ArgumentOutOfRangeException("maximumHealth");
            team[i]=new Player{Health=capacity,Capacity=capacity,RecoveryCeiling=capacity};
        }
    }
    bool Friendly(int owner,int other) {return owner==other || AreAllies(owner,other);}
    public double HealthForPeer(int peer) { return team[peer].Health; }
    // The retail actor keeps its signed final health and energy on the wire after a KO.
    // Health's 15-bit network field has a lower bound of -100.
    public double SnapshotHealth(int peer) {return Math.Max(-100,team[peer].Health-team[peer].Overkill);}
    public int SnapshotEnergy(int peer) {return team[peer].Health==0?team[peer].EnergyAtDeath:team[peer].Energy;}
    public double RecoveryForPeer(int peer) {return team[peer].RecoveryCeiling;}
    public int MaxHealthForPeer(int peer) { return team[peer].Capacity; }
    public int EnergyForPeer(int peer) { return team[peer].Energy; }
    public bool TrySpendEnergy(int peer,int amount)
    {
        var p=team[peer];
        if(amount<0 || p.Health==0 || amount>p.Energy) return false;
        p.Energy-=amount;
        return true;
    }
    public void GainEnergy(int peer,int amount)
    {
        var p=team[peer];
        if(p.Health>0 && amount>0) p.Energy+=Math.Min(amount,MaxEnergy-p.Energy);
    }

    int GuardTarget(int peer,NativeTrainingInput input)
    {
        if((input.Held&InputFlags.SelfCast)!=0 || input.Hover.Index==0) return peer;
        if(input.Hover.Generation==1)
            for(int i=0;i<team.Length;i++)
                if(input.Hover.Index==players.ActorForPeer(i) && Friendly(peer,i)) return i;
        return -1;
    }

    public void Press(int peer,int tick,NativeTrainingInput input)
    {
        if(input.Actor.Index!=players.ActorForPeer(peer) || input.Actor.Generation!=1 || team[peer].Health==0) return;
        var p=team[peer];
        if((input.Pressed&InputFlags.Interrupt)!=0) {
            if(p.Guard!=null && !p.Guard.Active && tick<p.Guard.Opens) p.Guard=null;
            if(p.Pulse!=null && tick<p.Pulse.Launch) p.Pulse=null;
            return;
        }
        bool hush=(input.Pressed&InputFlags.Ability5)!=0;
        bool sanctuary=(input.Pressed&InputFlags.EXAbility2)!=0 || (hush && (input.Held&InputFlags.EX)!=0);
        if((sanctuary || hush) && tick>=p.GuardReady) {
            int selected=GuardTarget(peer,input);
            if(selected>=0 && team[selected].Health>0 &&
               (players.OriginForPeer(peer)-players.OriginForPeer(selected)).Length()<=GuardRange &&
               (!sanctuary || TrySpendEnergy(peer,25))) {
                p.Guard=new Guard{Selected=selected,Linked=sanctuary,Opens=tick+5,Expires=tick+47};
                p.GuardReady=tick+240;
                Emit(sanctuary ? VesperCue.Action.Sanctuary : VesperCue.Action.Hush,peer,tick,
                    players.OriginForPeer(selected),selected,47);
            }
        }
        if((input.Pressed&InputFlags.Ability6)==0 || tick<p.PulseReady) return;
        float magnitude=input.Direction.Length();
        if(!(magnitude>.001f) || float.IsInfinity(magnitude) || !(input.AimLength>.001f) || float.IsInfinity(input.AimLength)) return;
        Vector2 origin=players.OriginForPeer(peer), direction=input.Direction.Normalized;
        float length=Math.Min(7f,input.AimLength);
        length=Math.Min(length,players.WallDistance(origin,direction,length));
        if(length<=.001f || !TrySpendEnergy(peer,25)) return;
        p.Pulse=new Pulse{Origin=origin,Direction=direction,Length=length,Launch=tick+6};
        p.PulseReady=tick+180;
        Emit(VesperCue.Action.Canticle,peer,tick,origin+direction*length,-1,
            6+(int)Math.Ceiling(2*length/PulseStep),VesperCue.Angle(direction.X,direction.Y));
    }

    void OpenGuards(int tick)
    {
        for(int owner=0;owner<team.Length;owner++) {
            var p=team[owner]; var guard=p.Guard;
            if(guard==null) continue;
            if(tick>=guard.Expires || p.Health==0 || (!guard.Active && team[guard.Selected].Health==0)) {p.Guard=null;continue;}
            if(guard.Active || tick<guard.Opens) continue;
            Vector2 center=players.OriginForPeer(guard.Selected);
            if((players.OriginForPeer(owner)-center).Length()>GuardRange) {p.Guard=null;continue;}
            guard.Active=true;
            guard.Members=1<<guard.Selected;
            if(!guard.Linked) continue;
            int other=-1;
            float best=3f;
            for(int i=0;i<team.Length;i++) {
                if(i==guard.Selected || team[i].Health==0 || !Friendly(owner,i)) continue;
                float d=(players.OriginForPeer(i)-center).Length();
                if(d<best || (d==best && other<0)) {best=d;other=i;}
            }
            if(other>=0) guard.Members|=1<<other;
        }
    }

    public Func<int,int,int,int> MitigateDirect { get; set; }
    public Func<int,int,int,int,int> MitigateFromPeer { get; set; }
    public Func<int,int,double,double> AbsorbDamage {get;set;}
    public Func<int,double,double> OutgoingHitDamage {get;set;}
    public event Action<int,int> Died;
    public event Action<int,int> DirectHealthLost;
    public event Action<int,int,double> HealthLost;
    public event Action<int,double,int> HealthRestored;
    // Returns actual health lost. Periodic/environmental damage passes through a guard.
    public double Hit(int peer,int tick,int damage,bool directEnemy)
    {
        return Hit(peer,tick,damage,directEnemy,-1);
    }
    public double Hit(int peer,int tick,int damage,bool directEnemy,int source)
    {
        return Hit(peer,tick,(double)damage,directEnemy,source);
    }
    public double Hit(int peer,int tick,double damage,bool directEnemy,int source)
    {
        var struck=team[peer];
        if(!(damage>0) || double.IsInfinity(damage) || struck.Health==0) return 0;
        if(source>=0 && OutgoingHitDamage!=null)damage=OutgoingHitDamage(source,damage);
        // Existing guards subtract whole points or block the entire hit. Preserve the sub-point remainder.
        int incoming=checked((int)Math.Ceiling(damage)),remaining=incoming;
        if(directEnemy && MitigateDirect!=null) remaining=MitigateDirect(peer,tick,remaining);
        if(directEnemy && MitigateFromPeer!=null) remaining=MitigateFromPeer(peer,source,tick,remaining);
        damage-=incoming-remaining;
        if(damage<=0) return 0;
        OpenGuards(tick);
        int owner=-1;
        if(directEnemy) for(int i=0;i<team.Length;i++) {
            var g=team[i].Guard;
            if(g!=null && g.Active && (g.Members&(1<<peer))!=0 &&
               (owner<0 || g.Opens<team[owner].Guard.Opens)) owner=i;
        }
        if(owner>=0) {
            var p=team[owner];
            double absorbed=Math.Min(damage,p.Guard.Linked ? 20 : 16);
            damage-=absorbed;
            p.Guard=null;
            var bell=new Bell{Charge=(int)Math.Min(10,absorbed),Expires=tick+90,
                Point=players.OriginForPeer(peer),Previous=new Vector2[team.Length]};
            for(int i=0;i<team.Length;i++) bell.Previous[i]=players.OriginForPeer(i);
            p.Bell=bell;
            Emit(VesperCue.Action.BellDrop,owner,tick,bell.Point,peer,90);
        }
        return LoseHealth(peer,tick,damage,directEnemy,source);
    }

    public double PeriodicHit(int peer,int tick,double damage,int source,bool reducesRecovery=false)
    {
        if(!(damage>0) || double.IsInfinity(damage) || team[peer].Health==0)return 0;
        OpenGuards(tick);
        return LoseHealth(peer,tick,damage,false,source,reducesRecovery);
    }

    double LoseHealth(int peer,int tick,double damage,bool directEnemy,int source,bool reducesRecovery=false)
    {
        var struck=team[peer];
        if(AbsorbDamage!=null) damage=AbsorbDamage(peer,tick,damage);
        double lost=Math.Min(struck.Health,damage);
        if(lost==struck.Health){
            struck.Overkill=damage-lost;
            struck.EnergyAtDeath=struck.Energy;
        }
        struck.Health-=lost;
        struck.RecoveryCeiling=reducesRecovery?struck.RecoveryCeiling-lost:
            Math.Min(struck.RecoveryCeiling,struck.Health+recoveryWindow);
        if(lost>0 && HealthLost!=null)HealthLost(peer,tick,lost);
        if(lost>0 && directEnemy && DirectHealthLost!=null)DirectHealthLost(peer,tick);
        if(struck.Health==0) {
            struck.Guard=null;struck.Bell=null;struck.Pulse=null;struck.Energy=0;
            if(Died!=null) Died(peer,source);
        }
        return lost;
    }

    static float Entry(Vector2 start,Vector2 end,Vector2 center,float radius)
    {
        Vector2 d=end-start, to=center-start;
        float c=to.X*to.X+to.Y*to.Y-radius*radius;
        if(c<=0f) return 0f;
        float a=d.X*d.X+d.Y*d.Y, b=to.X*d.X+to.Y*d.Y;
        if(a<=0f || b<0f) return float.PositiveInfinity;
        float discriminant=b*b-a*c;
        if(discriminant<0f) return float.PositiveInfinity;
        float t=(b-(float)Math.Sqrt(discriminant))/a;
        return t<=1f ? Math.Max(0f,t) : float.PositiveInfinity;
    }

    void WalkPickup(int owner,int tick)
    {
        var bell=team[owner].Bell;
        if(bell==null) return;
        if(tick>=bell.Expires) {team[owner].Bell=null;return;}
        int winner=-1; float first=float.PositiveInfinity;
        for(int i=0;i<team.Length;i++) {
            Vector2 previous=bell.Previous[i], now=players.OriginForPeer(i);
            bell.Previous[i]=now;
            if(!Friendly(owner,i) || team[i].Health==0 || team[i].Health==team[i].Capacity || (previous-bell.Point).Length()<=1f) continue;
            float entry=Entry(previous,now,bell.Point,1f);
            if(entry<first) {first=entry;winner=i;}
        }
        if(winner<0) return;
        team[owner].Bell=null;
        Heal(winner,bell.Charge);
        Emit(VesperCue.Action.BellSpent,owner,tick,bell.Point,winner);
    }

    public Func<int,double> HealingReceivedFraction;
    public double Heal(int peer,double amount){return Heal(peer,amount,-1);}
    public void RestoreRecovery(int peer,double amount)
    {
        var player=team[peer];
        if(player.Health>0 && amount>0)
            player.RecoveryCeiling=Math.Min(player.Capacity,player.RecoveryCeiling+amount);
    }
    public double Heal(int peer,double amount,int otherDirectRecipient)
    {
        var player=team[peer];
        if(!(amount>0) || double.IsInfinity(amount)) return 0;
        if(HealingReceivedFraction!=null)amount*=HealingReceivedFraction(peer);
        double applied=player.Health>0 ? Math.Min(amount,player.RecoveryCeiling-player.Health) : 0;
        player.Health+=applied;
        if(applied>0 && HealthRestored!=null)HealthRestored(peer,applied,otherDirectRecipient);
        return applied;
    }

    void PulseContacts(int owner,Pulse pulse,Vector2 start,Vector2 end,int tick)
    {
        var p=team[owner];
        // A pulse can lift its caster's bell on either leg. A returning
        // recipient ahead of that pickup cannot collect cargo retroactively.
        float pickup=0f;
        if(pulse.Charge==0 && p.Bell!=null) {
            var bell=p.Bell;
            float entry=Entry(start,end,bell.Point,PulseRadius);
            if(!float.IsPositiveInfinity(entry)) {
                p.Bell=null;pulse.Charge=bell.Charge;pickup=entry;
                Emit(VesperCue.Action.BellSpent,owner,tick,bell.Point,-1);
            }
        }
        int receiver=-1; float first=float.PositiveInfinity;
        for(int i=0;i<team.Length;i++) {
            if(team[i].Health==0 || !Friendly(owner,i)) continue;
            var center=players.OriginForPeer(i);
            if(!pulse.Returning) {
                if((pulse.Healed&(1<<i))!=0 || float.IsPositiveInfinity(Entry(start,end,center,PulseRadius))) continue;
                pulse.Healed|=1<<i;
                double before=team[i].Health;Heal(i,8);
                if(before<team[i].Health) Emit(VesperCue.Action.CanticleHeal,owner,tick,center,i);
            } else if(pulse.Charge>0 && team[i].Health<team[i].Capacity) {
                float entry=Entry(start+(end-start)*pickup,end,center,PulseRadius);
                if(entry<first) {first=entry;receiver=i;}
            }
        }
        if(receiver<0) return;
        Heal(receiver,pulse.Charge);pulse.Charge=0;
        Emit(VesperCue.Action.CanticleHeal,owner,tick,players.OriginForPeer(receiver),receiver);
        if(players.HasRite(owner,"Passing Note")) players.GrantPassingNote(receiver,tick+30);
    }

    public void Advance(int tick)
    {
        if(tick<=lastTick) return;
        lastTick=tick;
        OpenGuards(tick);
        for(int owner=0;owner<team.Length;owner++) WalkPickup(owner,tick);
        for(int owner=0;owner<team.Length;owner++) {
            var pulse=team[owner].Pulse;
            if(pulse==null || tick<pulse.Launch) continue;
            float budget=PulseStep;
            while(budget>.00001f) {
                float remaining=pulse.Returning ? pulse.Distance : pulse.Length-pulse.Distance;
                float distance=Math.Min(remaining,budget);
                Vector2 start=pulse.Origin+pulse.Direction*pulse.Distance;
                pulse.Distance+=pulse.Returning ? -distance : distance;
                PulseContacts(owner,pulse,start,pulse.Origin+pulse.Direction*pulse.Distance,tick);
                budget-=distance;
                if(distance<remaining) break;
                if(pulse.Returning) {team[owner].Pulse=null;break;}
                pulse.Returning=true;pulse.Distance=pulse.Length;
            }
        }
    }

    void Emit(VesperCue.Action kind,int owner,int tick,Vector2 point,int recipient,int duration=0,int heading=0)
    {
        Cues.Enqueue(new VesperCue{Kind=kind,Actor=players.ActorForPeer(owner),Tick=tick,
            Flags=recipient>=0 ? players.ActorForPeer(recipient) : 0,X=point.X,Y=point.Y,
            DurationTicks=duration,Heading=heading});
    }
}
