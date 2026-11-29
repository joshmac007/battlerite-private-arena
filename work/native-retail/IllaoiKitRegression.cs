using System;
using System.Linq;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class IllaoiKitRegression
{
    static readonly Vector2 East=new Vector2(1,0),West=new Vector2(-1,0);
    sealed class Arena
    {
        public readonly NativeVesperPlayers Roster=new NativeVesperPlayers(2);
        public readonly NativeVesperSupport Vitals;
        public readonly NativeIllaoiCombat Kit;
        int last;
        public Arena(string map=null,Func<Vector2,Vector2,float,float> terrain=null)
        {
            if(map!=null) Roster.LoadTrainingMap(map);
            Vitals=new NativeVesperSupport(Roster);
            Vitals.AreAllies=(a,b)=>a==b;
            Kit=new NativeIllaoiCombat(Roster,Vitals,terrain);
        }
        public void To(int t) {while(last<t) {last++;Vitals.Advance(last);Kit.Advance(last);}}
        public void Cast(int t,InputFlags slot,float distance=2f,Vector2? aim=null)
        {
            To(t-1);
            Kit.Press(t,new NativeTrainingInput{Actor=new GameObjectId(200,1),Pressed=slot,Direction=aim??East,AimLength=distance,HasAimLength=true});
        }
        public void Place(int peer,float x,float y) {Roster.DisplaceTo(peer,new Vector2(x,y));}
        public double HP(int peer=1) {return Vitals.HealthForPeer(peer);}
        public int Energy {get{return Vitals.EnergyForPeer(0);}}
        public VesperCue[] Events(VesperCue.Action kind) {return Kit.Cues.Where(c=>c.Kind==kind).ToArray();}
    }
    static void Need(bool condition,string result) {if(!condition) throw new Exception("Illaoi: "+result);}
    static void Spirits()
    {
        foreach(bool paid in new[]{false,true}) {
            var cast=new Arena();
            if(paid) cast.Vitals.GainEnergy(0,25);
            cast.Cast(1,paid?InputFlags.EXAbility1:InputFlags.Ability2);
            var cue=cast.Events(paid?VesperCue.Action.SoulClaim:VesperCue.Action.SpiritLine).Single();
            int windup=paid?11:9;
            // At two units the third projectile step enters the half-unit hit radius.
            int hit=1+windup+2;
            cast.To(hit-1);
            Need(cue.DurationTicks==windup && cast.HP()==190,"hook advertises its windup and respects flight time");
            cast.To(hit);
            Need(cast.HP()==190-(paid?12:8) && cast.Events(VesperCue.Action.SpiritAnchor).Single().Tick==hit,
                "normal and paid hooks hit on the first intersecting projectile step");
        }
        var a=new Arena();
        a.Cast(1,InputFlags.Ability2);a.To(8);Need(a.HP()==190,"no early M2 hit");
        a.To(12);Need(a.HP()==182 && a.Energy==8 && a.Events(VesperCue.Action.SpiritAnchor).Single().X==2,"confirmed missile anchors exact hit point");
        a.Cast(15,InputFlags.Ability1);a.To(24);
        Need(a.HP()==182 && a.Events(VesperCue.Action.IdolStrike).Single().DurationTicks==10,"swing advertises ten ticks and cannot hit on tick nine");
        a.To(25);
        Need(a.HP()==172 && a.Events(VesperCue.Action.SpiritSpent).Length==0,"overlapping body and spirit take only the direct basic");
        a.Place(1,4,0);a.Cast(30,InputFlags.Ability1);a.To(40);
        Need(a.HP()==164 && a.Energy==24 && a.Events(VesperCue.Action.SpiritSpent).Single().Flags==8,"missed champion permits one spirit transfer");
        a.Place(1,0,2.85f); // Outside the swing and outside Vessel terrain range.
        a.Cast(45,InputFlags.Ability1);a.To(55);Need(a.HP()==164,"spent spirit cannot transfer again");
        a.Vitals.GainEnergy(0,25);int before=a.Energy;
        a.Cast(140,InputFlags.EXAbility1);Need(a.Energy==before,"shared cooldown cannot charge EX");
        a.Place(1,4,0);
        a.Roster.SetRites(0,"Long Reach");a.Cast(151,InputFlags.EXAbility1);a.To(169);
        Need(a.Energy==before-25 && a.HP()==152 && a.Events(VesperCue.Action.SoulClaim).Single().Flags==80,"Soul Claim costs 25 and does 12 damage without energy refund");
        a.Place(0,3,0);a.Place(1,-4,0);a.Cast(171,InputFlags.Ability1);a.To(181);
        Need(a.HP()==152 && a.Events(VesperCue.Action.SpiritSpent).Last().Flags==0,"retreat beyond spirit tether prevents transfer");
        a=new Arena();a.Cast(1,InputFlags.Ability2);a.To(13);a.Place(1,4,0);a.Cast(131,InputFlags.Ability1);a.To(141);
        Need(a.HP()==182 && a.Events(VesperCue.Action.SpiritSpent).Length==0,"expired spirit cannot be struck");
        a=new Arena();a.Cast(1,InputFlags.Ability2);a.Place(1,2,2);a.To(30);
        Need(a.HP()==190 && a.Energy==0 && a.Events(VesperCue.Action.SpiritAnchor).Length==0,"sidestepping travelling missile prevents anchor and energy");
        a=new Arena();a.Cast(1,InputFlags.EXAbility1);a.Cast(2,InputFlags.Ability2);a.To(17);
        Need(a.HP()==182 && a.Events(VesperCue.Action.SoulClaim).Length==0,"unfunded EX leaves normal slot ready");
    }
    static void Defense()
    {
        var a=new Arena();
        a.Cast(1,InputFlags.Ability5);
        Need(a.Vitals.Hit(0,2,14,false)==14 && a.Events(VesperCue.Action.BraceCaught).Length==0,"periodic damage ignores brace");
        a.Place(1,-2,0);
        Need(a.Vitals.Hit(0,3,12,true)==12 && a.Events(VesperCue.Action.BraceCaught).Length==0,"rear hit bypasses normal brace");
        a.Place(1,2,0);
        Need(a.Vitals.Hit(0,4,16,true)==4 && a.Vitals.Hit(0,5,3,true)==3,"first direct front hit consumes brace, leftover damage goes through");
        a.To(9);Need(a.HP()==190,"counter warns for six ticks");
        a.To(10);Need(a.HP()==182 && a.Events(VesperCue.Action.BraceCounter).Single().Flags==8,"nearby attacker struck by delayed counter");
        a.Roster.SetRites(0,"Stoneheart");a.Vitals.GainEnergy(0,25);a.Place(1,-2,0);
        a.Cast(181,InputFlags.EXAbility2);Need(a.Energy==0 && a.Vitals.Hit(0,182,25,true)==1,"Stoneheart Deep Brace absorbs 24 from behind");
        a.Place(1,-4,0);a.To(188);
        Need(a.HP()==182 && a.Events(VesperCue.Action.BraceCounter).Last().Flags==0,"counter can be spaced");
        a=new Arena();a.Cast(1,InputFlags.Ability5);Need(a.Vitals.Hit(0,25,10,true)==10,"guard expiration is exclusive");
    }
    static void Areas()
    {
        var a=new Arena();
        a.Vitals.GainEnergy(0,100);a.Place(1,3.25f,0);
        a.Cast(1,InputFlags.Ability6,2);a.To(15);Need(a.HP()==190,"Undertow holds damage until tell ends");
        a.To(16);Need(a.HP()==184 && a.Energy==75 && Math.Abs(a.Roster.OriginForPeer(1).X-2)<.01f,"Undertow deals six and pulls toward fixed point");
        a.Place(1,3.8f,0);a.Cast(181,InputFlags.Ability6,2);a.To(196);
        Need(a.HP()==184 && a.Energy==50,"normal Undertow misses outside 1.5");
        a.Roster.SetRites(0,"Aftershock");a.Cast(361,InputFlags.Ability6,2);a.To(376);
        Need(a.HP()==178 && Math.Abs(a.Roster.OriginForPeer(1).X-2.3f)<.001f,"Aftershock extends radius but pull travel caps at 1.5");
        foreach(float distance in new[]{2f,2.01f,4f,4.01f}) {
            a=new Arena();a.Place(1,distance,0);a.Vitals.GainEnergy(0,100);
            a.Cast(1,InputFlags.Ability7);a.To(15);Need(a.HP()==190 && a.Energy==0,"Wake consumes exactly 100 and warns");
            a.To(16);int inner=distance<=2f?20:0;
            Need(a.HP()==190-inner,"inner ring has inclusive outer edge");
            a.To(34);int outer=distance>2f && distance<=4f?20:0;
            Need(a.HP()==190-inner-outer && a.Events(VesperCue.Action.WakeOuter).Single().Flags==outer &&
                a.Events(VesperCue.Action.WallAnchor).Single(c=>c.Marks==0).DurationTicks==180,"outer ring excludes inner disc and F found a terrain root");
        }
        a=new Arena();a.Vitals.GainEnergy(0,100);a.Place(1,3,0);a.Cast(1,InputFlags.Ability7);a.To(16);a.Place(1,1,0);a.To(34);
        Need(a.HP()==190,"cross into spent inner disc to evade both Wake waves");
        a=new Arena();a.Cast(1,InputFlags.Ability7);a.To(34);
        Need(a.Events(VesperCue.Action.IdolsWake).Length==0 && a.Events(VesperCue.Action.WallAnchor).Length==0,"unfunded ultimate cannot prime a wall");
    }
    static void Lesson(string maps)
    {
        var a=new Arena();
        a.Cast(1,InputFlags.Ability3,10);a.To(30);
        Need(a.HP()==182 && a.Energy==8 && a.Roster.OriginForPeer(0).X==3.5f && a.Events(VesperCue.Action.LessonCall).Length==0,"dash crosses opponent once and cannot call absent wall");
        a=new Arena();a.Roster.SetRites(0,"Riptide");a.Cast(1,InputFlags.Ability3,10);a.To(3);
        Need(a.Roster.OriginForPeer(0).X==4.5f,"Riptide extends displacement by one");
        a=new Arena();a.Place(0,6,0);a.Cast(1,InputFlags.Ability3,4);a.To(2);
        Need(a.Roster.OriginForPeer(0).X==7 && a.Events(VesperCue.Action.BreakerStep).Single().DurationTicks==10,"actual collision-clipped distance sent to presentation");
        foreach(bool dodge in new[]{false,true}) {
            a=new Arena(maps);a.Vitals.Hit(0,1,80,false);a.Cast(2,InputFlags.Ability4);a.To(34);
            Need(a.HP()==154 && a.Events(VesperCue.Action.WallAnchor).Single().DurationTicks==240,"Q primes one actual Training wall");
            a.Cast(40,InputFlags.Ability3,2);
            var call=a.Events(VesperCue.Action.LessonCall).Single();
            var root=a.Events(VesperCue.Action.WallAnchor).Single();
            Need(call.Tick==40 && call.DurationTicks==15 && call.X==root.X && call.Y==root.Y,"command reuses actual Q anchor and locks impact lane");
            if(dodge) {
                double rad=call.Heading*2*Math.PI/65536;
                a.Place(1,2+(float)Math.Cos(rad)*1.5f,-(float)Math.Sin(rad)*1.5f);
            }
            a.To(54);Need(a.HP()==146 && a.HP(0)==110,"15 tick response window before commanded slam and heal");
            a.To(55);
            Need(a.HP()==(dodge?146:134) && a.HP(0)==(dodge?110:116),"walk out invalidates both damage and healing; successful slam heals six maximum");
            Need(a.Events(VesperCue.Action.TentacleMend).Length==(dodge?0:1),"one successful tentacle can only heal once");
        }
        a=new Arena(maps);a.Cast(1,InputFlags.Ability4);a.To(242);a.Cast(243,InputFlags.Ability3,2);
        Need(a.Events(VesperCue.Action.LessonCall).Length==0,"expired anchor cannot answer");
        a=new Arena(maps);a.Vitals.GainEnergy(0,100);a.Vitals.Hit(0,1,9,false);
        a.Cast(2,InputFlags.Ability7);a.To(36);a.Cast(40,InputFlags.Ability3,2);a.To(55);
        Need(a.Events(VesperCue.Action.LessonSlam).Length==1 && a.Events(VesperCue.Action.TentacleMend).Single().Flags==1,"F primes real terrain and heal rounds once from missing HP");
        foreach(bool dodge in new[]{false,true}) {
            a=new Arena(maps);a.Vitals.Hit(0,1,31,false);
            a.Cast(2,InputFlags.Ability4);a.To(33);a.Cast(34,InputFlags.Ability2);a.To(49);
            a.Cast(50,InputFlags.Ability3);a.To(51);
            var command=a.Events(VesperCue.Action.LessonCall).Single();
            if(dodge) {
                double angle=command.Heading*2*Math.PI/65536f;
                a.Place(1,2f+(float)Math.Cos(angle)*1.5f,-(float)Math.Sin(angle)*1.5f);
            }
            double hp=a.HP();
            a.To(65);
            Need(hp-a.HP()==(dodge?8:12) && a.Events(VesperCue.Action.SpiritSpent).Length==(dodge?1:0) &&
                a.Events(VesperCue.Action.TentacleMend).Single().Flags==4,
                "command selects body before spirit, exactly one damage result and one bounded heal");
        }
        a=new Arena(maps);a.Cast(1,InputFlags.Ability2);a.To(13);
        a.Cast(14,InputFlags.Ability4);a.To(26);
        var wall=a.Events(VesperCue.Action.TentacleCall).Single();
        double heading=wall.Heading*2*Math.PI/65536;
        a.Place(1,2f+(float)Math.Cos(heading)*1.5f,-(float)Math.Sin(heading)*1.5f);
        a.To(44);Need(a.Events(VesperCue.Action.SpiritSpent).Single().Flags==8 &&
            a.HP()==162,"original wall response can strike abandoned spirit once");
        a=new Arena(maps);a.Cast(1,InputFlags.Ability4);a.To(32);
        a.Vitals.Press(1,33,new NativeTrainingInput{Actor=new GameObjectId(202,1),Pressed=InputFlags.Ability5,Held=InputFlags.SelfCast});
        a.Cast(40,InputFlags.Ability3);a.To(55);
        Need(a.HP()==154 && a.Events(VesperCue.Action.LessonCall).Length==0 && a.Energy==0,"guarded dash gives no commanded slam or energy");
    }
    static void StepLandings(string maps)
    {
        foreach(var target in new[]{new Vector2(2,0),new Vector2(3.9f,0),new Vector2(3.45f,.45f)}) {
            var a=new Arena();
            a.Place(1,target.X,target.Y);
            float cursor=target.X==2f?2f:3.5f;
            a.Cast(1,InputFlags.Ability3,cursor);
            var landed=a.Roster.OriginForPeer(0);
            var cue=a.Events(VesperCue.Action.BreakerStep).Single();
            Need(Math.Abs((landed-target).Length()-1.02f)<.002f && landed.X>=0f && landed.X<=cursor &&
                Math.Abs(landed.Y)<.001f,"overlapping endpoint stops on near side, including off-axis contact");
            Need(a.HP()==182 && a.Energy==8 && cue.Flags==8 && cue.X==landed.X && cue.Y==landed.Y &&
                cue.DurationTicks==(int)Math.Round(landed.Length()*10f),"Step damage and cue survive endpoint clearance");
        }
        var drill=new Arena(maps);
        drill.Roster.SetRites(0,"Riptide");drill.Place(1,3.38f,0);
        drill.Cast(1,InputFlags.Ability3,10);
        Need(Math.Abs(drill.Roster.OriginForPeer(0).X-4.5f)<.001f && drill.HP()==182 &&
            drill.Events(VesperCue.Action.BreakerStep).Single().DurationTicks==45,"clean 4.5u Riptide pass-through remains intact");

        // Put Vesper against a physical wall in the actual retail Training map.
        var wall=new Arena(maps);
        wall.Place(1,0,0);
        var foe=wall.Roster.DisplaceTo(1,new Vector2(40f,0));
        var start=wall.Roster.DisplaceTo(0,foe-East*2.5f);
        float wallDistance=wall.Roster.WallDistance(foe,East,2f);
        Need(wallDistance>=.49f && wallDistance<1.2f && (foe-start).Length()>2.49f,"opponent stands against reachable native wall");
        wall.Roster.SetRites(0,"Riptide");
        wall.Cast(1,InputFlags.Ability3,4.5f);
        var result=wall.Roster.OriginForPeer(0);
        Need(Math.Abs((result-foe).Length()-1.02f)<.003f && result.X>start.X && result.X<foe.X &&
            (result-start).Length()<=4.5f && wall.HP()==182 && wall.Energy==8,
            "wall-clipped dash ends body-clear on near side, damages once and cannot push through wall");
    }
    static void StepContactClock(string maps)
    {
        foreach(string outcome in new[]{"hit","shield","miss"}) {
            var a=new Arena(maps);
            if(outcome=="shield")
                a.Vitals.Press(1,90,new NativeTrainingInput{Actor=new GameObjectId(202,1),
                    Pressed=InputFlags.Ability5,Held=InputFlags.SelfCast});
            if(outcome=="miss") a.Place(1,2f,1.6f);
            a.Cast(100,InputFlags.Ability3,3.5f);
            var step=a.Events(VesperCue.Action.BreakerStep).Single();
            var endpoint=a.Roster.OriginForPeer(0);
            double hp=a.HP(),damage=outcome=="hit"?8:0;
            Need(step.Tick==100 && step.Flags==damage && step.Marks==(outcome=="shield"?1:0) && 190-hp==damage && a.Energy==(damage>0?8:0) &&
                Math.Abs(step.X-endpoint.X)<.001f && Math.Abs(step.Y-endpoint.Y)<.001f,
                "Step resolves HP, energy, cue and endpoint on the accepted tick for "+outcome);
            a.Roster.Accept(0,101,new NativeTrainingInput{Actor=new GameObjectId(200,1),Ack=101,
                Held=InputFlags.Move,Movement=new Vector2(0,1)});
            a.Roster.Advance(101);a.To(120);
            Need(a.Roster.OriginForPeer(0).Y>endpoint.Y && a.HP()==hp && a.Events(VesperCue.Action.BreakerStep).Length==1,
                "visual recovery causes neither a second damage application nor a movement lock after "+outcome);
        }
    }
    static void Buffer()
    {
        var a=new Arena();a.Cast(1,InputFlags.Ability1);a.Cast(12,InputFlags.Ability1);a.To(26);
        Need(a.HP()==170 && a.Events(VesperCue.Action.IdolStrike).Last().Tick==16,"four-tick early basic fires once at first legal tick");
        a=new Arena();a.Cast(1,InputFlags.Ability1);a.Cast(11,InputFlags.Ability1);a.To(25);
        Need(a.HP()==180,"earlier input cannot queue a stale cast");
        a=new Arena();a.Cast(1,InputFlags.Ability1);a.Cast(14,InputFlags.Ability1);a.Cast(15,InputFlags.Interrupt);a.To(25);
        Need(a.HP()==180,"interrupt cancels queued follow-up");
    }
    static void ComboWindows(string maps)
    {
        foreach(int press in new[]{5,8,11}) {
            var a=new Arena(maps);
            a.Cast(1,InputFlags.Ability1);
            a.Cast(press,InputFlags.Ability4);
            a.To(10);
            Need(a.Events(VesperCue.Action.IdolCall).Length==0,"pending strike still gets its full windup");
            a.To(11);
            var events=a.Kit.Cues.Select(c=>c.Kind).ToList();
            Need(a.Events(VesperCue.Action.IdolCall).Single().Tick==11 && events.IndexOf(VesperCue.Action.IdolImpact)<events.IndexOf(VesperCue.Action.IdolCall),
                "M1 contact resolves before Q at boundary, mid-window and exact contact tick");
            a.Cast(17,InputFlags.Ability3);a.To(23);
            Need(a.Events(VesperCue.Action.IdolSlam).Single().Tick==23 && a.Events(VesperCue.Action.BreakerStep).Single().Tick==23 &&
                a.Events(VesperCue.Action.LessonCall).Single().Tick==23,"Q into Step begins on first lane contact");
            var call=a.Events(VesperCue.Action.TentacleCall).Single();
            double rad=call.Heading*2*Math.PI/65536;
            a.Place(1,2f+(float)Math.Cos(rad)*1.6f,-(float)Math.Sin(rad)*1.6f);
            a.To(41);
            var slam=a.Events(VesperCue.Action.TentacleSlam).Single();
            Need(slam.Tick==41 && (slam.Flags&128)==0 && (a.Events(VesperCue.Action.LessonSlam).Single().Flags&128)==0,
                "chaining Step never hastens or retargets the two wall tells");
        }
        var b=new Arena(maps);b.Cast(1,InputFlags.Ability1);b.Cast(4,InputFlags.Ability4);b.To(13);
        Need(b.Events(VesperCue.Action.IdolCall).Length==0,"press seven ticks before contact cannot trigger unexpectedly");
        b=new Arena(maps);b.Cast(1,InputFlags.Ability1);b.Cast(5,InputFlags.Ability4);
        b.Cast(7,InputFlags.Ability3|InputFlags.Ability5);
        Need(b.Events(VesperCue.Action.StoneBrace).Single().Tick==7 && b.Vitals.Hit(0,7,8,true)==0,"ready reactive guard wins a simultaneous button edge during a swing");
        b.To(11);Need(b.Events(VesperCue.Action.IdolCall).Single().Tick==11 && b.Events(VesperCue.Action.BreakerStep).Length==0,
            "reactive guard leaves the queued offensive action intact");
        b=new Arena(maps);b.Cast(1,InputFlags.Ability1);b.Cast(5,InputFlags.Ability4);
        b.Cast(6,InputFlags.Ability2,4,West);b.Cast(7,InputFlags.Ability1);b.To(25);
        Need(b.Events(VesperCue.Action.IdolCall).Length==0 && b.Events(VesperCue.Action.SpiritLine).Single().Heading==VesperCue.Angle(-1,0) &&
            b.Events(VesperCue.Action.SpiritAnchor).Length==0,"new eligible input replaces old aim; unavailable cooldown input cannot erase it");
        b=new Arena(maps);b.Place(1,6,0);b.Cast(1,InputFlags.Ability2,6);b.Cast(5,InputFlags.Ability4);b.To(21);
        Need(b.Events(VesperCue.Action.IdolCall).Single().Tick==10 && b.Events(VesperCue.Action.SpiritAnchor).Single().Tick>10,
            "projectile flight proceeds independently after M2 release into Q");
        b=new Arena(maps);b.Vitals.GainEnergy(0,92);b.Cast(1,InputFlags.Ability1);b.Cast(6,InputFlags.Ability7);b.To(10);
        Need(b.Energy==92 && b.Events(VesperCue.Action.IdolsWake).Length==0,"queued ultimate reserves no energy");
        b.To(11);Need(b.Energy==0 && b.Events(VesperCue.Action.IdolsWake).Single().Tick==11,"same-tick basic contact funds ultimate exactly once");
        b.Cast(20,InputFlags.Ability2);b.To(26);
        Need(b.Events(VesperCue.Action.WakeInner).Single().Tick==26 && b.Events(VesperCue.Action.SpiritLine).Single().Tick==26,
            "F releases follow-up when its inner pulse lands");
        b.To(44);
        Need(b.Events(VesperCue.Action.WakeOuter).Single().Tick==44,"outer wave retains its original warning after the combo");
        b=new Arena(maps);b.Vitals.GainEnergy(0,92);b.Cast(1,InputFlags.Ability1,2,West);b.Cast(9,InputFlags.Ability7);b.To(11);
        Need(b.Energy==92 && b.Events(VesperCue.Action.IdolsWake).Length==0,"missed starter cannot pay for buffered finisher");
        b=new Arena(maps);b.Vitals.GainEnergy(0,25);b.Cast(1,InputFlags.EXAbility1);b.Cast(7,InputFlags.Ability1);b.To(22);
        Need(b.Events(VesperCue.Action.IdolStrike).Single().Tick==12 && b.Events(VesperCue.Action.IdolImpact).Single().Tick==22 &&
            b.Energy==8,"Soul Claim releases basic on launch and pays its cost exactly once");
    }
    static void GuardAndAttackInputs(string maps)
    {
        var a=new Arena(maps);
        a.Cast(1,InputFlags.Ability5);
        a.Cast(171,InputFlags.Ability1);          // M1 contact and guard readiness coincide at tick 181.
        a.Cast(176,InputFlags.Ability4);
        a.Cast(178,InputFlags.Ability5);
        a.To(181);
        bool separate=a.Events(VesperCue.Action.IdolCall).Count(c=>c.Tick==181)==1 &&
            a.Events(VesperCue.Action.StoneBrace).Count(c=>c.Tick==181)==1;
        a=new Arena(maps);
        a.Cast(1,InputFlags.EXAbility2|InputFlags.Ability1);a.To(11);
        bool affordable=a.Events(VesperCue.Action.IdolStrike).Count(c=>c.Tick==1)==1 &&
            a.Events(VesperCue.Action.DeepBrace).Length==0 && a.Energy==8;
        a=new Arena(maps);
        a.Cast(1,InputFlags.Ability5);
        a.Cast(50,InputFlags.Ability5|InputFlags.Ability4);
        bool cooldown=a.Events(VesperCue.Action.IdolCall).Count(c=>c.Tick==50)==1 &&
            a.Events(VesperCue.Action.StoneBrace).Length==1;
        Console.WriteLine("Illaoi responsiveness independent queues="+separate+" unfunded EX fallback="+affordable+" cooldown fallback="+cooldown);
        Need(separate && affordable && cooldown,"guard's cooldown buffer must coexist with queued attack; unusable chords must fall through to a valid attack");
        a=new Arena(maps);
        a.Cast(1,InputFlags.Ability5);
        a.Cast(171,InputFlags.Ability1);
        a.Cast(177,InputFlags.EXAbility2);
        a.Cast(178,InputFlags.EXAbility1);
        a.Vitals.GainEnergy(0,17);
        a.To(181);
        Need(a.Events(VesperCue.Action.DeepBrace).Count(c=>c.Tick==181)==1 &&
            a.Events(VesperCue.Action.SoulClaim).Length==0 && a.Energy==0,
            "guard survives later offensive queue and claims the single newly funded EX spend on a timing tie");
        a=new Arena(maps);
        a.Cast(1,InputFlags.Ability5);
        a.Cast(171,InputFlags.Ability1);a.Cast(177,InputFlags.Ability4);a.Cast(178,InputFlags.Ability5);
        a.Cast(179,InputFlags.Interrupt);a.To(190);
        Need(a.Events(VesperCue.Action.StoneBrace).Length==1 && a.Events(VesperCue.Action.IdolCall).Length==0,
            "explicit interrupt cancels both pending channels");
        a=new Arena(maps);a.Vitals.GainEnergy(0,25);
        a.Cast(1,InputFlags.EXAbility2|InputFlags.Ability1);a.To(11);
        Need(a.Events(VesperCue.Action.DeepBrace).Length==1 && a.Events(VesperCue.Action.IdolStrike).Length==0 &&
            a.Energy==0,"funded EX retains priority and a single chord still produces one cast");
        a=new Arena(maps);a.Cast(1,InputFlags.EXAbility2|InputFlags.Ability5|InputFlags.Ability1);
        Need(a.Events(VesperCue.Action.IdolStrike).Length==1 && a.Events(VesperCue.Action.StoneBrace).Length==0 &&
            a.Events(VesperCue.Action.DeepBrace).Length==0,"duplicate EX and base button bits represent one EX intent");
    }
    static void VesselAndWake(string maps)
    {
        foreach(bool walk in new[]{false,true}) {
            var a=new Arena();
            a.Cast(1,InputFlags.Ability2);a.To(12);
            a.Vitals.Hit(0,12,40,false);
            a.Place(1,-4.25f,0);a.To(13);
            var spent=a.Events(VesperCue.Action.SpiritSpent).Single();
            Need(spent.Marks==1 && spent.Flags==0 && spent.DurationTicks==90 && a.HP()==182,
                "breaking the six-unit tether marks the Vessel immediately without health damage");
            a.To(14);
            var call=a.Events(VesperCue.Action.LessonCall).Single();
            Need(call.Marks==1 && call.DurationTicks==18 && call.X< -6.9f && a.Events(VesperCue.Action.WallAnchor).Length==0,
                "Vessel invokes a temporary physical wall without replacing the champion's own wall");
            for(int t=15;t<=32;t++) {
                if(walk) {
                    a.Roster.Accept(1,t,new NativeTrainingInput{Actor=new GameObjectId(202,1),Ack=t,Held=InputFlags.Move,Movement=new Vector2(0,1)});
                    a.Roster.Advance(t);
                }
                a.To(t);
            }
            var slam=a.Events(VesperCue.Action.LessonSlam).Single();
            Need(slam.Marks==1 && slam.Tick==call.Tick+18 && slam.X==call.X && slam.Heading==call.Heading &&
                a.HP()==(walk?182:172) && a.HP(0)==(walk?150:154),"Vessel strike locks a lane, can be walked out of and heals only on a confirmed hit");
            a.To(140);Need(a.Events(VesperCue.Action.LessonCall).Length==1,"one Vessel supplies exactly one wall response");
        }
        var open=new Arena();open.Place(0,-4,0);open.Place(1,-6.5f,0);
        open.Cast(1,InputFlags.Ability2,3,West);open.To(15);open.Place(1,0,0);open.To(106);open.Place(1,5.8f,0);open.To(114);
        Need(open.Events(VesperCue.Action.SpiritSpent).Single().Marks==1 && open.Events(VesperCue.Action.LessonCall).Length==0,
            "waiting out Vessel on open ground prevents a later wall strike");
        var expire=new Arena();expire.Cast(1,InputFlags.Ability2);expire.To(140);
        Need(expire.Events(VesperCue.Action.SpiritSpent).Length==0 && expire.Events(VesperCue.Action.LessonCall).Length==0,
            "intact spirit expires naturally when its owner stays within tether distance");
        var real=new Arena(maps);real.Place(1,0,0);
        var wall=real.Roster.DisplaceTo(1,new Vector2(40,0));
        real.Place(0,wall.X-2.8f,wall.Y);real.Place(1,wall.X-1.2f,wall.Y);
        real.Cast(1,InputFlags.Ability2);real.To(14);real.Place(1,wall.X-.15f,wall.Y+1.6f);
        real.Cast(15,InputFlags.Ability1);real.To(26);
        var nativeCall=real.Events(VesperCue.Action.LessonCall).Single(c=>c.Marks==1);
        var target=real.Roster.OriginForPeer(1);var root=new Vector2(nativeCall.X,nativeCall.Y);var ray=root-target;
        Need(real.Events(VesperCue.Action.SpiritSpent).Single().Flags==8 && ray.Length()<=4f &&
            Math.Abs(real.Roster.WallDistance(target,ray,4.2f)-ray.Length()-.04f)<.03f,
            "shattering a spirit near genuine Training geometry finds a real surface, not a synthetic root");

        var wake=new Arena();wake.Place(1,3,0);wake.Cast(1,InputFlags.Ability3,.5f,West);
        wake.Place(1,.5f,0);wake.Vitals.GainEnergy(0,100);wake.Cast(2,InputFlags.Ability7);wake.To(17);
        var empowered=wake.Events(VesperCue.Action.WallAnchor).Single(c=>c.Marks==2);
        Need(empowered.Tick==17 && empowered.DurationTicks==120,"Wake has to hit a body or a spirit to empower its terrain tentacle");
        wake.Cast(55,InputFlags.Ability3,3.5f);wake.To(61);
        Need(wake.Events(VesperCue.Action.BreakerStep).Length==1,"Wake caps an existing Step cooldown without an immediate reset");
        wake.Cast(62,InputFlags.Ability3,3.5f);
        var fast=wake.Events(VesperCue.Action.LessonCall).Single();
        Need(fast.Tick==62 && fast.Marks==2 && fast.DurationTicks==12,"empowered Step commands a shorter fixed warning");
        double hp=wake.HP();wake.Place(1,.5f,1.2f);wake.To(74);
        Need(wake.HP()==hp && wake.Events(VesperCue.Action.LessonSlam).Single().Marks==2,"empowered tentacle is still dodgeable");
        wake.Place(1,.5f,0);wake.Cast(107,InputFlags.Ability3,3.5f,West);wake.To(119);
        Need(wake.Events(VesperCue.Action.LessonCall).Count(c=>c.Marks==2)==2 &&
            wake.Events(VesperCue.Action.LessonSlam).Last().Tick==119 &&
            (wake.Events(VesperCue.Action.LessonSlam).Last().Flags&128)!=0,"second empowered Step comes back in 45 ticks and deals the regular commanded strike");
        wake.Place(0,-2,0);wake.Cast(152,InputFlags.Ability3,3.5f);wake.To(167);
        Need(wake.Events(VesperCue.Action.LessonCall).Last().Marks==0 && wake.Events(VesperCue.Action.LessonCall).Last().DurationTicks==15,
            "original root still functions normally after its four-second empowerment expires");
        foreach(bool overlap in new[]{false,true}) {
            var a=new Arena();a.Place(1,1.5f,0);a.Cast(1,InputFlags.Ability2);a.To(14);
            if(!overlap) a.Place(1,4.7f,0);
            a.Vitals.GainEnergy(0,100);a.Cast(16,InputFlags.Ability7);a.To(31);
            Need(a.Events(VesperCue.Action.WakeInner).Single().Marks==(overlap?1:2) &&
                a.HP()==(overlap?162:174) && a.Events(VesperCue.Action.SpiritSpent).Length==(overlap?0:1) &&
                a.Events(VesperCue.Action.WallAnchor).Count(c=>c.Marks==2)==1,
                "Wake chooses the body first, or transfers through a separated spirit once; either can empower");
        }
        var guard=new Arena();guard.Vitals.GainEnergy(1,25);
        guard.Vitals.Press(1,1,new NativeTrainingInput{Actor=new GameObjectId(202,1),Pressed=InputFlags.EXAbility2,Held=InputFlags.SelfCast});
        guard.Vitals.GainEnergy(0,100);guard.Cast(2,InputFlags.Ability7);guard.To(40);
        Need(guard.Events(VesperCue.Action.WakeInner).Single().Marks==1 && guard.Events(VesperCue.Action.WakeInner).Single().Flags==0 &&
            guard.Events(VesperCue.Action.WakeOuter).Single().Marks==0 && guard.HP()==190 && !guard.Events(VesperCue.Action.WallAnchor).Any(c=>c.Marks==2),
            "a completely guarded Wake cannot empower; the outer wave does not hit the spent center");
        var miss=new Arena();miss.Place(1,5,0);miss.Vitals.GainEnergy(0,100);miss.Cast(2,InputFlags.Ability7);miss.To(39);
        Need(miss.HP()==190 && !miss.Events(VesperCue.Action.WallAnchor).Any(c=>c.Marks==2),"evading both zones leaves only an ordinary root");
        var replaced=new Arena();
        replaced.Place(1,3.3f,0);replaced.Vitals.GainEnergy(0,100);replaced.Cast(1,InputFlags.Ability7);
        replaced.Cast(20,InputFlags.Ability4,1.5f);replaced.To(34);
        Need(replaced.Events(VesperCue.Action.WakeOuter).Single().Flags==20 &&
            replaced.Events(VesperCue.Action.WallAnchor).Count(c=>c.Marks==0)==2 &&
            !replaced.Events(VesperCue.Action.WallAnchor).Any(c=>c.Marks==2),
            "replacing the primed root between Wake pulses cannot empower an unrelated Q root");
        var isolated=new Arena(null,delegate(Vector2 point,Vector2 towards,float reach) {
            // A single impassable wall bounds the north of an otherwise open arena.
            if(towards.Length()<.0001f || towards.Y<=0) return float.PositiveInfinity;
            float d=(7f-point.Y)/towards.Normalized.Y;
            return d>=0f && d<=reach?d:float.PositiveInfinity;
        });
        isolated.Cast(1,InputFlags.Ability4);isolated.To(32);
        isolated.Place(0,-5,-5);isolated.Place(1,-4,-5);isolated.Vitals.GainEnergy(0,100);
        isolated.Cast(33,InputFlags.Ability7);isolated.To(66);
        Need(isolated.Events(VesperCue.Action.WakeInner).Single().Flags==20 &&
            isolated.Events(VesperCue.Action.WallAnchor).Length==1 && isolated.Events(VesperCue.Action.WallAnchor)[0].Marks==0,
            "Wake hitting in open ground cannot empower a distant Q root it failed to prime");
        var locked=new Arena(maps);locked.Cast(1,InputFlags.Ability4);locked.To(32);
        locked.Cast(35,InputFlags.Ability3,2);var tell=locked.Events(VesperCue.Action.LessonCall).Single();
        locked.Kit.CommandTentacle(36,new Vector2(80,80));locked.Kit.CommandTentacle(37,new Vector2(1,1));locked.To(50);
        var impact=locked.Events(VesperCue.Action.LessonSlam).Single();
        Need(locked.Events(VesperCue.Action.LessonCall).Length==1 && impact.Heading==tell.Heading && impact.X==tell.X &&
            impact.Y==tell.Y && impact.Tick==tell.Tick+15 && (impact.Flags&128)!=0,
            "neither an invalid nor a later valid command can corrupt a pending lane");
    }
    public static void Run(string maps)
    {
        Spirits();Defense();Areas();Lesson(maps);StepLandings(maps);StepContactClock(maps);Buffer();ComboWindows(maps);
        GuardAndAttackInputs(maps);
        VesselAndWake(maps);
        Console.WriteLine("PASS: spirit tether break, Vessel terrain response, plain-walk counterplay and open-ground expiry, hit-confirmed Wake and empowered Step.");
        Console.WriteLine("PASS: buffered Illaoi combos, reactive guard, contact ordering, movement counterplay, independent projectile and ring releases, energy at contact.");
        Console.WriteLine("PASS: Illaoi full kit, all four rites, spirit priorities, directional mitigation, terrain-checked commanded slam, dodge/heal, paid casts, buffer and ring edges.");
    }
}
