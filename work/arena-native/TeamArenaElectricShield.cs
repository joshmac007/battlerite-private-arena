using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Gameplay;
using MathCore;
using Point=StockBakkoCombat.Point;

internal sealed partial class TeamArenaWorld {
    internal const int PositiveCharge=1259138549;
    internal const int ElectricConduction=63336457;
    internal sealed class ElectricRules {
        internal int Ability,Guard,Shield,Static,Slow,Pull,Health,Energy;
        internal SwordRules Bash;
        internal MaceRules Mace;
        internal ClapRules Clap;
        internal SpringRules Spring,Vault;
        internal double ConductionShield,ConductionTime;
        internal int StaticBonus;
        internal double DamageBonus,FinisherRange,FinisherDuration;
        internal double Windup,Post,Cooldown,GuardTime,ShieldTime,StaticTime,SlowTime,SlowFactor,MaxPull,MaxTravel;
        internal float Speed,Body,MapRadius;
        internal double[] Shields;
        internal static ElectricRules Load(string game){
            var rows=StockBakkoRules.ReadObjects(game,Path.Combine(game,@"Battlerite\Gameplay.go.bin"));
            Func<int,string,string,double> read=(id,group,key)=>double.Parse(StockBakkoRules.Find(rows,id,group,key),CultureInfo.InvariantCulture);
            Func<int,string,double> v=(id,key)=>read(id,"Constants",key);
            int hero=(int)ArenaChampion.Freya,ability=(int)v(hero,"Ability4"),guard=(int)v(ability,"CastObject");
            int shield=(int)v(guard,"BuffTypeShield"),mark=(int)v(guard,"BuffType"),slow=(int)v(guard,"BuffType2");
            string[] entries=StockBakkoRules.Find(rows,guard,"Constants","ShieldAmount").Split('|');
            var shields=new double[int.Parse(entries[0],CultureInfo.InvariantCulture)];
            for(int i=0;i<shields.Length;i++)shields[i]=double.Parse(entries[2+2*i],CultureInfo.InvariantCulture);
            var bash=SwordRules.FromRetail(rows,ArenaChampion.Freya);
            return new ElectricRules{Ability=ability,Guard=guard,Shield=shield,Static=mark,StaticBonus=(int)v(mark,"BonusDamage"),
                Spring=SpringRules.Load(hero,rows,v,false),Vault=SpringRules.Load(hero,rows,v,true),
                ConductionShield=v(ElectricConduction,"ElectricConductionShieldAmount"),ConductionTime=v(ElectricConduction,"ElectricConductionDuration"),
                Clap=ClapRules.Load(hero,v,(id,key)=>StockBakkoRules.Find(rows,id,"Constants",key)),
                Mace=MaceRules.Load(hero,v,read,(id,key)=>StockBakkoRules.Find(rows,id,"Constants",key)),
                DamageBonus=v(PositiveCharge,"BonusDamageFactor"),FinisherRange=v(bash.Third.Object,"KnockbackRange"),
                FinisherDuration=v(bash.Third.Object,"KnockbackDuration"),Bash=bash,Slow=slow,Pull=(int)v(guard,"KnockbackType"),
                Health=(int)read(hero,"States","MaxHealth"),Speed=(float)read(hero,"States","MovementSpeed"),MapRadius=(float)read(hero,"States","MapCollisionRadius"),
                Body=(float)read(hero,"States","SpellCollisionRadius"),Windup=v(ability,"CastTime"),Post=v(ability,"PostCastTime"),Cooldown=v(ability,"Cooldown"),
                Energy=(int)v(guard,"EnergyGain"),GuardTime=v(guard,"Duration"),Shields=shields,ShieldTime=v(shield,"Duration"),StaticTime=v(mark,"Duration"),
                SlowTime=v(guard,"BuffDuration"),SlowFactor=v(slow,"SlowFactor"),MaxPull=v(guard,"KnockbackRange"),MaxTravel=v(guard,"KnockbackDuration")};
        }
    }
    internal sealed class ElectricCast {
        internal bool Winding,Active;
        internal int Start,Release,Ready,CastCount,ShieldEnd,MaceReady,ClapReady,ClapLand,ClapEnd;
        internal Vector2 BeforeStep,ClapCenter;
        internal double SpringRelease,SpringHasteEnd;
        internal SpringRules Jump;
        internal int SpringBashTick=-1;
        internal readonly HashSet<int> Attackers=new HashSet<int>();
        internal double Shield;
    }
    readonly ElectricRules electricRules;
    internal ElectricCast[] Electric {get;private set;}
    int[] electricStaticEnd;
    double[] electricSlowEnd,vaultSlowEnds;
    void EndElectric(int seat){
        var c=Electric[seat];if(c==null)return;
        c.Winding=false;
        if(!c.Active)return;
        c.Active=false;
        if(LeapStatusEnded!=null)LeapStatusEnded(electricRules.Guard,seat);
    }
    void AdvanceElectric(int seat,int tick){
        var c=Electric[seat];var r=electricRules;
        c.BeforeStep=Movement.OriginForPeer(seat);
        if(tick>=c.ShieldEnd || !IsAlive(seat))c.Shield=0;
        if(!IsAlive(seat) || !CanAct(seat,tick)){EndElectric(seat);return;}
        if(c.Active && tick>=c.Release+LeapTicks(r.GuardTime))EndElectric(seat);
        foreach(var command in input[seat]){
            if((command.Pressed&InputFlags.Interrupt)!=0){EndElectric(seat);continue;}
            if((command.Pressed&InputFlags.Ability4)==0 || (command.Held&InputFlags.EX)!=0 || c.Active || c.Winding || tick<c.Ready)continue;
            if(Swords[seat].Winding || sunriseClock+.000001<Swords[seat].PostUntil)continue;
            c.Start=tick;c.Release=tick+LeapTicks(r.Windup);c.Winding=true;
        }
        if(!c.Winding || tick<c.Release)return;
        c.Winding=false;c.Active=true;c.Attackers.Clear();
        Swords[seat].Count=(Swords[seat].Count+1)%2048;c.CastCount=Swords[seat].Count;
        c.Ready=tick+LeapTicks(r.Cooldown);
        ElectricStatus(seat,seat,r.Guard,r.GuardTime,Movement.OriginForPeer(seat));
    }
    void ElectricStatus(int seat,int target,int type,double duration,Vector2 endpoint){
        if(AshkaStatus!=null)AshkaStatus(seat,target,type,electricRules.Ability,duration,endpoint);
    }
    bool TriggerElectric(int seat,int attacker){
        var c=Electric[seat];if(c==null || !c.Active)return false;
        // Repeated hits from the same attacker are blocked throughout the guard.
        if(!c.Attackers.Add(attacker))return true;
        var r=electricRules;int tick=Match.LastTick;
        if(c.Attackers.Count==1 && Array.IndexOf(equippedRites[seat],HammerTime)>=0 && c.ClapReady>tick)
            c.ClapReady=Math.Max(tick,c.ClapReady-LeapTicks(r.Clap.CounterReduction));
        var center=Movement.OriginForPeer(seat);
        c.Shield+=r.Shields[Math.Min(c.Attackers.Count,r.Shields.Length)-1];
        c.ShieldEnd=tick+LeapTicks(r.ShieldTime);Vitals.GainEnergy(seat,r.Energy);
        ElectricStatus(seat,seat,r.Shield,r.ShieldTime,center);
        if(!IsAlive(attacker) || Untargetable(attacker) || husks[attacker]!=null)return true;
        var origin=Movement.OriginForPeer(attacker);var delta=center-origin;
        // In v410 the public destination is about 70% of the gap towards Freya.
        // Travel times below the configured maximum are estimated from the recorded pulls.
        float gap=delta.Length();
        var endpoint=gap>.0001f?origin+delta.Normalized*(float)Math.Min(r.MaxPull,gap*.7):origin;
        double seconds=Math.Min(r.MaxTravel,.033+gap*.092);
        CancelForDisplacement(attacker,tick);
        leapKnockbacks[attacker]=new LeapKnockback{Start=tick,End=tick+LeapTicks(seconds),Origin=origin,
            Endpoint=endpoint,Curved=true,DurationSeconds=seconds};
        electricSlowEnd[attacker]=sunriseClock+r.SlowTime;
        electricStaticEnd[attacker]=tick+LeapTicks(r.StaticTime);
        ElectricStatus(seat,attacker,r.Pull,seconds,endpoint);
        ElectricStatus(seat,attacker,r.Slow,r.SlowTime,origin);
        ElectricStatus(seat,attacker,r.Static,r.StaticTime,origin);
        return true;
    }
    double AbsorbElectric(int seat,int tick,double damage){
        var c=Electric[seat];if(c==null || tick>=c.ShieldEnd || c.Shield<=0)return damage;
        double absorbed=Math.Min(damage,c.Shield);c.Shield-=absorbed;
        if(c.Shield<=0 && LeapStatusEnded!=null)LeapStatusEnded(electricRules.Shield,seat);
        return damage-absorbed;
    }
    void BashPush(int seat,int target,int tick){
        if(husks[target]!=null)return;
        var origin=Movement.OriginForPeer(target);
        var heading=origin-Movement.OriginForPeer(seat);
        if(heading.LengthSquared()<.000001f)heading=ToNative(Swords[seat].Aim);
        var end=origin+heading.Normalized*(float)electricRules.FinisherRange;
        double duration=electricRules.FinisherDuration;
        CancelForDisplacement(target,tick);
        leapKnockbacks[target]=new LeapKnockback{Start=tick,End=tick+LeapTicks(duration),Origin=origin,Endpoint=end,DurationSeconds=duration,Curved=true};
        if(AshkaStatus!=null)AshkaStatus(seat,target,electricRules.Pull,electricRules.Bash.Third.Ability,duration,end);
    }
    StockBakkoDefense.Reflect ProbeElectric(int seat,int attacker,Point start,Point dir,double span,double radius){
        if(!Electric[seat].Active)return null;
        double along=StockBakkoDefense.Contact(start,dir,span,Combat[seat].Radius+radius,FromNative(Movement.OriginForPeer(seat)));
        if(double.IsInfinity(along))return null;
        return new StockBakkoDefense.Reflect{Peer=seat,Team=teams[seat],Along=along,Absorb=()=>TriggerElectric(seat,attacker)};
    }
}
