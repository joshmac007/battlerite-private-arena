using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Point=StockBakkoCombat.Point;

internal static class ThornRegression
{
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static StockThornCombat.Body Body(int peer,int team,double x,double y,bool alive=true){
        return new StockThornCombat.Body{Peer=peer,Team=team,Position=new Point(x,y),Alive=alive,Radius=.7};
    }
    static void Volley(StockThornRules rules)
    {
        var c=new StockThornCombat(rules,0,1);
        var bodies=new List<StockThornCombat.Body>{Body(0,1,0,0),Body(1,1,1,0),Body(2,2,4.5,0),Body(3,2,0,4.5)};
        var hits=new int[4];var dots=new double[4];double heal=0;int energy=0,marks=0,started=-1,stopped=-1;
        var launches=new List<StockThornCombat.Flight>();var ends=new List<int?>();
        c.Damage=(p,n)=>hits[p]+=n;c.DrainDamage=(source,p,n)=>dots[p]+=n;c.DrainHeal=(source,n)=>heal+=n;c.GainEnergy=n=>energy+=n;
        c.ChannelStarted=t=>started=t;c.ChannelStopped=t=>stopped=t;
        c.Launched=launches.Add;c.Stopped=(id,p,seconds)=>{Check(seconds>=0 && seconds<.4,"flight time");ends.Add(p);};
        c.BarbsApplied=(source,p,skill)=>marks++;
        var east=new Point(1,0);var origin=new Point();
        Check(c.PressDire(0,east) && c.Index==6 && !c.Press(1,east),"Dire cast shares primary windup");
        for(int t=1;t<=170;t++){
            if(t==35)c.Aim(new Point(0,1));
            c.Advance(t,origin,bodies);
            if(t==23)Check(c.Post(t) && c.MovementFraction==.65,"native post clip");
            if(t==25)Check(!c.Active(t) && c.MovementFraction==.65 && !c.Press(t,east),"stock pose clears before second projectile; channel still owns controls");
        }
        Check(started==18 && stopped==38 && launches.Count==2 && launches[0].LaunchedAt==19 &&
            launches[1].LaunchedAt==38 && launches[0].Start.X==.5 && launches[1].Start.Y==.5,"authored and recorded channel");
        Check(ends.Count==2 && ends[0]==2 && ends[1]==3 && hits[2]==12 && hits[3]==12 && dots[2]==6 && dots[3]==6 &&
            hits[1]==0 && marks==2 && energy==10 && heal==20,"separately aimed bolts, 4s owned drain and self-heal");
        Check(!c.PressDire(197,east) && c.PressDire(198,east),"6s release cooldown");
        c.Aim(east);
        for(int t=199;t<=360;t++)c.Advance(t,origin,bodies);
        Check(hits[2]==36 && dots[2]==12 && heal==30 && energy==20,"refresh before first pulse does not stack");
        c.Terrain=(o,h,n)=>.2;
        Check(c.PressDire(397,east),"next round");
        for(int t=398;t<=418;t++)c.Advance(t,origin,bodies);
        Check(c.Cancel(419) && stopped==419,"channel interruption");
        for(int t=419;t<=455;t++)c.Advance(t,origin,bodies);
        Check(launches.Count==5 && !ends[4].HasValue && heal==30 && energy==20,"wall and channel interruption");
        Console.WriteLine("Dire Thorns: original two release timings, mid-channel aim adjustment, 6s cooldown, separate enemy contacts, ally filtering, 4s nonstacked drain, cancellation and wall miss passed.");
    }
    static void Barrage(StockThornRules rules,bool stems)
    {
        int energy=24,direct=0,ended=-1,applications=0;
        double periodic=0,heal=0;
        var c=new StockThornCombat(rules,0,1);
        var aim=new Point(1,0);var bodies=new[]{Body(1,2,4,0),Body(2,1,2,0)};
        c.CanAfford=cost=>energy>=cost;
        c.SpendEnergy=cost=>{if(energy<cost)return false;energy-=cost;return true;};
        c.Damage=(p,amount)=>{Check(p==1,"barrage friendly fire");direct+=amount;};
        c.BarbsApplied=(source,p,skill)=>{Check(source==0 && p==1 && skill==rules.Barrage,"barrage status source");applications++;};
        c.HasParasiticStems=source=>source==0 && stems;
        c.DrainDamage=(source,p,amount)=>{Check(source==0 && p==1 && amount==(stems?2.5:1.5),"Barbs pulse");periodic+=amount;};
        c.DrainHeal=(source,h)=>{Check(source==0 && h==(stems?3.25:2.5),"Barbs healing pulse");heal+=h;};
        c.GainEnergy=g=>energy+=g;
        var shots=new List<int>();
        c.Launched=f=>{Check(f.Skill==rules.Barrage && f.Skill.Range==9 && f.Skill.Speed==28,"wrong EX projectile");shots.Add(f.LaunchedAt);};
        c.ChannelStopped=t=>ended=t;
        Check(!c.PressDire(0,aim,true),"unpaid EX");
        energy=25;
        Check(c.PressDire(1,aim,true) && c.Cancel(2) && energy==25,"cancelled EX windup");
        Check(c.PressDire(3,aim,true) && c.Index==7,"EX owner binding");
        for(int t=4;t<198;t++){
            c.Advance(t,new Point(),bodies);
            if(t==20)Check(energy==25 && c.Winding,"spent before release");
            if(t==21)Check(energy==0 && c.VolleyReadyTick==201,"EX energy or shared cooldown");
        }
        Check(shots.SequenceEqual(new[]{22,30,40,50}) && ended==50,"four original release offsets");
        Check(applications==4 && direct==48 && periodic==(stems?10:6) && heal==(stems?13:10) && energy==0,"EX hits and single refreshed drain");
        Check(!c.PressDire(200,aim) && c.PressDire(201,aim),"EX did not share base cooldown");
        Console.WriteLine("Thorn Barrage: 25 energy on release, four 12-damage hits, refreshed Barbs, no energy gain, shared cooldown.");
    }
    static void OriginalBarrage(StockThornRules rules,string fixture,bool stems)
    {
        var c=new StockThornCombat(rules,0,1);int age=0,energy=100;double hp=60;
        c.HasParasiticStems=source=>source==0 && stems;
        var aim=new Point(1,0);
        c.CanAfford=n=>energy>=n;c.SpendEnergy=n=>{energy-=n;return true;};
        c.Launched=f=>Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "shot {0} {1:R} {2:R} {3:R} {4:R} {5:R} {6:R}", age,
            f.Start.X,f.Start.Y,f.Heading.X,f.Heading.Y,f.Skill.Speed,f.Skill.Radius));
        c.Damage=(p,n)=>{hp-=n;Console.WriteLine("hit "+age+" "+hp);};
        c.DrainDamage=(source,p,n)=>{hp-=n;Console.WriteLine("drain "+age+" "+hp.ToString(CultureInfo.InvariantCulture));};
        c.ChannelStopped=t=>Console.WriteLine("end "+age);
        Check(c.PressDire(0,aim,true),"original barrage input");
        foreach(string line in File.ReadLines(fixture)){
            var v=Array.ConvertAll(line.Split('\t'),s=>double.Parse(s,CultureInfo.InvariantCulture));
            age=(int)v[0];var origin=new Point(v[1],v[2]);
            if(v[5]!=0 || v[6]!=0)c.Aim(new Point(v[5],v[6]));
            var dummy=new StockThornCombat.Body{Peer=1,Team=2,Position=new Point(v[3],v[4]),Radius=.6,Alive=hp>0};
            c.Advance(age+18,origin,new[]{dummy});
        }
    }
    static void Main(string[] args)
    {
        var rules=StockThornRules.Load(args[0]);
        if(args.Length>=3 && args[1]=="--original-barrage"){OriginalBarrage(rules,args[2],args.Length==4 && args[3]=="--stems");return;}
        Check(rules.MaxHealth==260 && rules.MapRadius==.7 && rules.SpellRadius==.7,"retail body");
        var c=new StockThornCombat(rules,0,1);
        var bodies=new List<StockThornCombat.Body>{Body(0,1,0,0),Body(1,1,1,0),Body(2,1,1,0),
            Body(3,2,2.4,0),Body(4,2,1.8,.4),Body(5,2,2,0,false)};
        int[] damage=new int[6];
        int energy=0,heal=0,pullCount=0;
        Point destination=new Point();
        c.Damage=(peer,hp)=>damage[peer]+=hp;c.GainEnergy=n=>energy+=n;c.Heal=n=>heal+=n;
        c.PullTo=(peer,p)=>{Check(peer==3,"only intercepted hostile is pulled");destination=p;pullCount++;};
        var releases=new List<StockThornCombat.Release>();
        c.Released=releases.Add;
        Point origin=new Point(),east=new Point(1,0);
        Check(c.Press(10,new Point(0,1)) && !c.Press(11,east) && c.Index==0,"first cast");
        c.Aim(east); // latest legal aim before release
        c.Advance(21,origin,bodies);
        Check(c.Winding && damage[3]==0 && releases.Count==0,"12 tick first windup");
        c.Advance(22,origin,bodies);
        Check(!c.Winding && c.Post(29) && damage[3]==13 && damage[4]==13 && energy==6,"opening cleave");
        Check(!c.Press(29,east) && c.Press(30,east) && c.Index==1,"second follows recovery");
        c.Advance(42,origin,bodies);
        Check(damage[3]==26 && damage[4]==26 && energy==12,"second cleave");
        Check(c.Press(50,east) && c.Index==5,"third native cast index");
        bodies[3]=Body(3,2,3.35,0);bodies[4]=Body(4,2,3.3,1.6);
        c.Advance(64,origin,bodies);Check(damage[3]==26,"last windup");
        c.Advance(65,origin,bodies);
        Check(releases[2].GrippedPeer==3 && damage[3]==42 && damage[4]==26 && heal==6 &&
            energy==18 && pullCount==1 && Math.Abs(destination.X-1.85)<.00001,"Root Grip line, heal and pull");
        Check(damage[0]==0 && damage[1]==0 && damage[2]==0 && damage[5]==0,"allies, owner, dead ignored");
        Check(!c.Press(75,east) && c.Press(76,east) && c.Index==0,"third recovery and cycle");
        c.Terrain=(o,h,len)=>.2;c.Advance(88,origin,bodies);
        Check(energy==18 && releases[3].Targets.Count==0,"occluded miss leaves resources alone");
        Check(c.Press(123,east) && c.Index==1 && c.Cancel(),"within chain timeout");
        Check(c.Press(124,east) && c.Index==0 && c.Cancel(),"chain reset at authored 1.2s");
        c.Advance(200,origin,bodies);
        Check(releases.Count==4 && !c.Active(200),"interruption does not release or advance");
        Check(!c.Press(201,new Point(double.NaN,0)),"nonfinite aims refused");
        Volley(rules);
        Barrage(rules,false);
        Barrage(rules,true);
        Console.WriteLine("v410 Thorn 3v3 chain: 13/13/16, 6 energy per landed cast, Root Grip pulled one hostile by 1.5 and healed once for 6. Team/death/terrain/aim/cancel/timeout/recoveries passed.");
    }
}
