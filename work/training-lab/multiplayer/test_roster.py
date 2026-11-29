import json
from pathlib import Path
import unittest
from match import Match
from roster import RITES, ROSTER, loadout

TUNING=json.loads((Path(__file__).resolve().parents[3]/"outputs/Vesper.json").read_text())

def duel(champion="vesper", rites=None):
    events=[]
    game=Match(TUNING,events.append)
    p=game.join("Caster",champion,rites or list(RITES[champion])[:2])
    other=game.join("Target","nacre",["thick_shell","clear_water"])
    p.ready=other.ready=True
    game.tick(10,0);game.tick(12,0)
    return game,p,other,events

class RosterTest(unittest.TestCase):
    def test_all_roster_casts(self):
        for champion,kit in ROSTER.items():
            for slot in kit:
                with self.subTest(champion=champion,slot=slot):
                    g,p,o,events=duel(champion)
                    p.hp=60
                    o.pos=(0,-1); p.energy=100
                    if slot=="f":p.marks,p.marks_until=3,30
                    if kit[slot].kind=="recall":p.echo,p.echo_until=(0,2),30
                    g.cast(p,slot,(0,1),13)
                    e=events[-1]
                    self.assertEqual((e["kind"],e["spell"]),("cast",kit[slot].name))
                    if kit[slot].power: self.assertLess(o.hp,100)
                    if kit[slot].healing: self.assertGreater(p.hp,60)
                    if kit[slot].shield: self.assertGreater(p.guard,0)
                    if kit[slot].kind in ("dash","echo_dash","recall"):self.assertNotEqual(p.pos,(0,-2.2))
                    if kit[slot].slow:self.assertGreater(o.slow_until,13)
                    if kit[slot].shove:self.assertNotEqual(o.pos,(0,-1))

    def test_battlerites_change_outcomes(self):
        def outcome(c, pair, slot):
            g,p,o,_=duel(c,pair)
            p.hp=40
            o.pos=(0,2) if slot in ("secondary","ex2") else (0,0)
            if slot=="q" and c=="vesper":p.echo,p.echo_until=(0,2),30
            g.cast(p,slot,(0,1),13)
            return p,o
        v=list(RITES["vesper"]); n=list(RITES["nacre"])
        p,o=outcome("vesper",v[:2],"primary"); _,base=outcome("vesper",v[2:],"primary")
        self.assertEqual(base.hp-o.hp,2)
        self.assertEqual(outcome("vesper",v[:2],"travel")[0].echo_until-outcome("vesper",v[2:],"travel")[0].echo_until,2)
        self.assertEqual(outcome("vesper",v[2:],"q")[0].guard,6)
        self.assertEqual(outcome("vesper",v[2:],"r")[0].hp-outcome("vesper",v[:2],"r")[0].hp,5)
        self.assertEqual(outcome("nacre",n[2:],"primary")[1].hp-outcome("nacre",n[:2],"primary")[1].hp,2)
        for s in ("secondary","ex2"):
            target=outcome("nacre",n[:2],s)[1]
            base=outcome("nacre",n[2:],s)[1]
            self.assertAlmostEqual(base.pos[1]-target.pos[1],.9)
        self.assertEqual(outcome("nacre",n[2:],"q")[0].guard-outcome("nacre",n[:2],"q")[0].guard,6)
        self.assertEqual(outcome("nacre",n[2:],"r")[0].haste_until,15)
        self.assertEqual(outcome("nacre",n[:2],"r")[0].haste_until,0)

    def test_shields_recovery_misses_costs_and_rounds(self):
        g,p,o,ev=duel()
        g.cast(o,"q",(0,0),13);self.assertEqual(o.guard,24)
        g.cast(p,"primary",(1,0),13);self.assertEqual((o.hp,o.guard),(100,24))
        g.cast(p,"primary",(0,1),14);self.assertEqual((o.hp,o.guard),(100,14))
        g.tick(17,.04);self.assertEqual(o.guard,0)
        p.energy=24;count=len(ev);g.cast(p,"ex2",(0,1),17);self.assertEqual(len(ev),count)
        p.energy=25;g.cast(p,"ex2",(0,1),17);self.assertEqual(p.energy,0)
        count=len(ev);g.cast(p,"secondary",(0,1),17.1);self.assertEqual(len(ev),count)
        o.hp=99;o.slow_until=27;g.cast(o,"r",(0,1),18);self.assertEqual((o.hp,o.slow_until),(100,0))
        o.hp=1;g.cast(p,"primary",(0,1),19);self.assertEqual(g.phase,"interval")
        g.tick(23,.04);g.tick(26,.04);self.assertEqual((g.round,o.hp,p.energy),(2,100,25))
        o.hp=1;g.cast(p,"primary",(0,1),27);self.assertEqual((g.phase,p.score),("finished",2))
        g.leave(o);self.assertEqual((g.phase,p.score),("lobby",0))

    def test_validation(self):
        for champ,rites in (("other",[]),("nacre",["thick_shell"]*2),("vesper",["long_memory","thick_shell"])):
            with self.assertRaises(ValueError):loadout(champ,rites)

    def test_teams_aim_support_and_rematch(self):
        for size in (2,3):
            g=Match(TUNING,lambda e:None,size)
            group=[g.join(str(i),"lucie" if i==0 else "nacre",["focus","endurance"] if i==0 else ["thick_shell","clear_water"]) for i in range(2*size)]
            for p in group:g.choose(p,p.champion,p.rites)
            g.tick(10,0);g.tick(12,0)
            caster,enemy,ally,second=group[:4]
            caster.pos=(0,-2);enemy.pos=(2,0);ally.pos=(0,-1);second.pos=(0,1)
            ally.hp=50;g.cast(caster,"secondary",(0,1),13)
            self.assertEqual(ally.hp,65)
            g.request_cast(caster,"primary",(0,1),14)
            self.assertEqual(second.hp,100)
            second.pos=(2,1);g.tick(15,.04)
            self.assertEqual(second.hp,100)
            second.pos=(0,1);g.request_cast(caster,"primary",(0,1),16);g.tick(17,.04)
            self.assertEqual((second.hp,ally.hp,enemy.hp),(88,65,100))
            for turn in range(2):
                for i in range(1,2*size,2):
                    other=group[i];other.pos=(0,0);other.hp=1
                    g.cast(caster,"primary",(0,0),20+turn*30+i)
                    if i<2*size-1:self.assertEqual(g.phase,"fight")
                if turn==0:g.tick(30,0);g.tick(33,0)
            self.assertEqual((g.phase,ally.score,enemy.score),("finished",2,0))
            for player in group:player.rematch=True
            g.tick(65,0)
            self.assertEqual(g.phase,"lobby")
            self.assertTrue(all(not p.ready and p.hp==100 for p in group))

if __name__=="__main__":unittest.main()
