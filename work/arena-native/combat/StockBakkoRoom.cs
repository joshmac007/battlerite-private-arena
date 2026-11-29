using System;
using System.Collections.Generic;
using System.Linq;
using Point = StockBakkoCombat.Point;
using Slot = StockBakkoCombat.Slot;
using Stage = StockBakkoCombat.Stage;
using Target = StockBakkoCombat.Target;

public sealed class StockBakkoRoom
{
    public const int TickRate = 30;
    public sealed class Seat
    {
        public readonly int Peer, Team;
        public readonly double Radius;
        double health;
        internal Func<double> ReadHealth;
        public double Health {get {return ReadHealth==null?health:ReadHealth();} internal set {health=value;}}
        public Point Position {get; internal set;}
        public readonly StockBakkoCombat Combat;
        internal Seat(int peer,int team,Point position,double radius,double hp,StockBakkoCombat combat)
        {Peer=peer;Team=team;Position=position;Radius=radius;Health=hp;Combat=combat;}
    }
    struct Damage
    {
        public int Owner, Target;
        public Slot Slot;
        public double Amount;
    }
    public event Action<int,int,Slot,double> Hit;
    public event Action<int,Slot,Stage,double> Cue;
    public Func<int,int,Slot,double,double> ResolveDamage;
    public Func<int,bool> CanTarget=seat=>true;
    public Func<Point,Point,double,double> Terrain = (o,h,length) => double.PositiveInfinity;
    public int Tick {get; private set;}
    readonly StockBakkoRules rules;
    readonly SortedDictionary<int,Seat> seats = new SortedDictionary<int,Seat>();
    readonly List<Damage> pending = new List<Damage>();

    public StockBakkoRoom(StockBakkoRules rules){this.rules=rules;}
    public Seat this[int peer] {get{return seats[peer];}}
    public Seat Add(int peer,int team,Point position,double radius,double hp)
    {
        if(peer<0 || !(radius>=0) || !(hp>0) || !Finite(radius) || !Finite(hp) || !Valid(position))
            throw new ArgumentOutOfRangeException();
        var combat=new StockBakkoCombat(rules){Seat=peer};
        combat.HostilesFor=owner=>seats.Values.Where(s=>s.Team!=seats[owner].Team && s.Health>0 && CanTarget(s.Peer))
            .Select(s=>new Target{Peer=s.Peer,Position=s.Position,Radius=s.Radius}).ToList();
        combat.ReflectedDamage=(owner,target,amount)=>pending.Add(new Damage{Owner=owner,Target=target,Slot=Slot.BloodAxe,Amount=amount});
        combat.ReflectedEnergy=(owner,amount)=>seats[owner].Combat.AddEnergy(amount);
        combat.Terrain=(origin,heading,length)=>Terrain(origin,heading,length);
        combat.ApplyDamage=(target,slot,amount)=>pending.Add(new Damage{Owner=peer,Target=target,Slot=slot,Amount=amount});
        combat.Report=(slot,stage,value)=>{if(Cue!=null) Cue(peer,slot,stage,value);};
        combat.Advance(Tick/(double)TickRate,position,new Target[0]);
        var seat=new Seat(peer,team,position,radius,hp,combat);
        seats.Add(peer,seat);
        return seat;
    }
    static bool Finite(double value){return !double.IsNaN(value) && !double.IsInfinity(value);}
    static bool Valid(Point p){return Finite(p.X) && Finite(p.Y);}
    public void Move(int peer,Point position)
    {
        if(!Valid(position)) throw new ArgumentOutOfRangeException("position");
        seats[peer].Position=position;
    }
    public bool Press(int peer,Slot slot,Point direction)
    {
        Seat s;
        return seats.TryGetValue(peer,out s) && s.Health>0 &&
            (slot==Slot.WarAxe || slot==Slot.BloodAxe) && s.Combat.Press(slot,direction);
    }
    public bool Cancel(int peer){return seats[peer].Combat.Cancel();}
    public void Advance(int tick)
    {
        if(tick<Tick) throw new ArgumentOutOfRangeException("tick");
        while(Tick<tick) {
            ++Tick;
            foreach(var seat in seats.Values) {
                if(seat.Health<=0) seat.Combat.Cancel();
                var enemies=seats.Values.Where(s=>s.Team!=seat.Team && s.Health>0 && CanTarget(s.Peer))
                    .Select(s=>new Target{Peer=s.Peer,Position=s.Position,Radius=s.Radius}).ToList();
                seat.Combat.Advance(Tick/(double)TickRate,seat.Position,enemies);
            }
            foreach(var damage in pending) {
                var target=seats[damage.Target];
                double applied;
                if(ResolveDamage!=null) applied=ResolveDamage(damage.Owner,damage.Target,damage.Slot,damage.Amount);
                else {
                    applied=Math.Min(target.Health,damage.Amount);
                    target.Health-=applied;
                }
                if (applied>0 && Hit!=null) Hit(damage.Owner,damage.Target,damage.Slot,applied);
            }
            pending.Clear();
        }
    }
}
