using System;
using System.Collections.Generic;

// Private presentation events travel on the match's reliable gameplay-message channel.
// A stock client ignores the unregistered message number.
internal struct VesperCue
{
    internal const byte Message = 240;
    internal const int Magic = 0x31534356;
    internal const int LegacyBodyBytes = 21;
    internal const int BodyBytes = 29;
    internal const int SequencedBytes=BodyBytes+8;
    internal enum Action : byte {
        Chime=1, Mark=2, Knell=3, Unprimed=4, Undertone=5, ForkSpent=6,
        EchoStep=7, RingEcho=8, Backbeat=9, EchoRelease=10, DummyReset=11,
        Hush=12, Sanctuary=13, Canticle=14, BellDrop=15, BellSpent=16, CanticleHeal=17,
        Tollgate=18, GateSpent=19, Discord=20, DiscordDisc=21, DiscordPulse=22,
        DummyWindup=23,DummyImpact=24,DuelWon=25,KnellRelease=26,KnellFailed=27,
        IdolStrike=28, IdolImpact=29, TentacleCall=30, TentacleCoil=31, TentacleSlam=32,
        IdolCall=33, IdolSlam=34, NoAnsweringWall=35,
        SpiritLine=36, SoulClaim=37, SpiritAnchor=38, SpiritSpent=39, BreakerStep=40,
        StoneBrace=41, DeepBrace=42, BraceCaught=43, BraceCounter=44, Undertow=45,
        UndertowPull=46, IdolsWake=47, WakeInner=48, WakeOuter=49, WallAnchor=50,
        LessonCall=51, LessonSlam=52, TentacleMend=53, InputSync=54
    }
    internal Action Kind;
    internal int Actor, Tick, Marks, DurationTicks, Heading,Flags;
    internal float X,Y;
    internal int Sequence,Floor;
    internal static int Angle(float x,float y)
    {
        return (int)Math.Round(Math.Atan2(x,y)*65536/(Math.PI*2)) & 65535;
    }
}

// An application receipt confirms that a private client accepted the cue.
// The transport's packet ACK can precede the retail gameplay-message decoder.
internal sealed class VesperCueSendWindow
{
    internal const int Capacity=64, MaxAge=60;
    sealed class Entry {public VesperCue Cue;public int Sent;}
    readonly Queue<Entry> outstanding=new Queue<Entry>();
    int sequence,ack;
    internal int Retried,Confirmed;
    internal void Acknowledge(int received)
    {
        if(received<=ack || received>sequence) return;
        ack=received;
        while(outstanding.Count!=0 && outstanding.Peek().Cue.Sequence<=ack) {
            outstanding.Dequeue();Confirmed++;
        }
    }
    void Expire(int tick)
    {
        while(outstanding.Count!=0 && tick-outstanding.Peek().Cue.Tick>MaxAge) outstanding.Dequeue();
    }
    internal VesperCue First(VesperCue cue,int tick)
    {
        Expire(tick);
        if(outstanding.Count>=Capacity) outstanding.Dequeue();
        cue.Sequence=++sequence;
        cue.Floor=outstanding.Count==0?sequence:outstanding.Peek().Cue.Sequence;
        outstanding.Enqueue(new Entry{Cue=cue,Sent=tick});
        return cue;
    }
    internal void Retry(int tick,Action<VesperCue> send)
    {
        if((tick&3)!=0 || outstanding.Count==0) return;
        Expire(tick);
        int budget=3;
        foreach(var e in outstanding) {
            if(tick-e.Sent<5) continue;
            e.Sent=tick;
            var cue=e.Cue;cue.Floor=outstanding.Peek().Cue.Sequence;
            send(cue);Retried++;
            if(--budget==0) break;
        }
    }
}

internal sealed class VesperCueReceiveWindow
{
    readonly Dictionary<int,VesperCue> pending=new Dictionary<int,VesperCue>();
    internal int Acknowledged {get;private set;}
    internal void Receive(VesperCue cue,Action<VesperCue> accept)
    {
        if(cue.Sequence<=Acknowledged || cue.Floor<=0 || cue.Sequence<cue.Floor ||
            cue.Sequence-cue.Floor>=VesperCueSendWindow.Capacity) return;
        if(cue.Floor>Acknowledged+1) {
            // The sender has expired the gap. Keep recent received events.
            var old=new List<int>();
            foreach(int n in pending.Keys) if(n<cue.Floor) old.Add(n);
            foreach(int n in old) pending.Remove(n);
            Acknowledged=cue.Floor-1;
        }
        pending[cue.Sequence]=cue;
        while(pending.TryGetValue(Acknowledged+1,out cue)) {
            accept(cue);Acknowledged++;pending.Remove(Acknowledged);
        }
    }
}
