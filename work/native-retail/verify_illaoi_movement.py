"""Grade native walk starts, stops, turns and dash travel in two retail clients."""
import math
from pathlib import Path

from verify_illaoi_kit import rows


def verify(run):
    run=Path(run)
    start=int((run/"walk-start.txt").read_text())
    report=[]
    all_cues=[]
    for seat in ("client-1","client-2"):
        dest=run/seat
        track=rows(dest/"illaoi-motion.csv")
        def time(r): return float(r["time"])
        def pos(r,render=False): return tuple(float(r[k]) for k in (("x","z") if render else ("groundX","groundZ")))
        def dist(p,q): return math.dist(p,q)
        def near(r,h): return abs((float(r["yaw"])-h+180)%360-180)<30
        def interval(a,b): return [r for r in track if start+a<=int(r["tick"])<=start+b]
        def first_motion(a,b,axis,sign):
            for x,y in zip(interval(a,b),interval(a,b)[1:]):
                if (pos(y)[axis]-pos(x)[axis])*sign>.025: return y
            raise AssertionError(("Missing walk",seat,a,b))
        def turn(a,b,axis,sign,h,maxdelay):
            starts=first_motion(a,b,axis,sign)
            match=next((r for r in interval(a,b+8) if time(r)>=time(starts) and near(r,h) and r["clip"]=="Run"),None)
            assert match,(seat,h)
            elapsed=time(match)-time(starts)
            assert elapsed<maxdelay,(seat,h,elapsed)
            return elapsed
        move=first_motion(5,22,0,-1)
        running=next(r for r in interval(5,25) if r["clip"]=="Run")
        start_delay=max(0,time(running)-time(move))
        assert start_delay<.11,(seat,start_delay)
        # Find the end of actual native translation, regardless of input travel time.
        stop_window=interval(23,39)
        moving=[q for p,q in zip(stop_window,stop_window[1:]) if dist(pos(p),pos(q))>.01]
        stopped=moving[-1] if moving else stop_window[0]
        idle=next(r for r in interval(24,42) if time(r)>=time(stopped) and r["clip"]=="Idle")
        stop_delay=time(idle)-time(stopped)
        assert stop_delay<.20,(seat,stop_delay)
        east=turn(40,60,0,1,90,.30)
        corner=turn(63,88,1,1,0,.27)
        reverse=turn(93,117,1,-1,180,.205)
        active=[r for r in interval(0,142) if int(r["plantSide"])>0]
        assert active and all(start+93<=int(r["tick"])<start+114 for r in active),(seat,"unrequested or missing pivot")
        assert len({r["plantSide"] for r in active})==1,(seat,"pivot switched support feet")
        locked=[r for r in active if float(r["plantWeight"])>.99]
        assert len(locked)>=2 and time(locked[-1])-time(locked[0])>.036,(seat,"contact too short")
        def xyz(row,prefix): return tuple(float(row[prefix+c]) for c in "XYZ")
        fixed=xyz(locked[0],"plant")
        assert all(math.dist(xyz(r,"plant"),fixed)<.001 for r in locked)
        slip=max(math.dist(xyz(r,"toe"),fixed) for r in locked)
        assert slip<.065,(seat,"toe slipped",slip)
        assert max(float(r["swingLift"]) for r in active)>.075,(seat,"free foot did not lift")
        hold=time(locked[-1])-time(locked[0])
        for a,b,h in [(57,62,90),(85,92,0),(114,119,180),(131,139,180)]:
            assert all(near(r,h) for r in interval(a,b)),(seat,a,h)
        cues=[e for e in rows(dest/"illaoi-events.csv") if e["action"]=="BreakerStep" and int(e["actor"])==200]
        assert len(cues)==1 and abs(int(cues[0]["duration"])-34)<=1
        all_cues.append(cues[0])
        tick=int(cues[0]["tick"])
        end=(float(cues[0]["x"]),float(cues[0]["y"]))
        frames=[r for r in track if tick-3<=int(r["tick"])<=tick+12]
        dash=next(r for r in frames if r["clip"]=="Harsh Lesson Miss")
        origin=pos(next(r for r in track if int(r["tick"])==tick-4))
        length=dist(origin,end)
        assert abs(length-3.45)<.055,(seat,origin,end,length)
        partial=[r for r in frames if r["clip"]=="Harsh Lesson Miss" and .12<dist(pos(r,True),origin)<length-.12]
        assert partial,(seat,"dash has no intermediate rendered position")
        landed=next(r for r in frames if time(r)>=time(dash) and dist(pos(r,True),end)<.04)
        dash_time=time(landed)-time(dash)
        active_dash=[r for r in frames if time(dash)<=time(r)<=time(landed)]
        remain=[dist(pos(r,True),end) for r in active_dash]
        assert all(right <= left+.045 for left,right in zip(remain,remain[1:])),(seat,"dash reversed before landing",remain)
        # A landing appears on the first rendered frame after visual travel.
        # Keep the nominal budget separate from a measured frame stall.
        duration=min(.180,length*.048)
        if dash_time>duration+1/30:
            previous=active_dash[-2] if len(active_dash)>1 else dash
            assert time(previous)-time(dash)<duration and time(landed)-time(previous)>1/30,(seat,dash_time)
        report.append(f"{seat}: walk start {start_delay*1000:.0f} ms, stop {stop_delay*1000:.0f} ms, "
                      f"eastward restart {east*1000:.0f} ms, 90-degree turn {corner*1000:.0f} ms, "
                      f"180-degree planted reversal {reverse*1000:.0f} ms, toe held for {hold*1000:.0f} ms with "
                      f"{slip:.3f} units of drift, {length:.2f}-unit dash settled in {dash_time*1000:.0f} ms.")
    assert all_cues[0]==all_cues[1]
    return report
