using System;
using System.Globalization;
using System.Linq;
using MathCore;

internal sealed partial class TeamArenaWorld {
    internal const int LightningRod=191073251,HammerTime=1552462404;

    internal sealed class ClapRules {
        internal HammerSkill Cast;
        internal int Push,MarkedBonus;
        internal double Travel,Wait,Cooldown,PushDistance,PushDuration,ShieldSeconds,CounterReduction;
        internal double[] ShieldAmounts;

        internal static ClapRules Load(int hero,Func<int,string,double> value,Func<int,string,string> constant){
            int ability=(int)value(hero,"Ability5"),travel=(int)value(ability,"CastObject");
            string[] shields=constant(LightningRod,"LightningRodShieldAmount").Split('|');
            return new ClapRules{Cast=new HammerSkill{Ability=ability,Object=travel,Cast=value(ability,"CastTime"),
                Post=value(ability,"PostCastTime"),Range=value(travel,"Radius"),Damage=(int)value(travel,"Damage"),
                Gain=(int)value(travel,"EnergyGain"),MoveFraction=0},
                MarkedBonus=(int)value(travel,"BonusDamage"),Travel=value(travel,"Duration"),Wait=value(travel,"PostWaitTime"),
                Cooldown=value(ability,"Cooldown"),Push=(int)value(travel,"KnockbackType"),
                PushDistance=value(travel,"KnockbackRange"),PushDuration=value(travel,"KnockbackDuration"),
                ShieldSeconds=value(LightningRod,"LightningRodDuration"),CounterReduction=value(HammerTime,"CooldownReduction"),
                ShieldAmounts=Enumerable.Range(0,int.Parse(shields[0])).Select(i=>double.Parse(shields[2+i*2],CultureInfo.InvariantCulture)).ToArray()};
        }
    }

    void StartClap(int seat,int tick){
        var c=Electric[seat];var r=electricRules.Clap;
        c.ClapLand=tick+LeapTicks(r.Travel);c.ClapEnd=c.ClapLand+LeapTicks(r.Wait);
        c.ClapCenter=c.BeforeStep;
        c.ClapReady=tick+LeapTicks(r.Cooldown);
        if(LeapStatus!=null)LeapStatus(seat,seat,r.Cast.Object,r.Cast.Ability,c.ClapEnd-tick,r.Travel,
                                     c.ClapCenter,ToNative(Swords[seat].Aim));
    }

    bool InClapRange(Vector2 center,Vector2 position,double radius){
        var delta=position-center;double gap=delta.Length();
        return gap<=electricRules.Clap.Cast.Range+radius && (gap<.001 || Movement.WallDistance(center,delta.Normalized,(float)gap)>=gap-radius);
    }

    void LandClap(int seat,int tick){
        var c=Electric[seat];var r=electricRules.Clap;
        if(!IsAlive(seat) || c.ClapLand<=0 || tick>c.ClapLand)return;
        // The first snapshot can still show a pull. From the following step the jump holds its takeoff point.
        if(tick>c.ClapLand-LeapTicks(r.Travel))Movement.AdvanceFlight(seat,c.ClapCenter,c.ClapCenter,1);
        if(c.ClapLand!=tick)return;
        var center=Movement.OriginForPeer(seat);int hits=0;
        for(int target=0;target<teams.Length;target++){
            if(teams[seat]==teams[target] || !IsAlive(target) || Untargetable(target))continue;
            var pos=Movement.OriginForPeer(target);
            if(!InClapRange(center,pos,Combat[target].Radius))continue;
            int damage=r.Cast.Damage+(tick<electricStaticEnd[target]?r.MarkedBonus:0);
            ApplyHit(seat,target,damage,true,r.Cast.Object);
            hits++;
            if(!IsAlive(target) || husks[target]!=null)continue;
            electricStaticEnd[target]=tick+LeapTicks(electricRules.StaticTime);
            if(AshkaStatus!=null)AshkaStatus(seat,target,electricRules.Static,r.Cast.Ability,electricRules.StaticTime,pos);
            var delta=pos-center;
            var direction=delta.LengthSquared()>.000001f?delta.Normalized:ToNative(Swords[seat].Aim);
            AshkaKnockback(seat,target,direction,r.Push,r.Cast.Ability,r.PushDistance,r.PushDuration);
        }
        if(Orb!=null && Orb.Health>0 && InClapRange(center,Orb.Position,bakko.RuneRadius)){
            var delta=Orb.Position-center;
            var heading=delta.LengthSquared()>.000001f?FromNative(delta.Normalized):Swords[seat].Aim;
            PushOrb(seat,r.Cast.Ability,r.Push,heading,r.Cast.Damage,sunriseClock,r.PushDistance,r.PushDuration);
            DamageOrb(seat,r.Cast.Damage);
        }
        if(hits==0)return;
        Vitals.GainEnergy(seat,r.Cast.Gain*hits);
        if(Array.IndexOf(equippedRites[seat],LightningRod)<0)return;
        for(int i=0;i<hits;i++)c.Shield+=r.ShieldAmounts[Math.Min(i,r.ShieldAmounts.Length-1)];
        c.ShieldEnd=tick+LeapTicks(r.ShieldSeconds);
        if(AshkaStatus!=null)AshkaStatus(seat,seat,electricRules.Shield,r.Cast.Ability,r.ShieldSeconds,center);
    }
}
