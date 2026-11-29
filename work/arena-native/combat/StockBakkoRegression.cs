using System;
using Point = StockBakkoCombat.Point;
using Slot = StockBakkoCombat.Slot;

class StockBakkoRegression
{
    static void Check(bool ok,string problem){if(!ok) throw new Exception(problem);}
    static bool Close(double a,double b){return Math.Abs(a-b)<1e-7;}
    static readonly Point East=new Point(1,0), West=new Point(-1,0);

    static void TwoVersusTwo(StockBakkoRules rules)
    {
        var r=new StockBakkoRoom(rules);
        r.Add(40,0,new Point(0,0),.7,100);
        r.Add(60,0,new Point(1.5,0),.7,100);
        r.Add(70,1,new Point(1.6,.4),.7,100);
        r.Add(80,1,new Point(1.7,-.4),.7,100);
        Check(r.Press(40,Slot.WarAxe,East),"cannot cast");
        r.Advance(10);
        Check(r[70].Health==100,"early hit");
        r.Advance(11);
        Check(r[60].Health==100 && r[70].Health==91 && r[80].Health==91,"team or cleave");
        Check(r[40].Combat.Charges==1 && r[40].Combat.Energy==6,"one resource award per cleave");
        Check(!r.Press(40,Slot.WarAxe,East),"recovery skipped");
        r.Advance(17);
        Check(r.Press(40,Slot.WarAxe,West),"miss cast");
        r.Advance(28);
        Check(r[40].Combat.Charges==1 && r[70].Health==91,"miss gained a charge");
        Console.WriteLine("2v2: both enemies 100 -> 91; ally 100; one charge and 6 energy; back-facing miss.");
    }
    static void ThreeVersusThree(StockBakkoRules rules)
    {
        var r=new StockBakkoRoom(rules);
        r.Add(1,0,new Point(0,0),.7,130);
        r.Add(2,0,new Point(.75,0),.7,130);
        r.Add(3,0,new Point(3.5,0),.7,130);
        r.Add(6,1,new Point(1.8,0),.7,130);
        r.Add(8,1,new Point(8,0),.7,130);
        r.Add(9,1,new Point(-3,0),.7,130);
        for(int swing=0;swing<4;++swing) {
            Check(r.Press(1,Slot.WarAxe,East),"charge cycle");
            r.Advance(r.Tick+17);
        }
        Check(r[1].Combat.Charges==3 && r[6].Health==94,"charge cap");
        r.Move(6,new Point(5,0));
        Check(r.Press(1,Slot.BloodAxe,East) && r.Cancel(1),"cancel blood");
        Check(r[1].Combat.Charges==3 && r[1].Combat.BloodReady==0,"cancel consumed resources");
        Check(r.Press(1,Slot.BloodAxe,East),"launch blood");
        int start=r.Tick;
        r.Advance(start+14);
        Check(r[1].Combat.Charges==3 && r[6].Health==94,"early release");
        r.Advance(start+15);
        Check(r[1].Combat.Charges==0 && r[6].Health==94,"release state");
        double ready=r[1].Combat.BloodReady;
        r.Advance(start+19);
        Check(r[6].Health==94,"early projectile hit");
        r.Advance(start+20);
        Check(r[6].Health==66 && r[2].Health==130 && r[3].Health==130 && r[8].Health==130,"projectile did not hit nearest hostile for 28");
        r.Move(6,new Point(1.6,0));
        r.Advance(start+22);
        Check(r.Press(1,Slot.WarAxe,East),"post projectile swing");
        r.Advance(start+33);
        Check(Close(r[1].Combat.BloodReady,ready-.6),"melee cooldown reduction");
        Check(!r.Press(1,Slot.BloodAxe,East),"premature recast");
        Console.WriteLine("3v3: charge capped at 3; cancel preserved it; axe flew through two allies, hit closest enemy for 28. Next melee shortened Blood Axe cooldown by 0.60 s.");
    }
    static void ObstructionAndDodge(StockBakkoRules rules)
    {
        var r=new StockBakkoRoom(rules);
        r.Add(1,0,new Point(0,0),.7,100);r.Add(2,1,new Point(2.5,0),.7,100);
        r.Terrain=(p,h,n)=>Math.Max(0,1-p.X);
        Check(r.Press(1,Slot.WarAxe,East),"wall swing");
        r.Advance(17);
        Check(r[2].Health==100 && r[1].Combat.Charges==0,"melee through wall");
        Check(r.Press(1,Slot.BloodAxe,East),"wall cast"); r.Advance(50);
        Check(r[2].Health==100,"projectile through wall");
        r.Terrain=(p,h,n)=>double.PositiveInfinity;
        r.Move(2,new Point(8,0)); r.Advance(138);
        Check(r.Press(1,Slot.BloodAxe,East),"dodge cast"); r.Advance(155);
        r.Move(2,new Point(8,2)); r.Advance(170);
        Check(r[2].Health==100 && r[1].Combat.Energy==0,"shot tracks target despite sidestep");
        Console.WriteLine("Map blocked melee and projectile. A post-release sidestep avoided the shot.");
    }
    static void Simultaneous(StockBakkoRules rules)
    {
        var r=new StockBakkoRoom(rules);
        r.Add(1,0,new Point(0,0),.7,9); r.Add(2,1,new Point(1.5,0),.7,9);
        Check(r.Press(1,Slot.WarAxe,East) && r.Press(2,Slot.WarAxe,West),"simultaneous press");
        r.Advance(11);
        Check(r[1].Health==0 && r[2].Health==0 && !r.Press(1,Slot.WarAxe,East),"same-tick trade");
        Console.WriteLine("Two simultaneous lethal hits both resolved on tick 11.");
    }
    static void Main(string[] args)
    {
        var rules=StockBakkoRules.Load(args[0]);
        Check(rules.WarObject==1640974659 && rules.BloodObject==143096614 && Close(rules.BloodRadius,.4),
              "incorrect stock records");
        TwoVersusTwo(rules); ThreeVersusThree(rules); ObstructionAndDodge(rules); Simultaneous(rules);
    }
}
