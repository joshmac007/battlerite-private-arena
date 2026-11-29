using System;
using System.Collections.Generic;
using System.Globalization;
using Gameplay;
using Point=StockBakkoCombat.Point;
using Record=System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class TeamArenaWorld
{
    internal sealed class HammerSkill
    {
        public int Ability,Object,Damage,Gain,AreaDamage,Stun;
        public double Cast,Post,MoveFraction,Range,Angle,StunDuration;
    }
    internal sealed class HammerKit
    {
        public const int EnchantedWeapon=702513788;
        public HammerSkill First,Second,Charged;
        public double ChargeTime,ComboTimeout;
        public int EnchantedDamage;
        public double EnchantedStun;
        public static HammerKit Load(Dictionary<int,Record> rows){
            Func<int,string,string> constant=(id,key)=>StockBakkoRules.Find(rows,id,"Constants",key);
            Func<int,string,int> link=(id,key)=>int.Parse(constant(id,key),CultureInfo.InvariantCulture);
            Func<int,string,double> number=(id,key)=>double.Parse(constant(id,key),CultureInfo.InvariantCulture);
            Func<int,HammerSkill> load=id=>{
                int effect=link(id,"CastObject");
                return new HammerSkill{Ability=id,Object=effect,Cast=number(id,"CastTime"),Post=number(id,"PostCastTime"),
                    MoveFraction=number(id,"MoveSpeedFractionCasting"),Damage=link(effect,"Damage"),Gain=link(effect,"EnergyGain"),
                    Range=number(effect,"Radius"),Angle=number(effect,"Angle")};
            };
            int first=link((int)ArenaChampion.Ulric,"Ability1");
            const int justiceCharge=1013431236;
            var kit=new HammerKit{First=load(first),Second=load(link(first,"AbilityNext")),
                Charged=load(link(justiceCharge,"ChargedAbilityType")),ChargeTime=number(justiceCharge,"RageTickTime"),
                ComboTimeout=number(first,"AbilityResetTime")};
            kit.Charged.AreaDamage=link(kit.Charged.Object,"AreaDamage");
            kit.Charged.Stun=link(kit.Charged.Object,"BuffType");
            kit.Charged.StunDuration=number(kit.Charged.Object,"BuffDuration");
            kit.EnchantedDamage=link(EnchantedWeapon,"BonusDamage");
            kit.EnchantedStun=number(EnchantedWeapon,"BonusStunDuration");
            return kit;
        }
    }
    internal sealed class HammerCast
    {
        readonly HammerKit kit;
        public HammerSkill Skill {get;private set;}
        public int Start,Release,RecoveryEnd,ChargedAt,CastCount;
        public bool Winding;
        int comboUntil;
        bool second;
        public Point Aim;
        public HammerCast(HammerKit kit){this.kit=kit;}
        public HammerSkill Selected(int tick){
            return tick>=ChargedAt?kit.Charged:second && tick<comboUntil?kit.Second:kit.First;
        }
        public bool InRecovery(int tick){return !Winding && tick<RecoveryEnd;}
        public void Cancel(){Winding=false;RecoveryEnd=0;}
        public void Input(int tick,NativeTrainingInput input,bool shieldBusy){
            var dir=FromNative(input.Direction);
            if(dir.Length>.0001 && !double.IsInfinity(dir.Length))Aim=dir*(1/dir.Length);
            if(shieldBusy || (input.Pressed&InputFlags.Interrupt)!=0){Cancel();return;}
            if(Winding || tick<=RecoveryEnd || ((input.Held|input.Pressed)&InputFlags.Ability1)==0 || Aim.Length<.9)return;
            Skill=Selected(tick);Start=tick;Winding=true;CastCount=(CastCount+1)%2048;
            // Idle swings usually expose eight windup ticks. A held follow-up usually exposes nine.
            int windup=(int)Math.Ceiling(Skill.Cast/.041)-1;
            Release=tick+windup+(RecoveryEnd>0 && tick<=RecoveryEnd+2?1:0);
        }
        public void Finish(int tick){
            Winding=false;RecoveryEnd=tick+LeapTicks(Skill.Post);
            if(Skill==kit.Charged)ChargedAt=tick+LeapTicks(kit.ChargeTime);
            second=Skill==kit.First;comboUntil=tick+LeapTicks(kit.ComboTimeout);
        }
    }
    internal HammerCast[] Hammers {get;private set;}
    internal event Action<int,HammerSkill,List<int>> HammerReleased;
    void AdvanceHammer(int seat,int tick){
        var cast=Hammers[seat];
        if(!cast.Winding || tick<cast.Release)return;
        var skill=cast.Skill;var origin=FromNative(Movement.OriginForPeer(seat));
        cast.Finish(tick);
        var targets=new List<int>();
        for(int i=0;i<teams.Length;i++){
            if(teams[i]==teams[seat] || !IsAlive(i) || Untargetable(i))continue;
            var point=FromNative(Movement.OriginForPeer(i));
            if(StockBakkoCombat.SectorHit(origin,cast.Aim,point,Combat[i].Radius,skill.Angle,skill.Range,Combat.Terrain))targets.Add(i);
        }
        bool charged=skill==radiantRules.Hammer.Charged;
        if(charged)targets.RemoveAll(target=>BlockMelee(seat,target));
        // The native TargetsHit list can put a secondary hit before the stunned enemy.
        // Preserve room order for replication and select the primary independently.
        int primary=-1;
        double nearest=double.MaxValue;
        foreach(int target in targets){
            double distance=(FromNative(Movement.OriginForPeer(target))-origin).Length;
            if(distance<nearest){primary=target;nearest=distance;}
        }
        if(!charged)targets.RemoveAll(target=>target!=primary || BlockMelee(seat,target));
        bool enchanted=tick<FavorUntil[seat] && Array.IndexOf(equippedRites[seat],HammerKit.EnchantedWeapon)>=0;
        foreach(int target in targets){
            int damage=target==primary?skill.Damage:skill.AreaDamage;
            ApplyHit(seat,target,damage+(enchanted?radiantRules.Hammer.EnchantedDamage:0),true,skill.Object);
            if(charged && target==primary && IsAlive(target)){
                double duration=skill.StunDuration+(enchanted?radiantRules.Hammer.EnchantedStun:0);
                StunUntil(target,tick+LeapTicks(duration));
                if(AshkaStatus!=null)AshkaStatus(seat,target,skill.Stun,skill.Ability,duration,Movement.OriginForPeer(target));
            }
        }
        if(targets.Count>0)Vitals.GainEnergy(seat,skill.Gain);
        if(HammerReleased!=null)HammerReleased(seat,skill,targets);
    }
}
