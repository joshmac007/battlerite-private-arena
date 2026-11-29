using System;
using System.Globalization;
using System.IO;
using System.Collections.Generic;
using Gameplay;
using MathCore;
using Point=StockBakkoCombat.Point;

internal sealed partial class TeamArenaWorld
{
    internal const int SarosSlash=398341013,DebilitatingSlash=638481835;
    internal sealed class SwordRules {
        internal HammerSkill First,Second,Third,Charged;
        internal HeavenlyRules Heavenly;
        internal RetributionRules Retribution;
        internal ParryRules Parry;
        internal int Health,MaxRage,RageGain,Weaken;
        internal float Speed,MapRadius,Body;
        internal double Reset,WeakenFactor,WeakenDuration,SarosCooldownFraction,ExtraWeaken,ExtraWeakenDuration;
        internal int SarosDamage;
        internal double SecondReset;
        internal static SwordRules Load(string game){
            var rows=StockBakkoRules.ReadObjects(game,Path.Combine(game,@"Battlerite\Gameplay.go.bin"));
            return FromRetail(rows,ArenaChampion.Raigon);
        }
        internal static SwordRules FromRetail(Dictionary<int,Dictionary<string,object>> rows,ArenaChampion champion){
            Func<int,string,string,double> read=(id,group,key)=>double.Parse(StockBakkoRules.Find(rows,id,group,key),CultureInfo.InvariantCulture);
            Func<int,string,double> val=(id,key)=>read(id,"Constants",key);
            Func<int,HammerSkill> skill=id=>{
                int effect=(int)val(id,"CastObject");
                return new HammerSkill{Ability=id,Object=effect,Cast=val(id,"CastTime"),Post=val(id,"PostCastTime"),
                    MoveFraction=val(id,"MoveSpeedFractionCasting"),Range=val(effect,"Radius"),Angle=val(effect,"Angle"),
                    Damage=(int)val(effect,"Damage"),Gain=(int)val(effect,"EnergyGain")};
            };
            int hero=(int)champion;var first=skill((int)val(hero,"Ability1"));
            var rules=new SwordRules{First=first,Second=skill((int)val(first.Ability,"AbilityNext")),Reset=val(first.Ability,"AbilityResetTime"),
                Health=(int)read(hero,"States","MaxHealth"),MaxRage=(int)read(hero,"States","MaxRage"),
                Speed=(float)read(hero,"States","MovementSpeed"),MapRadius=(float)read(hero,"States","MapCollisionRadius"),
                Body=(float)read(hero,"States","SpellCollisionRadius")};
            if(champion==ArenaChampion.Sirius){
                rules.Charged=skill((int)val(hero,"ChargedAbilityType"));
                int effect=rules.Charged.Object;
                rules.Weaken=(int)val(effect,"WeakenType");rules.WeakenFactor=val(effect,"WeakenFactor");
                rules.WeakenDuration=val(effect,"WeakenDuration");
                rules.SarosDamage=(int)val(SarosSlash,"BonusDamage");
                rules.SarosCooldownFraction=val(SarosSlash,"SarosSlashFactor");
                rules.ExtraWeaken=val(DebilitatingSlash,"WeakenFactor");
                rules.ExtraWeakenDuration=val(DebilitatingSlash,"BuffDuration");
            }else if(champion==ArenaChampion.Freya){
                rules.Third=skill((int)val(rules.Second.Ability,"AbilityNext"));
                rules.SecondReset=val(rules.Second.Ability,"AbilityResetTime");
            }else {rules.RageGain=(int)val(first.Object,"Rage");rules.Heavenly=HeavenlyRules.Load(rows,val,skill);
                rules.Retribution=RetributionRules.Load(rows,val,first.Object);rules.Parry=ParryRules.Load(val);}
            return rules;
        }
    }
    internal sealed class SwordCast {
        internal HeavenlyCast Heavenly;
        internal RetributionCast Retribution;
        internal ParryCast Parry;
        internal bool Winding,SecondNext,ThirdNext;
        internal int Count,Rage;
        internal double PriorStep,StartedAt,ReleasedAt,PostUntil,ResetAt,CastRate;
        internal bool HasStep,HasReleased;
        internal double Elapsed(double now){return Winding?(now-StartedAt)*CastRate:now-ReleasedAt;}
        internal SwordRules Rules;
        internal HammerSkill Skill;
        internal Point Aim;
    }
    internal SwordCast[] Swords {get; private set;}
    readonly SwordRules swordRules;
    double[] weakenExpires,weakenFactors;
    internal event Action<int,HammerSkill,int,ArenaOrb,ImageBody> SwordReleased;

    internal HammerSkill SelectedSlash(int seat){
        var c=Swords[seat];
        if(c.Heavenly!=null && c.Heavenly.Charges>0)return c.Heavenly.SecondWind?c.Rules.Heavenly.SecondWind:c.Rules.Heavenly.FirstWind;
        if(Sunrise[seat]!=null && Sunrise[seat].Charged)return c.Rules.Charged;
        if(c.ThirdNext && sunriseClock<c.ResetAt)return c.Rules.Third;
        return c.SecondNext && sunriseClock<c.ResetAt?c.Rules.Second:c.Rules.First;
    }
    void SwordInput(int seat,int tick){
        var c=Swords[seat];
        double previous=c.HasStep?c.PriorStep:sunriseClock-1.0/ArenaRules.Hz;
        c.PriorStep=sunriseClock;c.HasStep=true;
        if(c.Parry!=null && c.Parry.RecastUntil!=0 && (sunriseClock>=c.Parry.RecastUntil || !IsAlive(seat) || !CanAct(seat,tick)))CloseRiposteWindow(seat);
        // A released Riposte can trigger Bulwark twice while Raigon is stunned.
        if(c.Parry!=null && c.Parry.SpinStart>=0 && !IsAlive(seat))StopRiposte(seat);
        if(c.Parry!=null && c.Parry.Active && (!IsAlive(seat) || !CanAct(seat,tick) || sunriseClock+.000001>=c.Parry.Started+c.Rules.Parry.Duration))EndParry(seat);
        if(!IsAlive(seat) || !CanAct(seat,tick) || Sunrise[seat]!=null && (Sunrise[seat].Active || Sunrise[seat].Winding || Leaps[seat].Locked(tick))){c.Winding=false;if(c.Heavenly!=null)Leaps[seat].Winding=false;return;}
        foreach(var sample in input[seat]){
            if(sample.Direction.LengthSquared()>.00001f)c.Aim=FromNative(sample.Direction.Normalized);
            if(Electric[seat]!=null && RouteSpring(seat,tick,previous,sample))continue;
            if(Electric[seat]!=null && (sample.Pressed&InputFlags.Ability5)!=0 && (sample.Held&InputFlags.EX)==0 &&
               (sample.Pressed&InputFlags.Interrupt)==0 && tick>=Electric[seat].ClapReady){
                EndElectric(seat);
                c.Skill=electricRules.Clap.Cast;c.StartedAt=previous;c.Winding=true;
                // Retail v410 shows 0.05s of the 0.1s cast on the first public tick.
                c.CastRate=1.55;
                continue;
            }
            if(Electric[seat]!=null && (Electric[seat].Active || Electric[seat].Winding ||
                Electric[seat].CastCount>0 && tick<Electric[seat].Release+LeapTicks(electricRules.Post)))continue;
            if(RouteParry(seat,tick,previous,sample) || RetributionLocked(seat))continue;
            if((sample.Pressed&InputFlags.Interrupt)!=0){c.Winding=false;if(c.Heavenly!=null)Leaps[seat].Winding=false;continue;}
            if(Electric[seat]!=null && (sample.Pressed&InputFlags.Ability2)!=0 && (sample.Held&InputFlags.EX)==0){
                if(!c.Winding && sunriseClock+.000001>=c.PostUntil && tick>=Electric[seat].MaceReady && c.Aim.Length>.9){
                    c.Skill=electricRules.Mace.Cast;c.StartedAt=Math.Max(previous,c.PostUntil);c.Winding=true;
                    c.CastRate=c.HasReleased && previous-c.PostUntil<1.0/ArenaRules.Hz?1.10:1.13;
                }
                continue;
            }
            if(c.Heavenly!=null && RouteHeavenly(seat,tick,previous,sample))continue;
            if(c.Retribution!=null && (sample.Pressed&InputFlags.Ability2)!=0 && (sample.Held&InputFlags.EX)==0){
                if(!c.Winding && c.Aim.Length>.9 && tick>=c.Retribution.Ready){
                    c.Skill=c.Rules.Retribution.Cast;c.Winding=true;c.StartedAt=previous;c.CastRate=1;
                }
                continue;
            }
            if(c.Heavenly!=null && ((sample.Pressed&InputFlags.EXAbility1)!=0 ||
                    (sample.Held&InputFlags.EX)!=0 && ((sample.Pressed|sample.Held)&InputFlags.Ability1)!=0)){
                var wind=c.Rules.Heavenly;
                if(!c.Winding && sunriseClock+.000001>=c.PostUntil && Vitals.EnergyForPeer(seat)>=wind.WindCost){
                    c.Skill=wind.ActivateWind;c.StartedAt=Math.Max(previous,c.PostUntil);c.Winding=true;
                    // Median slope of the public EX windup clocks across seven v409 matches.
                    c.CastRate=1.15;
                }
                continue;
            }
            if(c.Winding || sunriseClock+.000001<c.PostUntil || ((sample.Pressed|sample.Held)&InputFlags.Ability1)==0 || c.Aim.Length<.9)continue;
            c.Skill=SelectedSlash(seat);c.StartedAt=Math.Max(previous,c.PostUntil);c.Winding=true;
            // v410 cast clocks advance faster than the world clock. A swing immediately
            // following recovery uses the lower rate. These rates are measured approximations.
            bool chained=c.HasReleased && previous-c.PostUntil<(Sunrise[seat]==null?.065:1.0/ArenaRules.Hz);
            c.CastRate=chained?1.10:Sunrise[seat]==null?1.21:1.13;
            if(c.Rules.Third!=null){
                bool immediate=c.HasReleased && previous-c.PostUntil<1.0/ArenaRules.Hz;
                c.CastRate=c.Skill==c.Rules.Third || (c.Skill==c.Rules.Second && immediate)?1.10:1.13;
            }
        }
    }
    void AdvanceSword(int seat,int tick){
        var c=Swords[seat];if(!c.Winding || c.Elapsed(sunriseClock)+.000001<c.Skill.Cast)return;
        var skill=c.Skill;var origin=FromNative(Movement.OriginForPeer(seat));
        c.Winding=false;
        bool activation=c.Heavenly!=null && skill==c.Rules.Heavenly.ActivateWind;
        if(activation && !Vitals.TrySpendEnergy(seat,c.Rules.Heavenly.WindCost))return;
        bool vault=Electric[seat]!=null && skill==electricRules.Vault.Cast;
        if(vault && !Vitals.TrySpendEnergy(seat,electricRules.Vault.Cost))return;
        c.HasReleased=true;c.ReleasedAt=sunriseClock;c.PostUntil=sunriseClock+skill.Post;
        c.Count=(c.Count+1)%2048;
        if(Electric[seat]!=null && (vault || skill==electricRules.Spring.Cast)){StartSpring(seat,tick,vault?electricRules.Vault:electricRules.Spring);return;}
        if(Electric[seat]!=null && skill==electricRules.Clap.Cast){StartClap(seat,tick);return;}
        if(Electric[seat]!=null && skill==electricRules.Mace.Cast){ReleaseMace(seat,tick);return;}
        if(c.Parry!=null && skill==c.Rules.Parry.Cast){StartParry(seat,tick);return;}
        if(c.Parry!=null && skill==c.Rules.Parry.Riposte){ReleaseRiposte(seat,tick);return;}
        if(c.Retribution!=null && skill==c.Rules.Retribution.Cast){ReleaseRetribution(seat,tick);return;}
        if(activation){
            for(int i=0;i<c.Rules.Heavenly.ChargesOnActivation;i++)GrantWind(seat,skill.Ability);
            return;
        }
        bool wind=c.Heavenly!=null && (skill==c.Rules.Heavenly.FirstWind || skill==c.Rules.Heavenly.SecondWind);
        c.ThirdNext=c.Rules.Third!=null && skill==c.Rules.Second;
        c.SecondNext=skill==c.Rules.First || wind;c.ResetAt=sunriseClock+(c.ThirdNext?c.Rules.SecondReset:c.Rules.Reset);
        int victim=-1;ArenaOrb orb=null;ImageBody image=null;
        double nearest=double.PositiveInfinity;
        Func<Vector2,double,bool> nearer=(position,radius)=>{
            var point=FromNative(position);double distance=(point-origin).Length;
            if(distance>=nearest || !StockBakkoCombat.SectorHit(origin,c.Aim,point,radius,skill.Angle,skill.Range,Combat.Terrain))return false;
            nearest=distance;return true;
        };
        for(int i=0;i<teams.Length;i++){
            if(teams[i]==teams[seat])continue;
            if(IsAlive(i) && !Untargetable(i) && nearer(Movement.OriginForPeer(i),Combat[i].Radius)){victim=i;image=null;}
            if(Mirrors[i]!=null && Mirrors[i].Prestige.Alive && nearer(Mirrors[i].Prestige.Position,mirrorRules.Prestige.SpellRadius)){
                victim=-1;image=Mirrors[i].Prestige.Body;
            }
        }
        if(Orb!=null && Orb.Health>0 && nearer(Orb.Position,bakko.RuneRadius)){victim=-1;image=null;orb=Orb;}
        bool blocked=victim>=0 && BlockMelee(seat,victim);
        bool charged=skill==c.Rules.Charged;
        bool saros=charged && Array.IndexOf(equippedRites[seat],SarosSlash)>=0;
        int damage=skill.Damage+(saros?c.Rules.SarosDamage:0);
        if(victim>=0 && !blocked){
            bool spring=Electric[seat]!=null && Electric[seat].SpringHasteEnd>sunriseClock;
            if(spring)damage+=Electric[seat].Jump.BonusDamage;
            if(Electric[seat]!=null && tick<electricStaticEnd[victim])damage+=electricRules.StaticBonus;
            ApplyHit(seat,victim,damage,true,skill.Object);Vitals.GainEnergy(seat,skill.Gain);
            if(spring)ConsumeSpring(seat,victim,tick,skill.Ability);
            else if(skill==c.Rules.Third && IsAlive(victim))BashPush(seat,victim,tick);
            if(charged && IsAlive(victim)){
                bool boosted=Array.IndexOf(equippedRites[seat],DebilitatingSlash)>=0;
                double duration=c.Rules.WeakenDuration+(boosted?c.Rules.ExtraWeakenDuration:0);
                weakenFactors[victim]=c.Rules.WeakenFactor+(boosted?c.Rules.ExtraWeaken:0);
                weakenExpires[victim]=sunriseClock+duration;
                if(AshkaStatus!=null)AshkaStatus(seat,victim,c.Rules.Weaken,skill.Ability,duration,Movement.OriginForPeer(victim));
            }
        }else if(orb!=null)DamageOrb(seat,damage);
        else if(image!=null)ChangeImageHealth(image,-damage);
        // Charged misses in the v410 recording also clear Solar Energy. An
        // uninterrupted recharge takes about eight seconds on the world clock.
        if(charged){
            Sunrise[seat].Charged=false;Sunrise[seat].RechargeAt=sunriseClock+8*(saros?1-c.Rules.SarosCooldownFraction:1);
        }else if(!blocked && (victim>=0 || orb!=null || image!=null)){
            c.Rage=Math.Min(c.Rules.MaxRage,c.Rage+c.Rules.RageGain);
            if(c.Retribution!=null && c.Retribution.Ready>tick)
                c.Retribution.Ready=Math.Max(tick,c.Retribution.Ready-LeapTicks(c.Rules.Retribution.SlashReduction));
        }
        if(wind){
            if(!blocked && (victim>=0 || orb!=null || image!=null))Vitals.Heal(seat,c.Rules.Heavenly.SelfHeal);
            ConsumeWind(seat,tick,skill,victim);
        }
        if(SwordReleased!=null)SwordReleased(seat,skill,victim,orb,image);
    }
}
