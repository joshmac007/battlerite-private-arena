"""Authoritative private matches. Alternating seats belong to opposite teams."""
import math
from collections import deque
from dataclasses import dataclass, field
from roster import SLOTS, loadout, spells


def unit(x, z):
    length = math.hypot(x, z)
    return (x / length, z / length) if length > 1e-6 else (0, 0)


def inside(x, z):
    scale = min(1, 5.5 / max(0.001, math.hypot(x, z)))
    return x * scale, z * scale


def crosses(a, b, p, width):
    dx, dz = b[0] - a[0], b[1] - a[1]
    length = dx * dx + dz * dz
    t = max(0, min(1, ((p[0] - a[0]) * dx + (p[1] - a[1]) * dz) / max(length, 1e-9)))
    return math.hypot(a[0] + t * dx - p[0], a[1] + t * dz - p[1]) <= width


@dataclass
class Player:
    seat: int
    name: str
    champion: str
    rites: tuple
    kit: dict
    ready: bool = False
    score: int = 0
    hp: float = 100
    pos: tuple = (0, 0)
    move: tuple = (0, 0)
    face: tuple = (0, 1)
    input_at: float = 0
    marks: int = 0
    marks_until: float = 0
    echo: tuple | None = None
    echo_until: float = 0
    cooldowns: dict = field(default_factory=dict)
    guard: float = 0
    guard_until: float = 0
    slow_until: float = 0
    haste_until: float = 0
    energy: int = 25
    feedback: str = ""
    team_size: int = 1
    pending: tuple | None = None
    rematch: bool = False

    def reset(self,now=0):
        self.pos = ((self.seat//2-(self.team_size-1)/2)*2.5, -2.2 if self.seat%2 == 0 else 2.2)
        self.face = (0, 1 if self.seat%2 == 0 else -1)
        self.hp, self.marks, self.echo, self.move = 100, 0, None, (0, 0)
        self.cooldowns.clear()
        self.guard=self.guard_until=self.slow_until=self.haste_until=0
        self.energy,self.feedback=25,""
        self.pending=None
        if "endurance" in self.rites:
            self.guard,self.guard_until=8,now+5


class Match:
    def __init__(self, kit, record, team_size=1):
        if team_size not in (1,2,3): raise ValueError("Team size must be 1, 2 or 3")
        self.team_size=team_size
        self.kit = kit
        self.record = record
        self.players = {}
        self.lobby_id=1
        self.phase = "lobby"
        self.until = 0
        self.round = 0
        self.serial = 0
        self.events = deque(maxlen=64)

    def event(self, kind, actor=-1, **values):
        self.serial += 1
        item = dict(id=self.serial, kind=kind, actor=actor, **values)
        self.events.append(item)
        self.record(item)

    def join(self, name, champion, rites):
        rites=loadout(champion,rites)
        seat = next((n for n in range(2*self.team_size) if n not in self.players), None)
        if seat is None:
            raise ValueError("Room full")
        p = Player(seat, name, champion, rites, spells(champion,rites,self.kit))
        p.team_size=self.team_size
        p.reset()
        self.players[seat] = p
        self.event("join", seat, name=name, champion=champion, rites=rites)
        return p

    def leave(self, p):
        if self.players.pop(p.seat, None) is None:
            return
        self.lobby()
        self.event("leave", p.seat)

    def lobby(self):
        self.lobby_id+=1
        self.phase, self.round = "lobby", 0
        for other in self.players.values():
            other.reset()
            other.score = 0
            other.ready=other.rematch=False

    def choose(self,p,champion,rites):
        if self.phase!="lobby" or p.ready: return
        picked=loadout(champion,rites)
        p.champion,p.rites,p.kit=champion,picked,spells(champion,picked,self.kit)
        p.ready=True
        self.event("locked",p.seat,champion=champion,rites=picked)

    def enemies(self,p):
        return sorted((q for q in self.players.values() if q.hp>0 and q.seat%2!=p.seat%2),
                      key=lambda q:(math.dist(p.pos,q.pos),q.seat))

    def next_round(self, now):
        self.round += 1
        self.phase, self.until = "countdown", now + 2
        for p in self.players.values():
            p.reset(now)
        self.event("round", number=self.round)

    def tick(self, now, dt):
        if self.phase=="finished" and all(p.rematch for p in self.players.values()):
            self.lobby()
            self.event("rematch")
        if self.phase == "lobby" and len(self.players) == 2*self.team_size and all(p.ready for p in self.players.values()):
            self.next_round(now)
        elif self.phase == "countdown" and now >= self.until:
            self.phase = "fight"
            self.event("fight")
        elif self.phase == "interval" and now >= self.until:
            self.next_round(now)
        if self.phase != "fight":
            return
        for p in self.players.values():
            if p.hp<=0 or self.phase!="fight": continue
            if p.pending:
                at,slot,aim,point=p.pending
                if now>=at:
                    p.pending=None
                    self.cast(p,slot,aim,now,point)
                continue
            if now >= p.marks_until:
                p.marks = 0
            if now >= p.echo_until:
                p.echo = None
            if now >= p.guard_until:
                p.guard = 0
            if now - p.input_at > 0.35 or p.move == (0, 0):
                continue
            step = min(0.12, dt) * self.kit["MoveSpeed"]
            if now < p.slow_until: step *= .55
            if now < p.haste_until: step *= 1.35
            p.pos = inside(p.pos[0] + p.move[0] * step, p.pos[1] + p.move[1] * step)
            p.face = p.move

    def request_cast(self,p,slot,aim,now):
        if self.phase!="fight" or p.hp<=0 or p.pending or slot not in p.kit: return
        ability=p.kit[slot]
        if ability.kind not in ("bolt","wave","finish"):
            self.cast(p,slot,aim,now)
            return
        group={"ex2":"secondary","exe":"e"}.get(slot,slot)
        if (now<p.cooldowns.get(group,0) or (slot in ("ex2","exe") and p.energy<25)
                or (ability.kind=="finish" and (p.marks<3 or now>=p.marks_until))):
            self.cast(p,slot,aim,now)
            return
        enemies=self.enemies(p)
        if not enemies:return
        direction=unit(*aim)
        if direction==(0,0):
            direction=unit(enemies[0].pos[0]-p.pos[0],enemies[0].pos[1]-p.pos[1])
        duration=max(ability.windup,.55 if ability.kind=="finish" else .36 if ability.kind=="wave" else .16)
        point=enemies[0].pos if ability.kind=="finish" else None
        if point is not None and math.dist(p.pos,point)>ability.reach:
            p.feedback="Out of range"
            return
        end=point or (p.pos[0]+direction[0]*ability.reach,p.pos[1]+direction[1]*ability.reach)
        p.pending=(now+duration,slot,direction,point)
        p.face=direction
        self.event("windup",p.seat,spell=ability.name,style=ability.kind,x=p.pos[0],z=p.pos[1],
                   tx=end[0],tz=end[1],duration=duration)

    def cast(self, p, slot, aim, now,point=None):
        shared={"ex2":"secondary","exe":"e"}.get(slot,slot)
        if self.phase != "fight" or p.hp<=0 or slot not in p.kit:
            return
        if now < p.cooldowns.get(shared,0):
            p.feedback="Recharging"
            return
        ability=p.kit[slot]
        ex=slot in ("ex2","exe")
        if ex and p.energy<25:
            p.feedback="Requires 25 energy"
            return
        enemies=self.enemies(p)
        if not enemies:return
        other=enemies[0]
        origin = p.pos
        target = other.pos
        direction = unit(*aim)
        if direction == (0, 0):
            direction = unit(target[0] - origin[0], target[1] - origin[1])
        dx, dz = direction
        kind=ability.kind
        hit=False
        endpoint=origin
        if kind=="bolt":
            endpoint=origin[0]+dx*ability.reach,origin[1]+dz*ability.reach
            other=next((q for q in enemies if crosses(origin,endpoint,q.pos,.65)),other)
            target=other.pos
            hit=crosses(origin,endpoint,target,.65)
            if hit: endpoint=target
        elif kind in ("dash","echo_dash"):
            if kind=="echo_dash":
                p.echo=origin
                p.echo_until=now+self.kit["EchoSeconds"]+(2 if "long_memory" in p.rites else 0)
            endpoint=p.pos=inside(origin[0]+dx*ability.reach,origin[1]+dz*ability.reach)
        elif kind=="recall":
            if p.echo is None or now >= p.echo_until:
                p.feedback="Place an echo first"
                return
            endpoint=p.pos=p.echo
            p.echo=None
            other=next((q for q in enemies if crosses(origin,endpoint,q.pos,.95)),other)
            target=other.pos
            hit=crosses(origin,endpoint,target,.95)
        elif kind=="wave":
            hit=math.dist(origin,target)<=ability.reach
        elif kind=="finish":
            if p.marks<3 or now>=p.marks_until:
                p.feedback="Requires three marks"
                return
            if point is None and math.dist(origin,target)>ability.reach:
                p.feedback="Out of range"
                return
            endpoint=point or target
            other=min(enemies,key=lambda q:math.dist(q.pos,endpoint))
            hit=math.dist(other.pos,endpoint)<=1.15
            p.marks,p.marks_until=0,0
        elif kind=="cleanse":
            p.slow_until=0
            if "clear_water" in p.rites: p.haste_until=now+2
        elif kind=="aid":
            allies=[q for q in self.players.values() if q.seat%2==p.seat%2 and q.hp>0 and math.dist(origin,q.pos)<=ability.reach]
            if unit(*aim)!=(0,0):
                end=origin[0]+dx*ability.reach,origin[1]+dz*ability.reach
                allies=[q for q in allies if q is p or crosses(origin,end,q.pos,.85)]
            other=min(allies,key=lambda q:(q.hp,q.seat!=p.seat,q.seat))
            endpoint=other.pos

        p.face=direction
        p.feedback=""
        p.cooldowns[shared]=now+ability.cd
        if ex: p.energy-=25
        shield=ability.shield+(6 if hit and kind=="recall" and "reverberation" in p.rites else 0)
        if shield:
            p.guard=max(p.guard if p.guard_until>now else 0,shield)
            p.guard_until=now+3
        hp_before=p.hp
        if hit or kind in ("ward","mend","cleanse"):
            p.hp=min(100,p.hp+ability.healing)
        if hit:
            if ability.mark:
                p.marks,p.marks_until=min(3,p.marks+1),now+self.kit["ResonanceSeconds"]
            if not ex: p.energy=min(100,p.energy+(11 if "focus" in p.rites else 8))
        victims=[q for q in enemies if math.dist(origin,q.pos)<=ability.reach] if hit and kind=="wave" else [other]
        for victim in victims:
            before=victim.hp
            absorbed=0
            healed=p.hp-hp_before
            if kind=="aid":
                victim.hp=min(100,victim.hp+ability.healing)
                healed=victim.hp-before
            if hit:
                if victim.guard_until>now:
                    absorbed=min(ability.power,victim.guard)
                    victim.guard-=absorbed
                victim.hp=max(0,victim.hp-ability.power+absorbed)
                if ability.slow: victim.slow_until=now+ability.slow
                if ability.shove:
                    x,z=victim.pos
                    ux,uz=unit(x-origin[0],z-origin[1])
                    shove=max(-math.dist(origin,victim.pos),ability.shove)
                    victim.pos=inside(x+ux*shove,z+uz*shove)
                if victim.hp<=0:victim.pending=None
            self.event("cast",p.seat,slot=slot,spell=ability.name,style=kind,target=victim.seat,
                       health=victim.hp,marks=p.marks,damage=max(0,before-victim.hp),healing=healed,
                       shield=shield,absorbed=absorbed,hit=hit,x=origin[0],z=origin[1],tx=endpoint[0],tz=endpoint[1])
        if not self.enemies(p):
            for ally in self.players.values():
                if ally.seat%2==p.seat%2: ally.score+=1
            self.phase = "finished" if p.score == 2 else "interval"
            self.until = now + 3
            self.event("match_win" if p.score == 2 else "round_win", p.seat, score=p.score)

    def snapshot(self, seat, after, now):
        players = [dict(seat=p.seat, name=p.name, x=p.pos[0], z=p.pos[1], fx=p.face[0], fz=p.face[1],
                        hp=p.hp, marks=p.marks, score=p.score, ready=p.ready, rematch=p.rematch, champion=p.champion,
                        rites=p.rites, guard=p.guard if p.guard_until>now else 0, energy=p.energy,
                        echo=p.echo is not None, ex=(p.echo or p.pos)[0], ez=(p.echo or p.pos)[1])
                   for p in sorted(self.players.values(), key=lambda v:v.seat)]
        local=self.players[seat]
        group={"ex2":"secondary","exe":"e"}
        bar=[dict(slot=s,name=local.kit[s].name,cd=max(0,local.cooldowns.get(group.get(s,s),0)-now)) for s in SLOTS]
        return dict(seat=seat,teamSize=self.team_size,lobbyId=self.lobby_id,phase=self.phase,round=self.round,seconds=max(0,self.until-now),bar=bar,feedback=local.feedback,
                    serial=self.serial, players=players, events=[e for e in self.events if e["id"]>after])
