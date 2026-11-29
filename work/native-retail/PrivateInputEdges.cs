using System;
using System.Collections.Generic;
using System.IO;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

// Optional private command trailer. Each action keeps the complete input sample
// that produced it. Native movement and aim replication continue independently.
internal sealed class PrivateInputEdges
{
    internal const int Magic=0x31495042; // BPI1
    const int ReceiptMagic=0x32495042;
    internal const int MaxRecords=8, HeaderBytes=9, RecordBytes=34, MaxAge=30;
    internal const InputFlags Actions=InputFlags.Ability1|InputFlags.Ability2|InputFlags.Ability3|
        InputFlags.Ability4|InputFlags.Ability5|InputFlags.Ability6|InputFlags.Ability7|
        InputFlags.EXAbility1|InputFlags.EXAbility2|InputFlags.Interrupt;
    internal struct Edge
    {
        public int Sequence,Tick;
        public GameObjectId Actor,Hover;
        public InputFlags Held,Pressed;
        public Vector2 Aim;
        public float Length;
    }

    readonly Queue<Edge> pending=new Queue<Edge>();
    int ticket,owner,sequence;
    InputFlags held;
    GameObjectId sampledOwner;
    bool cueReceipts;
    int lastCachedReceipt=-1;
    internal VesperCueReceiveWindow Cues=new VesperCueReceiveWindow();
    internal bool Enabled {get{return ticket!=0;}}
    static readonly byte[] Empty=new byte[0];

    internal void Sync(int newTicket,int actor,int ack,bool receipts=false)
    {
        if(newTicket==0 || (actor!=200 && actor!=202) || ack<0) return;
        if(ticket!=newTicket || owner!=actor) {
            if(ack!=0) return;
            pending.Clear();idle=null;ticket=newTicket;owner=actor;sequence=0;Cues=new VesperCueReceiveWindow();
        }
        if(ack>sequence) return;
        cueReceipts=receipts;
        while(pending.Count!=0 && pending.Peek().Sequence<=ack) pending.Dequeue();
    }

    internal void Capture(GameObjectId actor,int tick,ClientInputData input)
    {
        if(!actor.Equals(sampledOwner)) {held=0;sampledOwner=actor;}
        var down=input.InputFlags&~held&Actions;
        held=input.InputFlags;
        if(!Enabled || actor.Index!=owner || actor.Generation!=1 || tick<0 || down==0) return;
        DropExpired(tick);
        if(pending.Count>=32 || sequence==int.MaxValue) return;
        pending.Enqueue(new Edge{Sequence=++sequence,Tick=tick,Actor=actor,Hover=input.HoveredGameObject,
            Aim=input.AimDirection,Length=input.AimLength,Held=input.InputFlags,Pressed=down});
    }

    void DropExpired(int tick)
    {
        while(pending.Count!=0 && tick-pending.Peek().Tick>MaxAge) pending.Dequeue();
    }

    internal byte[] Write(int tick)
    {
        if(!Enabled) return Empty;
        DropExpired(tick);
        int receipt=cueReceipts?Cues.Acknowledged:-1;
        if(pending.Count==0 && idle!=null && receipt==lastCachedReceipt) return idle;
        int count=Math.Min(MaxRecords,pending.Count);
        using(var stream=new MemoryStream(HeaderBytes+count*RecordBytes))
        using(var w=new BinaryWriter(stream)) {
            w.Write(cueReceipts?ReceiptMagic:Magic);w.Write(ticket);w.Write((byte)count);
            if(cueReceipts) w.Write(receipt);
            int written=0;
            foreach(var e in pending) {
                if(written++==count) break;
                w.Write(e.Sequence);w.Write(e.Tick);
                w.Write((ushort)e.Actor.Index);w.Write((byte)e.Actor.Generation);
                w.Write((ushort)e.Hover.Index);w.Write((byte)e.Hover.Generation);
                w.Write((int)e.Held);w.Write((int)e.Pressed);
                w.Write(e.Aim.X);w.Write(e.Aim.Y);w.Write(e.Length);
            }
            var bytes=stream.ToArray();
            if(count==0) {idle=bytes;lastCachedReceipt=receipt;}
            return bytes;
        }
    }
    byte[] idle;

    internal static bool Read(byte[] bytes,int expectedTicket,List<Edge> edges)
    {
        int receipt;return Read(bytes,expectedTicket,edges,out receipt);
    }
    internal static bool Read(byte[] bytes,int expectedTicket,List<Edge> edges,out int receipt)
    {
        receipt=-1;
        edges.Clear();
        if(expectedTicket==0 || bytes.Length<HeaderBytes || bytes.Length>HeaderBytes+4+MaxRecords*RecordBytes) return false;
        using(var stream=new MemoryStream(bytes,false))
        using(var r=new BinaryReader(stream)) {
            int magic=r.ReadInt32();
            if((magic!=Magic && magic!=ReceiptMagic) || r.ReadInt32()!=expectedTicket) return false;
            int count=r.ReadByte(),previous=0;
            if(count>MaxRecords || bytes.Length!=HeaderBytes+count*RecordBytes+(magic==ReceiptMagic?4:0)) return false;
            if(magic==ReceiptMagic && (receipt=r.ReadInt32())<0) return false;
            for(int i=0;i<count;i++) {
                var e=new Edge{Sequence=r.ReadInt32(),Tick=r.ReadInt32(),
                    Actor=new GameObjectId(r.ReadUInt16(),r.ReadByte()),Hover=new GameObjectId(r.ReadUInt16(),r.ReadByte()),
                    Held=(InputFlags)r.ReadInt32(),Pressed=(InputFlags)r.ReadInt32(),
                    Aim=new Vector2(r.ReadSingle(),r.ReadSingle()),Length=r.ReadSingle()};
                if(e.Sequence<=previous || e.Tick<0 || e.Tick>108000 || e.Pressed==0 ||
                    (e.Pressed&~Actions)!=0 || (e.Pressed&e.Held)!=e.Pressed ||
                    !(Math.Abs(e.Aim.X)<=1.001f && Math.Abs(e.Aim.Y)<=1.001f && e.Length>=0f && e.Length<=100.01f)) {
                    edges.Clear();return false;
                }
                edges.Add(e);previous=e.Sequence;
            }
            return true;
        }
    }

    internal static bool Take(Edge e,int actor,int tick,ref int last)
    {
        if(e.Sequence<=last || e.Actor.Index!=actor || e.Actor.Generation!=1 || e.Tick>tick+2) return false;
        last=e.Sequence;
        return tick-e.Tick<=MaxAge;
    }
}
