using System;
using System.Collections.Generic;
using Point=StockBakkoCombat.Point;

// Reconstructed host rules. An original stock cast and release object presents each step.
public sealed partial class StockThornCombat
{
    public struct Body { public int Peer,Team; public Point Position; public Point? WalkStart; public double Radius; public bool Alive; }
    public sealed class Release {
        public int Tick,Phase;
        public int? GrippedPeer;
        public bool HitOrb,GrippedOrb;
        public readonly List<int> Targets=new List<int>();
    }
    static readonly int[] CastIndices={0,1,5}; // Retail v410 Thorn match, actor 20.
    static readonly int[] ExtendedCastIndices={2,3,4};
    readonly StockThornRules rules;
    readonly int owner,team;
    int nextPhase,resetAt,nextAllowed,releaseAt;
    bool winding;
    Point aim;
    readonly StockThornRules.Attack[] chain;
    public StockThornCombat(StockThornRules rules,int owner,int team,bool branchOut=false){
        this.rules=rules;this.owner=owner;this.team=team;chain=branchOut?rules.ExtendedChain:rules.Chain;
    }
    public int Phase {get;private set;}
    public int StartTick {get;private set;}
    public int ReleaseTick {get;private set;}
    public int CastCount {get;private set;}
    public bool Winding {get{return winding;}}
    public bool Post(int tick){return !winding && released && tick<(volley!=null?ReleaseTick+Ticks(Current.Recovery):nextAllowed);}
    bool released;
    public bool Active(int tick){return winding||Post(tick);}
    public int Index {get{
        if(volley!=null)return volley==rules.Barrage?7:6;
        return chain==rules.ExtendedChain?ExtendedCastIndices[Phase]:CastIndices[Phase];
    }}
    public StockThornRules.Attack Current {get{return aimedCast??(StockThornRules.Attack)volley??chain[Phase];}}
    StockThornRules.Attack aimedCast;
    internal double CursorLength;
    internal int WhiplashReady {get;private set;}
    internal int ClutchReady {get;private set;}
    internal Action<Point,Point,double,double> ClutchReleased;
    internal Action<int,Point,double,double> NetworkReleased;
    internal Action<int,Point,double> DeadReleased;
    internal int DeadReady {get;private set;}
    internal bool PressDead(int tick,Point direction,double previous){
        return PressAimed(rules.Dead,tick,DeadReady,direction,previous);
    }
    internal bool PressNetwork(int tick,Point direction,int ready,double previous){
        return PressAimed(rules.Network,tick,ready,direction,previous);
    }
    internal Action<int,double> WhiplashReleased;
    internal bool PressWhiplash(int tick,Point direction,double stepStart){
        return PressAimed(rules.Whiplash,tick,0,direction,stepStart);
    }
    internal bool PressClutch(int tick,Point direction,double stepStart){
        return PressAimed(rules.Clutch,tick,ClutchReady,direction,stepStart);
    }
    double rootStart,rootReleasedAt;
    internal int RootReady {get;private set;}
    internal int HuskReady {get;private set;}
    internal void ShowBurrow(int tick,bool rising){
        Cancel(tick);aimedCast=rising?rules.Burrow.Ascend:rules.Burrow;volley=null;released=true;
        StartTick=ReleaseTick=tick;CastCount=(CastCount+1)%2048;
        nextAllowed=tick+Math.Max(1,Ticks(aimedCast.Recovery));
    }
    internal void CastHusk(int tick,bool hit,bool acupuncture){
        Cancel(tick);
        aimedCast=rules.Husk;volley=null;released=true;StartTick=ReleaseTick=tick;
        CastCount=(CastCount+1)%2048;nextAllowed=tick+Ticks(rules.Husk.Recovery);
        HuskReady=tick+Ticks(hit?rules.Husk.Cooldown-(acupuncture?rules.Husk.RiteCooldown:0):rules.Husk.MissCooldown);
    }
    internal bool HasSap;
    internal Action<Point,Point,double> RootReleased;
    internal double AimedElapsed(double clock){return Math.Max(0,(clock-rootStart)*(aimedCast==rules.Network?1:aimedCast==rules.Clutch?1.28:aimedCast==rules.Whiplash?1.50:1.1));}
    internal bool PressRoots(int tick,Point direction,double stepStart){
        return PressAimed(rules.Roots,tick,RootReady,direction,stepStart);
    }
    bool PressAimed(StockThornRules.Attack skill,int tick,int ready,Point direction,double stepStart){
        if(winding || channeling || tick<nextAllowed || tick<ready || !Aim(direction))return false;
        volley=null;aimedCast=skill;winding=true;released=false;StartTick=tick;rootStart=stepStart;
        CastCount=(CastCount+1)%2048;return true;
    }
    internal StockThornRules.Attack SelectedPrimary(int tick){return chain[tick>=resetAt?0:nextPhase];}
    public Point Heading {get{return aim;}}
    public double MovementFraction {get{return winding||channeling?Current.MoveScale:1;}}
    internal double MovementFractionAt(double clock){
        if(aimedCast!=rules.Roots || !winding && !released)return MovementFraction;
        var r=rules.Roots;
        if(winding)return 1-(1-r.MoveScale)*Math.Min(1,Math.Max(0,clock-rootStart)/r.MoveIn);
        // All 29 retail releases retain the casting slowdown into recovery.
        // Walking resumes roughly four steps after the projectile appears.
        double recovery=Math.Min(1,Math.Max(0,clock-rootReleasedAt-4/30.0)/r.MoveOut);
        return r.MoveScale+(1-r.MoveScale)*recovery;
    }
    public Action<Release> Released;
    public Action<int,int> Damage;
    public Func<int,bool> MeleeDenied;
    public Action<int> GainEnergy,Heal;
    public Action<int,Point> PullTo;
    public Func<Point,Point,double,double> Terrain=(p,h,len)=>double.PositiveInfinity;
    static int Ticks(double seconds){return (int)Math.Ceiling(seconds*30-1e-8);}
    public bool Press(int tick,Point direction)
    {
        if(winding || tick<nextAllowed || !Aim(direction))return false;
        aimedCast=null;volley=null;Phase=tick>=resetAt?0:nextPhase;
        StartTick=tick;releaseAt=tick+Ticks(Current.Cast);
        winding=true;released=false;CastCount=(CastCount+1)%2048;return true;
    }
    public bool Aim(Point direction)
    {
        double length=direction.Length;
        if(double.IsNaN(length)||double.IsInfinity(length)||length<1e-5)return false;
        aim=direction*(1/length);return true;
    }
    public bool Cancel(int tick)
    {
        if(!channeling)return Cancel();
        channeling=false;nextAllowed=tick+Ticks(volley.Recovery);
        if(ChannelStopped!=null)ChannelStopped(tick);return true;
    }
    public bool Cancel()
    {
        if(!winding)return false;
        winding=false;released=false;return true;
    }
    bool InClaw(Point origin,Body body)
    {
        var a=Current;
        Point delta=body.Position-origin;
        double dist=delta.Length;
        Point direction=dist>1e-7?delta*(1/dist):aim;
        if(Terrain(origin,direction,dist)<=Math.Max(0,dist-body.Radius))return false;
        if(a.Line){
            double along=Math.Max(0,Math.Min(a.Reach,delta.Dot(aim)));
            return (delta-aim*along).Length<=body.Radius+a.Width;
        }
        // A target's radius extends radial reach. The cone checks its center against the aim angle.
        return dist<=a.Reach+body.Radius && direction.Dot(aim)>=Math.Cos(a.Angle*Math.PI/360);
    }
    public void Advance(int tick,Point origin,IList<Body> bodies,Body? orb=null,double? clock=null)
    {
        AdvanceDire(tick,origin,bodies);
        if(aimedCast!=null){
            double now=clock??tick/30.0;
            if(winding && AimedElapsed(now)+.000001>=aimedCast.Cast){
                winding=false;released=true;ReleaseTick=tick;rootReleasedAt=now;nextAllowed=tick+Ticks(aimedCast.Recovery);
                if(aimedCast==rules.Network){
                    if(NetworkReleased!=null)NetworkReleased(tick,aim,CursorLength,now);
                    return;
                }
                if(aimedCast==rules.Whiplash){
                    WhiplashReady=tick+Ticks(aimedCast.Cooldown);
                    if(WhiplashReleased!=null)WhiplashReleased(tick,now);
                    return;
                }
                if(aimedCast==rules.Clutch){
                    ClutchReady=tick+Ticks(aimedCast.Cooldown);
                    if(ClutchReleased!=null)ClutchReleased(origin,aim,CursorLength,now);
                    return;
                }
                  if(aimedCast==rules.Dead){
                      DeadReady=tick+Ticks(rules.Dead.Cooldown);
                      if(DeadReleased!=null)DeadReleased(tick,aim,now);
                      return;
                  }
                  RootReady=tick+Ticks(rules.Roots.Cooldown-(HasSap?rules.Roots.SapCooldown:0));
                if(RootReleased!=null)RootReleased(origin,aim,now);
            }
            return;
        }
        if(!winding || tick<releaseAt)return;
        if(volley!=null){BeginChannel(tick);return;}
        winding=false;released=true;ReleaseTick=releaseAt;
        var a=Current;
        nextAllowed=releaseAt+Ticks(Math.Max(a.Cooldown,a.Recovery));
        resetAt=releaseAt+Ticks(a.ChainTimeout);
        nextPhase=(Phase+1)%3;
        var release=new Release{Tick=releaseAt,Phase=Phase};
        double nearest=double.PositiveInfinity;
        Body grip=new Body();
        foreach(var b in bodies) {
            if(!b.Alive || b.Team==team || b.Peer==owner || b.Radius<0)continue;
            if(!InClaw(origin,b)){
                if(!a.Line || !b.WalkStart.HasValue)continue;
                // Contact can precede the target's last walking step. Pull from its current position.
                var previous=b;previous.Position=b.WalkStart.Value;
                if(!InClaw(origin,previous))continue;
            }
            double dist=(b.Position-origin).Length;
            if(!a.Line){
                if(MeleeDenied==null || !MeleeDenied(b.Peer))release.Targets.Add(b.Peer);
                continue;
            }
            if(dist<nearest || (dist==nearest && b.Peer<grip.Peer)){nearest=dist;grip=b;}
        }
        release.HitOrb=orb.HasValue && InClaw(origin,orb.Value);
        release.GrippedOrb=a.Line && release.HitOrb && (orb.Value.Position-origin).Length<nearest;
        if(a.Line){
            release.HitOrb=release.GrippedOrb;
            if(!release.GrippedOrb && !double.IsPositiveInfinity(nearest) && (MeleeDenied==null || !MeleeDenied(grip.Peer)))
                release.Targets.Add(grip.Peer);
        }
        foreach(int target in release.Targets) if(Damage!=null) Damage(target,a.Damage);
        if(release.Targets.Count>0) {
            if(GainEnergy!=null)GainEnergy(a.Gain);
            if(a.Healing>0 && Heal!=null)Heal(a.Healing);
            if(a.Line && !release.GrippedOrb) {
                release.GrippedPeer=grip.Peer;
                double travel=Math.Max(0,Math.Min(a.Pull,nearest-a.MinOffset));
                if(travel>0 && PullTo!=null) {
                    Point toward=(origin-grip.Position)*(1/nearest);
                    double wall=Math.Max(0,Terrain(grip.Position,toward,travel)-grip.Radius);
                    PullTo(grip.Peer,grip.Position+toward*Math.Min(travel,wall));
                }
            }
        }
        if(Released!=null)Released(release);
    }
}
