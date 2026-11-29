using System;
using System.IO;
using MathCore;

// An opt-in Training exercise. Telegraph a ground point, then resolve one
// direct enemy hit on each living champion still standing in the marked area.
internal sealed class NativeSparringDummy
{
    public const int WindupTicks=30, PeriodTicks=105, Damage=22;
    public const float Radius=.9f, Range=7f;
    readonly NativeVesperPlayers players;
    readonly NativeVesperSupport support;
    readonly NativeVesperCombat combat;
    int nextWindup=-1, nextPeer, targetPeer=-1, release, lastTick=-1;
    Vector2 point;

    public NativeSparringDummy(NativeVesperPlayers players,NativeVesperSupport support,NativeVesperCombat combat)
    {
        this.players=players;
        this.support=support;
        this.combat=combat;
    }
    public void Start(int tick)
    {
        if(nextWindup<0 && tick>=0) nextWindup=tick;
    }
    public void TryStartFromFile(string path)
    {
        if(nextWindup>=0 || string.IsNullOrEmpty(path) || !File.Exists(path)) return;
        try {
            int tick;
            if(int.TryParse(File.ReadAllText(path).Trim(),out tick)) Start(tick);
        } catch(IOException) { } // The controller atomically publishes the tick.
    }

    void Emit(VesperCue.Action kind,int tick,int flags)
    {
        support.Cues.Enqueue(new VesperCue{Kind=kind,Actor=players.ActorForPeer(targetPeer),
            Flags=flags,Tick=tick,DurationTicks=kind==VesperCue.Action.DummyWindup ? WindupTicks : 0,
            X=point.X,Y=point.Y});
    }

    public void Advance(int tick)
    {
        if(nextWindup<0 || tick<=lastTick) return;
        lastTick=tick;
        if(combat.Health==0) {
            targetPeer=-1;
            nextWindup=Math.Max(nextWindup,tick+WindupTicks);
            return;
        }
        if(targetPeer>=0 && tick>=release) {
            bool hitTarget=false;
            for(int i=0;i<players.Count;i++) {
                if(support.HealthForPeer(i)==0 || (players.OriginForPeer(i)-point).Length()>Radius) continue;
                double lost=support.Hit(i,tick,Damage,true);
                if(i==targetPeer) hitTarget=true;
                Console.WriteLine("Sparring hit actor="+players.ActorForPeer(i)+" tick="+tick+" loss="+lost+" hp="+support.HealthForPeer(i));
            }
            Console.WriteLine("Sparring impact target="+players.ActorForPeer(targetPeer)+" tick="+tick+" connected="+hitTarget);
            Emit(VesperCue.Action.DummyImpact,tick,hitTarget ? players.ActorForPeer(targetPeer) : 0);
            targetPeer=-1;
        }
        if(targetPeer>=0 || tick<nextWindup) return;
        for(int n=0;n<players.Count;n++) {
            int peer=(nextPeer+n)%players.Count;
            if(support.HealthForPeer(peer)==0) continue;
            Vector2 aim=players.OriginForPeer(peer);
            if((aim-combat.DummyPosition).Length()>Range) continue;
            targetPeer=peer;
            point=aim;
            release=tick+WindupTicks;
            nextWindup=tick+PeriodTicks;
            nextPeer=(peer+1)%players.Count;
            Emit(VesperCue.Action.DummyWindup,tick,players.ActorForPeer(peer));
            Console.WriteLine("Sparring windup target="+players.ActorForPeer(peer)+" tick="+tick+" point="+point);
            return;
        }
        nextWindup=tick+1;
    }
}
