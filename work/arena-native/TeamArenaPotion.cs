using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Gameplay;
using MathCore;

internal sealed partial class TeamArenaWorld {
    internal const int Stimulant=1945632875,CompanionPotion=1085194930,Potency=330264363;
    internal sealed class ClarityRules {
        internal readonly int Ability,Throw,Push,Level;
        internal readonly double Cast,Post,Cooldown,Movement,Range,Radius,Flight,PushRange,PushTime,Healing,Damage;
        internal ClarityRules(int ability,Func<int,string,double> read){
            Ability=ability;Throw=(int)read(ability,"CastObject");
            Cast=read(ability,"CastTime");Post=read(ability,"PostCastTime");Cooldown=read(ability,"Cooldown");
            Movement=read(ability,"MoveSpeedFractionCasting");
            Range=read(Throw,"MaxRange");Radius=read(Throw,"Radius");Flight=read(Throw,"TimeUntilHitMax");
            Push=(int)read(Throw,"KnockbackType");Level=(int)read(Throw,"DispelLevel");
            PushRange=read(Throw,"KnockbackRange");PushTime=read(Throw,"KnockbackDuration");
            Healing=read(Potency,"PotencyHealing");Damage=read(Potency,"PotencyDamage");
        }
    }

    internal sealed class PotionRules {
        internal BarrierRules Barrier;
        internal ToxicRules Toxic;
        internal ClarityRules Clarity;
        internal int Ability,Throw,Buff,Health,Energy,MaxCharges,Pulses;
        internal double Cast,Post,Cooldown,CastMovement,Range,Speed,Radius,InitialHeal,AllyBonus,TotalPeriodic,Duration,DamageBonus;
        internal float WalkSpeed,Body,MapRadius;

        internal static PotionRules Load(string game){
            var rows=StockBakkoRules.ReadObjects(game,Path.Combine(game,@"Battlerite\Gameplay.go.bin"));
            Func<int,string,string,double> read=(id,group,key)=>double.Parse(StockBakkoRules.Find(rows,id,group,key),CultureInfo.InvariantCulture);
            Func<int,string,double> v=(id,key)=>read(id,"Constants",key);
            int hero=(int)ArenaChampion.Lucie,ability=(int)v(hero,"Ability2"),shot=(int)v(ability,"CastObject");
            int buff=(int)v(shot,"HealingPotionBuffType");
            var toxic=new ToxicRules((int)v(hero,"Ability1"),v,read,(id,key)=>StockBakkoRules.Find(rows,id,"Constants",key));
            return new PotionRules{Toxic=toxic,Clarity=new ClarityRules((int)v(hero,"Ability4"),v),Barrier=new BarrierRules((int)v(hero,"Ability3"),v),Ability=ability,Throw=shot,Buff=buff,Health=(int)read(hero,"States","MaxHealth"),
                WalkSpeed=(float)read(hero,"States","MovementSpeed"),Body=(float)read(hero,"States","SpellCollisionRadius"),
                MapRadius=(float)read(hero,"States","MapCollisionRadius"),Cast=v(ability,"CastTime"),Post=v(ability,"PostCastTime"),
                Cooldown=v(ability,"Cooldown"),CastMovement=v(ability,"MoveSpeedFractionCasting"),MaxCharges=(int)v(ability,"MaxCharges"),
                Range=v(shot,"Range"),Speed=v(shot,"Speed"),Radius=v(shot,"Radius"),Energy=(int)v(shot,"EnergyGain"),
                InitialHeal=v(shot,"HealAmount"),AllyBonus=v(CompanionPotion,"CompanionPotionBonusHeal"),TotalPeriodic=v(buff,"Healing"),
                Duration=v(buff,"Duration"),Pulses=(int)v(buff,"TickCount"),DamageBonus=v(Stimulant,"StimulantDamageFactor")};
        }
    }
    internal sealed class PotionCast {
        internal int Charges,Recharge,Count,BarrierReady,ToxicReady,ClarityReady,LastAbility;
        internal bool Winding,Self;
        internal double Start,Release,PostEnd,LastClock,ToxicReadyAt;
        internal Vector2 Aim=new Vector2(1,0);
        internal float Length;
        internal double CastRate=1.15;
        internal double Elapsed(double clock){return Winding?(clock-Start)*CastRate:clock-Release;}
    }
    internal sealed class PotionFlight {
        internal int Source;
        internal bool Clarity;
        internal Vector2 Heading;
        internal Vector2 Origin,Endpoint;
        internal double Lifetime,Due;
    }
    sealed class Revitalize {
        internal int Pulses;
        internal double Start;
        internal bool Stimulated;
    }
    readonly PotionRules potionRules;
    internal PotionCast[] Potions {get;private set;}
    readonly List<PotionFlight> potionFlights=new List<PotionFlight>();
    Revitalize[] revitalized;
    double previousPotionClock;
    internal event Action<PotionFlight> PotionThrown,PotionLanded;
    internal event Action<int,int> PotionExpired;
    internal event Action<PotionFlight,int,int,int> ClarityDispelled; // flight, status type, target, Barbs owner or -1

    void PotionInput(int seat,int tick,double clock){
        var c=Potions[seat];var r=potionRules;
        double prior=c.LastClock;c.LastClock=clock;
        if(c.Recharge>0 && tick>=c.Recharge){
            c.Charges++;c.Recharge=c.Charges<r.MaxCharges?tick+LeapTicks(r.Cooldown):0;
        }
        if(!IsAlive(seat) || !CanAct(seat,tick)){c.Winding=false;return;}
        foreach(var sample in input[seat]){
            if(sample.Direction.LengthSquared()>.00001f)c.Aim=sample.Direction.Normalized;
            if(sample.HasAimLength && !float.IsNaN(sample.AimLength))c.Length=Math.Max(0,sample.AimLength);
            if((sample.Pressed&InputFlags.Interrupt)!=0){c.Winding=false;continue;}
            if((sample.Pressed&InputFlags.Ability3)!=0 && ((sample.Held|sample.Pressed)&InputFlags.EX)==0 && tick>=c.BarrierReady){
                CastBarrier(seat,tick,clock,sample);continue;
            }
            if(!c.Winding && clock+.000001>=c.PostEnd && tick>=c.ClarityReady &&
               ((sample.Pressed|sample.Held)&(InputFlags.Ability4|InputFlags.EX))==InputFlags.Ability4){
                // Original Q cast time advances about 0.06 s on a 0.034 s server update.
                c.Winding=true;c.LastAbility=r.Clarity.Ability;c.CastRate=1.8;c.Start=Math.Max(prior,c.PostEnd);
                c.Self=((sample.Held|sample.Pressed)&InputFlags.SelfCast)!=0;continue;
            }
            if(!c.Winding && clock+.000001>=c.PostEnd && clock+.000001>=c.ToxicReadyAt &&
               ((sample.Pressed|sample.Held)&(InputFlags.Ability1|InputFlags.EX))==InputFlags.Ability1){
                c.Winding=true;c.LastAbility=r.Toxic.Ability;c.CastRate=1.2;
                c.Start=Math.Max(prior,c.PostEnd);continue;
            }
            if(c.Winding || c.Charges==0 || clock+.000001<c.PostEnd || ((sample.Pressed|sample.Held)&InputFlags.Ability2)==0)continue;
            c.Winding=true;c.CastRate=1.15;c.LastAbility=r.Ability;c.Start=Math.Max(prior,c.PostEnd);
            c.Self=((sample.Held|sample.Pressed)&InputFlags.SelfCast)!=0;
        }
    }

    void ReleasePotion(int seat,int tick,double clock){
        var c=Potions[seat];var r=potionRules;
        if(!c.Winding)return;
        if(c.LastAbility==r.Toxic.Ability){if(c.Elapsed(clock)+.000001>=r.Toxic.Cast)ReleaseToxic(seat,tick,clock);return;}
        bool clarity=c.LastAbility==r.Clarity.Ability;
        if(c.Elapsed(clock)+.000001<(clarity?r.Clarity.Cast:r.Cast))return;
        c.Winding=false;c.Release=clock;c.PostEnd=clock+(clarity?r.Clarity.Post:r.Post);c.Count=(c.Count+1)%2048;
        if(clarity)c.ClarityReady=tick+LeapTicks(r.Clarity.Cooldown);
        else{
            if(c.Charges==r.MaxCharges)c.Recharge=tick+LeapTicks(r.Cooldown);
            c.Charges--;
        }
        var pos=Movement.OriginForPeer(seat);
        var end=c.Self?pos:pos+c.Aim*(float)Math.Min(clarity?r.Clarity.Range:r.Range,c.Length);
        double lifetime=clarity?r.Clarity.Flight:(end-pos).Length()/r.Speed;
        var flight=new PotionFlight{Source=seat,Origin=pos,Endpoint=end,Clarity=clarity,Heading=c.Aim,Lifetime=lifetime,Due=clock+Math.Max(.1,lifetime)};
        potionFlights.Add(flight);
        if(PotionThrown!=null)PotionThrown(flight);
    }

    void LandClarity(PotionFlight shot){
        var r=potionRules.Clarity;
        int tick=Match.LastTick;
        bool potency=Array.IndexOf(equippedRites[shot.Source],Potency)>=0;
        for(int target=0;target<teams.Length;target++){
            if(!IsAlive(target) || Untargetable(target))continue;
            var delta=Movement.OriginForPeer(target)-shot.Endpoint;
            if(delta.Length()>r.Radius+Combat[target].Radius)continue;
            bool removed=false;
            if(teams[target]!=teams[shot.Source]){
                if(Ashka[target]!=null && Ashka[target].SelectedPrimary(tick)==ashkaRules.Blaze){
                    if(ClarityDispelled!=null)ClarityDispelled(shot,ashkaRules.BlazeBuff,target,-1);
                    Ashka[target].ClearBlaze(tick);
                    removed=true;
                }
                if(revitalized[target]!=null){
                    revitalized[target]=null;removed=true;
                    if(ClarityDispelled!=null)ClarityDispelled(shot,potionRules.Buff,target,-1);
                }
                if(barriers[target]!=null){
                    if(ClarityDispelled!=null)ClarityDispelled(shot,potionRules.Barrier.Buff,target,-1);
                    RemoveBarrier(target,0);removed=true;
                }
                if(potency && removed)ApplyHit(shot.Source,target,r.Damage,true,r.Throw);
                var heading=delta.LengthSquared()>.000001f?delta.Normalized:shot.Heading;
                AshkaKnockback(shot.Source,target,heading,r.Push,r.Ability,r.PushRange,r.PushTime,Movement.MoveInputForPeer(target,tick));
                continue;
            }
            if(graspEnds[target]!=0){
                if(ClarityDispelled!=null)ClarityDispelled(shot,thornRules.Clutch.Immobilize,target,-1);
                EndGrasp(target,0);removed=true;
            }
            if(entangled[target]!=null){
                if(ClarityDispelled!=null)ClarityDispelled(shot,entangled[target].Rules.Debuff,target,-1);
                EndEntangle(target,0);removed=true;
            }
            if(ignites[target]!=null){
                ignites[target]=null;removed=true;
                if(ClarityDispelled!=null)ClarityDispelled(shot,ashkaRules.Ignite,target,-1);
            }
            if(tick<fistSlowUntil[target]){
                fistSlowUntil[target]=0;removed=true;
                if(ClarityDispelled!=null)ClarityDispelled(shot,ashkaRules.FistSlow,target,-1);
            }
            if(chills[target]!=null){
                chills[target]=null;removed=true;
                if(ClarityDispelled!=null)ClarityDispelled(shot,frostRules.Chill,target,-1);
            }
            if(DeadSlow(target)>0){
                deadSlowEnd[target]=0;removed=true;
                if(ClarityDispelled!=null)ClarityDispelled(shot,thornRules.Dead.Snare,target,-1);
            }
            for(int i=0;i<Thorn.Length;i++){
                int owner;
                if(Thorn[i]!=null && Thorn[i].RemoveBarbs(target,out owner)){
                    removed=true;
                    if(ClarityDispelled!=null)ClarityDispelled(shot,thornRules.Barbs,target,owner);
                }
            }
            if(toxins[target]!=null){
                toxins[target]=null;removed=true;
                if(ClarityDispelled!=null)ClarityDispelled(shot,potionRules.Toxic.Debuff,target,-1);
            }
            if(potency && removed)Vitals.Heal(target,r.Healing);
        }
    }

    void TickRevitalize(int target,double clock){
        var buff=revitalized[target];
        if(buff==null)return;
        var r=potionRules;
        if(IsAlive(target)){
            while(buff.Pulses<r.Pulses && clock+.000001>=buff.Start+(buff.Pulses+1)*r.Duration/r.Pulses){
                buff.Pulses++;Vitals.Heal(target,r.TotalPeriodic/r.Pulses);
            }
            if(buff.Pulses<r.Pulses)return;
        }
        revitalized[target]=null;
        if(IsAlive(target) && PotionExpired!=null)PotionExpired(r.Buff,target);
        else if(LeapStatusEnded!=null)LeapStatusEnded(r.Buff,target);
    }

    void AdvancePotions(double clock){
        var r=potionRules;
        for(int i=0;i<potionFlights.Count;){
            var shot=potionFlights[i];
            if(clock+.000001<shot.Due){i++;continue;}
            potionFlights.RemoveAt(i);
            if(shot.Clarity){
                LandClarity(shot);
                if(PotionLanded!=null)PotionLanded(shot);
                continue;
            }
            if(PotionLanded!=null)PotionLanded(shot);
            int source=shot.Source,target=-1;double nearest=double.PositiveInfinity;
            for(int j=0;j<teams.Length;j++){
                if(teams[source]!=teams[j] || !IsAlive(j) || Untargetable(j))continue;
                double gap=(Movement.OriginForPeer(j)-shot.Endpoint).Length();
                if(gap<=r.Radius+Combat[j].Radius && gap<nearest){nearest=gap;target=j;}
            }
            if(target<0)continue;
            double amount=r.InitialHeal+(target!=source && Array.IndexOf(equippedRites[source],CompanionPotion)>=0?r.AllyBonus:0);
            double healed=Vitals.Heal(target,amount);
            Vitals.GainEnergy(source,(int)Math.Floor(r.Energy*healed/amount+.000001));
            // A due pulse from the replaced status can fill the remaining recovery room after the direct heal.
            TickRevitalize(target,clock);
            // Retail includes the application step in the periodic clock.
            revitalized[target]=new Revitalize{Start=previousPotionClock,Stimulated=Array.IndexOf(equippedRites[source],Stimulant)>=0};
            if(AshkaStatus!=null)AshkaStatus(source,target,r.Buff,r.Ability,r.Duration,Movement.OriginForPeer(target));
        }
        for(int i=0;i<revitalized.Length;i++)TickRevitalize(i,clock);
        previousPotionClock=clock;
    }
}
