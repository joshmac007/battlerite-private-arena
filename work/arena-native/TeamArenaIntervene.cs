using System;
using System.Collections.Generic;
using System.Globalization;
using Gameplay;
using MathCore;
using Record=System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class TeamArenaWorld
{
    internal sealed class InterveneRules
    {
        public const int PenitenceRite=906875908;
        public StockBakkoRules.LeapSkill Dash;
        public int Favor,Push,Gain,Healing,Penitence,BonusDamage;
        public double PenitenceDuration,HealingReduction;
        public double AlliedRadius,EnemyRadius,ForwardRange,EndRadius,MinRange,WallAngle,CastMovement,PushDuration,PushRange,FavorDuration,HealingIncrease;
        public static InterveneRules Load(Dictionary<int,Record> rows){
            Func<int,string,double> value=(id,name)=>double.Parse(StockBakkoRules.Find(rows,id,"Constants",name),CultureInfo.InvariantCulture);
            int ability=(int)value((int)ArenaChampion.Ulric,"Ability3"),effect=(int)value(ability,"CastObject");
            int favor=(int)value(effect,"BuffType");
            int debuff=(int)value(PenitenceRite,"BuffType");
            return new InterveneRules{Dash=new StockBakkoRules.LeapSkill{Ability=ability,Object=effect,
                Cast=value(ability,"CastTime"),Cooldown=value(ability,"Cooldown"),Recovery=value(ability,"PostCastTime"),
                Damage=(int)value(effect,"Damage"),Flight=value(effect,"Duration"),Wait=value(effect,"PostWaitTime"),Range=value(effect,"Range")},
                Favor=favor,Push=(int)value(effect,"KnockbackType"),Gain=(int)value(effect,"EnergyGain"),Healing=(int)value(effect,"Healing"),
                AlliedRadius=value(effect,"Radius"),EnemyRadius=value(effect,"EnemyRadius"),ForwardRange=value(effect,"ForwardRange"),EndRadius=value(effect,"DashEndRadius"),
                MinRange=value(effect,"DashMinRange"),CastMovement=value(ability,"MoveSpeedFractionCasting"),
                WallAngle=value(effect,"DestroyMinimumImpactAngle"),PushDuration=value(effect,"KnockbackDuration"),PushRange=value(effect,"KnockbackRange"),
                FavorDuration=value(effect,"BuffDuration"),HealingIncrease=value(favor,"HealingIncrease"),
                Penitence=debuff,BonusDamage=(int)value(PenitenceRite,"BonusDamage"),PenitenceDuration=value(PenitenceRite,"BuffDuration"),
                HealingReduction=value(debuff,"HealingReduction")};
        }
    }
    internal int[] FavorUntil {get;private set;}
    int[] favorSource;
    int[] penitenceUntil;

    bool RouteIntervene(int seat,int tick,NativeTrainingInput sample){
        var c=Leaps[seat];var rules=radiantRules.Intervene;
        if(c.Winding){
            if((sample.Pressed&InputFlags.Interrupt)!=0){c.Winding=false;return true;}
            AimSearing(c,sample);return true;
        }
        if(c.Locked(tick))return true;
        if((sample.Pressed&InputFlags.Ability3)==0 || (sample.Held&InputFlags.EX)!=0 ||
            (sample.Pressed&InputFlags.EXAbility1)!=0)return false;
        if(tick<c.Ready)return false;
        c.Range=(float)rules.Dash.Range;
        if(!AimSearing(c,sample))return false;
        RadiantShields[seat].Interrupt();Hammers[seat].Cancel();
        c.Skill=rules.Dash;c.Winding=true;c.Start=tick;c.Release=tick+(int)Math.Round(c.Skill.Cast/.05)-1;
        return true;
    }

    void InterveneFavor(int seat,int ally,int tick){
        var rules=radiantRules.Intervene;
        if(tick<FavorUntil[ally])return;
        foreach(int member in new[]{seat,ally}){
            double heal=rules.Healing;
            if(tick<FavorUntil[member] && favorSource[member]==seat)heal*=1+rules.HealingIncrease;
            Vitals.Heal(member,heal);
            FavorUntil[member]=tick+LeapTicks(rules.FavorDuration);
            favorSource[member]=seat;
            if(AshkaStatus!=null)AshkaStatus(seat,member,rules.Favor,rules.Dash.Ability,rules.FavorDuration,Movement.OriginForPeer(member));
        }
        Hammers[seat].ChargedAt=tick;
        Leaps[seat].Ready=0;
        Vitals.GainEnergy(seat,rules.Gain);
    }

    void AdvanceIntervene(int seat,int tick,LeapCast c){
        var rules=radiantRules.Intervene;var skill=rules.Dash;
        if(c.InterveneEndPending && tick>=c.Finish){
            c.InterveneEndPending=false;
            var center=Movement.OriginForPeer(seat);
            for(int ally=0;ally<teams.Length;ally++){
                if(ally==seat || teams[ally]!=teams[seat] || !IsAlive(ally) || Untargetable(ally))continue;
                var delta=Movement.OriginForPeer(ally)-center;float length=delta.Length();
                if(length<=rules.EndRadius+Combat[ally].Radius && (length<.0001f ||
                    Movement.WallDistance(center,delta.Normalized,length)>=length-Combat[ally].Radius))InterveneFavor(seat,ally,tick);
            }
        }
        if(c.Winding && tick>=c.Release){
            c.Winding=false;c.Flying=true;c.Ready=tick+LeapTicks(skill.Cooldown);
            c.Range=(float)Math.Max(rules.MinRange,Math.Min(skill.Range,c.Range));
            c.Origin=Movement.OriginForPeer(seat);c.Endpoint=c.Origin+c.Direction*c.Range;
            c.TravelSeconds=skill.Flight*c.Range/skill.Range;
            c.Land=tick+LeapTicks(c.TravelSeconds);c.Finish=tick+LeapTicks(c.TravelSeconds+skill.Wait);
            if(LeapStatus!=null)LeapStatus(seat,seat,skill.Object,skill.Ability,c.Finish-tick,c.TravelSeconds,c.Endpoint,c.Direction);
        }
        if(!c.Flying || tick<=c.Release)return;
        double age=Math.Min(1,(tick-c.Release)/(30*c.TravelSeconds));
        // The retail pose track starts near full speed and eases to a stop.
        double distance=c.Range*Math.Sin(age*Math.PI*.5);
        double previous=c.Range*Math.Sin(Math.Min(1,(tick-c.Release-1)/(30*c.TravelSeconds))*Math.PI*.5);
        var before=Movement.OriginForPeer(seat);
        bool wall;
        var pos=Movement.AdvanceDash(seat,c.Direction*(float)(distance-previous),rules.WallAngle,out wall);
        var probe=before+c.Direction*(float)Math.Min(rules.ForwardRange,(pos-before).Length());
        int enemy=-1;double nearest=double.PositiveInfinity;
        for(int other=0;other<teams.Length;other++){
            if(other==seat || !IsAlive(other) || Untargetable(other))continue;
            bool allied=teams[other]==teams[seat];
            var offset=Movement.OriginForPeer(other)-probe;
            float length=offset.Length();
            double radius=allied?rules.AlliedRadius:rules.EnemyRadius;
            if(length>radius+Combat[other].Radius ||
                length>.0001f && Movement.WallDistance(probe,offset.Normalized,length)<length-Combat[other].Radius)continue;
            if(allied)InterveneFavor(seat,other,tick);
            else if(length<nearest){enemy=other;nearest=length;}
        }
        bool countered=enemy>=0 && Sunrise[enemy]!=null && Sunrise[enemy].Active;
        if(enemy>=0 && !BlockMelee(seat,enemy)){
            bool penitence=Array.IndexOf(equippedRites[seat],InterveneRules.PenitenceRite)>=0;
            ApplyHit(seat,enemy,skill.Damage+(penitence?rules.BonusDamage:0),true,skill.Object);
            Vitals.GainEnergy(seat,rules.Gain);
            if(penitence && IsAlive(enemy)){
                penitenceUntil[enemy]=tick+LeapTicks(rules.PenitenceDuration);
                if(AshkaStatus!=null)AshkaStatus(seat,enemy,rules.Penitence,skill.Ability,rules.PenitenceDuration,pos);
            }
            AshkaKnockback(seat,enemy,c.Direction,rules.Push,skill.Ability,rules.PushRange,rules.PushDuration);
        }
        if(enemy<0 && !wall && tick<c.Land)return;
        c.Flying=false;c.InterveneEndPending=enemy<0 && !wall;
        if(countered)c.Finish=tick;
        else if(tick<c.Land)c.Finish=tick+LeapTicks(skill.Wait);
        if((countered || tick<c.Land) && InterveneStopped!=null)InterveneStopped(seat,c.Finish-tick);
    }
    internal event Action<int,int> InterveneStopped;
}
