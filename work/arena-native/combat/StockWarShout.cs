using System;
using MathCore;

internal sealed class StockWarShout
{
    readonly StockBakkoRules rules;
    readonly NativeVesperPlayers players;
    readonly NativeVesperSupport vitals;
    readonly int[] teams,release,ready,recovery,expiry,source;
    readonly double[] capacity;
    public event Action<int> Released;
    public event Action<int,int,bool> ShieldChanged;
    public StockWarShout(StockBakkoRules rules,NativeVesperPlayers players,NativeVesperSupport vitals,int[] teams)
    {
        this.rules=rules;this.players=players;this.vitals=vitals;this.teams=teams;
        int n=teams.Length;
        release=new int[n];ready=new int[n];recovery=new int[n];capacity=new double[n];expiry=new int[n];source=new int[n];
    }
    static int Ticks(double seconds){return (int)Math.Ceiling(seconds*30-.000001);}
    public int ReadyTick(int seat){return ready[seat];}
    public bool Busy(int seat,int tick){return release[seat]>0 || tick<recovery[seat];}
    public bool Press(int seat,int tick)
    {
        if(ready[seat]>tick || Busy(seat,tick) || vitals.EnergyForPeer(seat)<rules.ShoutCost) return false;
        release[seat]=tick+Ticks(rules.ShoutCast);return true;
    }
    public void Cancel(int seat){release[seat]=0;}
    public double Remaining(int seat){return capacity[seat];}
    public double Absorb(int seat,int tick,double amount)
    {
        if(tick>=expiry[seat] || capacity[seat]==0) return amount;
        double shield=Math.Min(capacity[seat],amount);
        capacity[seat]-=shield;
        if(capacity[seat]==0 && ShieldChanged!=null) ShieldChanged(source[seat],seat,false);
        return amount-shield;
    }
    public void Advance(int tick)
    {
        for(int seat=0;seat<teams.Length;seat++) {
            if(capacity[seat]>0 && (tick>=expiry[seat] || vitals.HealthForPeer(seat)==0)) {
                capacity[seat]=0;
                if(ShieldChanged!=null) ShieldChanged(source[seat],seat,false);
            }
            if(release[seat]==0 || tick<release[seat])continue;
            release[seat]=0;
            if(!vitals.TrySpendEnergy(seat,rules.ShoutCost))continue;
            recovery[seat]=tick+Ticks(rules.ShoutPost);ready[seat]=tick+Ticks(rules.ShoutCooldown);
            if(Released!=null) Released(seat);
            var center=players.OriginForPeer(seat);
            for(int member=0;member<teams.Length;member++) {
                if(teams[member]!=teams[seat] || vitals.HealthForPeer(member)<=0)continue;
                if((players.OriginForPeer(member)-center).Length()>rules.ShoutRadius)continue;
                if(capacity[member]>0 && ShieldChanged!=null)ShieldChanged(source[member],member,false);
                capacity[member]=rules.ShoutAmount;source[member]=seat;expiry[member]=tick+Ticks(rules.ShoutDuration);
                if(ShieldChanged!=null)ShieldChanged(seat,member,true);
            }
        }
    }
}
