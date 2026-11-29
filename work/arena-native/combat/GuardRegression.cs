using System;
using System.Linq;
using System.Collections.Generic;
using Point=StockBakkoCombat.Point;
using Slot=StockBakkoDefense.Slot;
class GuardRegression
{
    static readonly Point East=new Point(1,0),West=new Point(-1,0);
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    static StockBakkoDefense.Body Body(int peer,int team,Point p){return new StockBakkoDefense.Body{Peer=peer,Team=team,Position=p,Alive=true,Radius=.7};}
    static void Main(string[] args) {
        var r=StockBakkoRules.Load(args[0]);
        var g=new StockBakkoDefense(r,0,1);
        var bodies=new List<StockBakkoDefense.Body>();
        int stunned=-1,expires=-1;
        g.Stun=(p,t)=>{stunned=p;expires=t;};
        Check(g.Press(0,Slot.Bulwark,East),"raise");
        g.Advance(2,new Point(),bodies);Check(!g.Guarding,"pending");
        g.Advance(3,new Point(),bodies);
        Check(!g.BlocksMelee(3,1,1,East)&&!g.BlocksMelee(3,2,2,West)&&g.BlocksMelee(3,2,2,East) &&
            stunned==2&&expires==48,"only front hostile melee earns 1.5s stun");
        var reflect=g.Probe(4,2,new Point(3,0),West,3,.3);
        Check(reflect!=null && Math.Abs(reflect.Along-1.45)<1e-6 && reflect.Heading.Dot(East)>.999 &&
            g.Probe(4,1,new Point(3,0),West,3,.3)==null && g.Probe(4,2,new Point(-3,0),East,3,.3)==null,"frontal shield owns finite sweep");
        g.Aim(West);g.Advance(4,new Point(),bodies);
        Check(g.Direction.Dot(East)>.98,"bounded guard rotation");
        g.Advance(48,new Point(),bodies);Check(!g.Guarding && !g.Press(242,Slot.Bulwark,East) &&
            g.Press(243,Slot.Bulwark,East),"expiry and cooldown");
        g.Cancel(244);Check(!g.Busy,"interrupt windup");
        Dash(r,false,9);Dash(r,true,6);Dash(r,true,20);OriginalSlam(r);
        var th=StockThornRules.Load(args[0]);FriendlyMelee(r,th);ReflectBlood(r);ReflectDire(r,th);
        Console.WriteLine("Bakko guard/dash PASSED: ramp, expiry, turning, friendly/rear exceptions, melee stun, single-target carry, wall slam vs open escape; Blood Axe and Dire Thorns physically crossed back and hit original caster.");
    }
    static void OriginalSlam(StockBakkoRules r)
    {
        var d=new StockBakkoDefense(r,0,1);
        Point center=new Point(-21.5981522,1.04222763), victim=new Point(-22.10,4.61);
        var dummy=Body(1,2,victim);dummy.Radius=.6;
        d.CanPaySlam=()=>true;d.PaySlam=()=>true;
        d.Move=(seat,to)=>{center=to;return to;};
        int hits=0,impact=-1;
        d.Damage=(seat,amount)=>{Check(seat==1 && amount==12,"original EX contact damage");hits++;};
        d.PushTarget=(tick,seat,origin,dir)=>impact=tick;
        d.Press(0,Slot.ShieldSlam,new Point(-22.51,6.97)-center);
        for(int tick=0;tick<25;tick++)d.Advance(tick,center,new[]{dummy});
        Check(hits==1 && impact-d.ReleaseTick==4 && (center-new Point(-22.0537338,3.986999)).Length<.01,
              "v409 original Shield Slam contact tick and caster stop position");
    }
    static void FriendlyMelee(StockBakkoRules r,StockThornRules th)
    {
        var guard=new StockBakkoDefense(r,1,2);
        guard.Press(0,Slot.Bulwark,West);guard.Advance(3,new Point(2,0),new StockBakkoDefense.Body[0]);
        var bakko=new StockBakkoCombat(r);
        var enemy=new[]{new StockBakkoCombat.Target{Peer=1,Position=new Point(2,0),Radius=.7}};
        bakko.MeleeDenied=p=>guard.BlocksMelee(10,0,1,new Point());
        bakko.ApplyDamage=(p,slot,n)=>{throw new Exception("blocked axe damaged guard");};
        bakko.Press(StockBakkoCombat.Slot.WarAxe,East);bakko.Advance(.5,new Point(),enemy);
        Check(bakko.Energy==0 && bakko.Charges==0,"shield grants no melee resources");
        var thorn=new StockThornCombat(th,0,1);
        thorn.MeleeDenied=p=>guard.BlocksMelee(12,0,1,new Point());
        thorn.GainEnergy=n=>{throw new Exception("blocked claw generated energy");};
        thorn.Released=release=>Check(release.Targets.Count==0 && !release.GrippedPeer.HasValue,"blocked claw has no targets");
        thorn.Press(0,East);thorn.Advance(12,new Point(),new[]{new StockThornCombat.Body{Peer=1,Team=2,Position=new Point(2,0),Radius=.7,Alive=true}});
        var dasher=new StockBakkoDefense(r,0,1);
        dasher.MeleeDenied=p=>guard.BlocksMelee(10,0,1,new Point());
        dasher.Press(0,Slot.ShieldDash,East);
        Point origin=new Point();dasher.Move=(p,wanted)=>{origin=wanted;return origin;};
        for(int t=0;t<20;t++)dasher.Advance(t,origin,new[]{Body(1,2,new Point(2,0))});
        Check(!dasher.Dashing && dasher.Companion<0 && origin.X<2,"shield interrupts incoming grab");
    }
    static void Dash(StockBakkoRules r,bool enemy,double wall) {
        var d=new StockBakkoDefense(r,0,1);
        var pos=new[]{new Point(0,0),new Point(1,0),new Point(2.3,0),new Point(2.2,2)};
        int taken=0,stunUntil=0,gain=0,carries=0;
        d.Terrain=(p,h,n)=>h.X>0 && (wall-p.X)/h.X<=n?(wall-p.X)/h.X:double.PositiveInfinity;
        d.Move=(peer,p)=>{pos[peer]=p;return p;};d.Damage=(peer,n)=>{Check(peer==2,"only carried enemy slammed");taken+=n;};
        d.Stun=(p,t)=>stunUntil=t;d.GainEnergy=n=>gain+=n;
        d.SpawnStatus=s=>{if(s.Type==r.CarryObject)carries++;};
        d.Press(0,Slot.ShieldDash,East);
        for(int t=1;t<=24;t++) {
            d.Advance(t,pos[0],new[]{Body(0,1,pos[0]),Body(1,1,pos[1]),Body(2,enemy?2:1,pos[2]),Body(3,2,pos[3])});
            if(!enemy && d.Dashing) {
                // Independent Mount Araz cast 3292, cumulative distances.
                int elapsed=t-d.ReleaseTick;
                if(elapsed==1)Check(Math.Abs(pos[0].X-.6407)<.008,"dash first movement tick");
                if(elapsed==5)Check(Math.Abs(pos[0].X-2.8829)<.008,"dash acceleration profile");
                if(elapsed==10)Check(Math.Abs(pos[0].X-4.4719)<.008,"dash deceleration profile");
            }
        }
        Check(!d.Dashing && (enemy?carries==1:carries==0) && pos[1].X==1 && pos[3].Y==2,"non-hostiles and lateral misses");
        if(enemy && wall==6)Check(taken==12&&gain==6&&stunUntil>21 && pos[2].X<=5.30001 && pos[0].X<=3.80001,"wall slam");
        else Check(taken==0 && gain==0 && Math.Abs(pos[0].X-4.8)<1e-6 && (!enemy||pos[2].X>6),"open dash: carry without damage");
    }
    static void ReflectBlood(StockBakkoRules r){
        var room=new StockBakkoRoom(r);var g=new StockBakkoDefense(r,1,2);
        room.Add(0,1,new Point(0,0),.7,100);room.Add(1,2,new Point(4,0),.7,100);room.Add(2,2,new Point(1,1.8),.7,100);
        room[0].Combat.ProbeShield=(source,p,h,len,rad)=>g.Probe(room.Tick,room[source].Team,p,h,len,rad);
        int reflected=0;room[0].Combat.BloodRedirected=(reflectedAt,t)=>{Check(reflectedAt.Peer==1,"shield owner");reflected++;};
        g.Press(0,Slot.Bulwark,West);room.Press(0,StockBakkoCombat.Slot.BloodAxe,East);
        for(int t=1;t<=45;t++){g.Advance(t,room[1].Position,new StockBakkoDefense.Body[0]);room.Advance(t);}
        Check(reflected==1 && room[0].Health==84 && room[1].Health==100 && room[2].Health==100 && room[0].Combat.Energy==0 && room[1].Combat.Energy==r.BloodEnergy,"reflected axe owns score and friendly filtering");
    }
    static void ReflectDire(StockBakkoRules r,StockThornRules thornRules){
        var g=new StockBakkoDefense(r,1,2);var t=new StockThornCombat(thornRules,0,1);
        var actors=new[]{new StockThornCombat.Body{Peer=0,Team=1,Position=new Point(0,0),Radius=.7,Alive=true},
                         new StockThornCombat.Body{Peer=1,Team=2,Position=new Point(4,0),Radius=.7,Alive=true}};
        t.ProbeShield=(source,p,h,len,rad)=>g.Probe(now,actors[source].Team,p,h,len,rad);
        int n=0,burst=0,energy=0;double dot=0,healing=0;
        t.DireRedirected=(id,info,traveled)=>n++;
        t.VolleyHit=(src,dst,projectile,dmg)=>{Check(src==1&&dst==0,"new hostile team");burst+=dmg;};
        t.HasParasiticStems=src=>src==0;
        t.DrainDamage=(src,dst,dmg)=>{Check(src==1&&dst==0,"drain ownership");dot+=dmg;};
        t.DrainHeal=(src,hp)=>{Check(src==1,"reflected healing");healing+=hp;};t.RedirectEnergy=(src,e)=>energy+=e;
        t.Damage=(peer,dmg)=>{throw new Exception("unreflected");};
        g.Press(0,Slot.Bulwark,West);t.PressDire(0,East);
        for(now=1;now<=175;now++){g.Advance(now,actors[1].Position,new StockBakkoDefense.Body[0]);t.Advance(now,actors[0].Position,actors);}
        Check(n==2 && burst==24 && dot==6 && healing==10 && energy==10,"reflected thorns transfer status, healing and energy");
    }
    static int now;
}
