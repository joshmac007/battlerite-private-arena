"""Private practice opponents. Bots submit the same movement and casts as a player."""
import math
from match import unit
from roster import RITES


class SparringPartners:
    def __init__(self, count):
        self.count=count
        self.players=[]
        self.next_action={}
        self.champions=("nacre","lucie","ashka","jade","vesper")

    def fill(self,game):
        if self.players:return
        for champion in self.champions[:self.count]:
            p=game.join("Bot "+champion.title(),champion,list(RITES[champion])[:2])
            self.players.append(p)

    def tick(self,game,now):
        for p in self.players:
            if game.phase=="lobby" and not p.ready:game.choose(p,p.champion,p.rites)
            if game.phase=="finished":p.rematch=True
            if game.phase!="fight" or p.hp<=0:continue
            enemies=game.enemies(p)
            if not enemies:continue
            target=enemies[0]
            x,z=unit(target.pos[0]-p.pos[0],target.pos[1]-p.pos[1])
            distance=math.dist(p.pos,target.pos)
            preferred=max(1.2,min(4,p.kit["primary"].reach-.7))
            forward=1 if distance>preferred+.4 else -.55 if distance<preferred-.5 else 0
            strafe=.48*math.sin(now*1.8+p.seat)
            p.move=unit(x*forward-z*strafe,z*forward+x*strafe)
            p.input_at=now
            if p.pending or self.next_action.get(p.seat,0)>now:continue
            options=[]
            if p.marks==3:options.append("f")
            if p.echo is not None:options.append("q")
            if p.champion in ("vesper","nacre") and 2.8<distance<5:options.append("travel")
            for slot in ("secondary","r","q","e"):
                a=p.kit[slot]
                injured=any(q.seat%2==p.seat%2 and 0<q.hp<80 for q in game.players.values())
                if (a.kind=="aid" and injured) or (p.hp<72 and (a.healing or a.shield)):
                    options.append(slot)
            options+=["secondary","e","primary"]
            for slot in options:
                a=p.kit[slot]
                if now<p.cooldowns.get(slot,0):continue
                if a.power and distance>a.reach+.2:continue
                if a.kind=="aid" and not any(0<q.hp<92 and q.seat%2==p.seat%2 for q in game.players.values()):continue
                if a.kind=="recall" and p.echo is None:continue
                game.request_cast(p,slot,(0,0) if a.kind=="aid" else (x,z),now)
                break
            self.next_action[p.seat]=now+.27
