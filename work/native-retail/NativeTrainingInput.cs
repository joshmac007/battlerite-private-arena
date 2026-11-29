using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Gameplay;
using Gameplay.GameObjects;
using StunNetwork;
using Lidgren.Network;

internal sealed class NativeTrainingInput
{
    internal int WorldAck {get;private set;}
    internal int ActorAck,SampleAck;
    const BindingFlags Fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    static readonly Type controls = typeof(GameClient).Assembly.GetType("#vNb.#Obc",true);
    static readonly Type sample = typeof(GameClient).Assembly.GetType("#vNb.#E7b+#Xd",true);
    static readonly MethodInfo readControls = controls.GetMethod("Deserialize",Fields);
    static readonly MethodInfo readSample = sample.GetMethod("Deserialize",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public);
    static readonly FieldInfo buttons = sample.GetFields(Fields).Single(f=>f.FieldType==typeof(InputFlags));
    static readonly FieldInfo actor = controls.GetFields(Fields).Single(f=>f.Name=="#a" && f.FieldType==typeof(GameObjectId));
    static readonly FieldInfo hover = controls.GetFields(Fields).Single(f=>f.Name=="#b" && f.FieldType==typeof(GameObjectId));
    static readonly FieldInfo movement = controls.GetFields(Fields).Single(f=>f.Name=="#a" && f.FieldType==typeof(MathCore.Vector2));
    static readonly FieldInfo aim = controls.GetFields(Fields).Single(f=>f.Name=="#c" && f.FieldType==typeof(MathCore.Vector2));
    static readonly FieldInfo aimOffset = controls.GetFields(Fields).Single(f=>f.Name=="#d" && f.FieldType==typeof(MathCore.Vector2));
    static readonly FieldInfo aimLength = controls.GetFields(Fields).Single(f=>f.Name=="#a" && f.FieldType==typeof(float));

    public int Ack;
    public float CommandEndTime;
    public GameObjectId Actor, Hover;
    public MathCore.Vector2 Direction;
    public MathCore.Vector2 CursorDirection;
    public float AimLength;
    public bool HasAimLength;
    public MathCore.Vector2 Movement;
    public InputFlags Held;
    public InputFlags Pressed;
    InputFlags last;
    int newestAck = -1;
    public int Ticket,LastSequence;
    public bool UsesIntent {get;private set;}
    public bool Receipts {get;private set;}
    public readonly VesperCueSendWindow CueWindow=new VesperCueSendWindow();
    readonly List<PrivateInputEdges.Edge> edges=new List<PrivateInputEdges.Edge>();
    public void DispatchEdges(int peer,int expectedActor,int tick,Action<NativeTrainingInput> dispatch)
    {
        foreach(var e in edges) {
            if(!PrivateInputEdges.Take(e,expectedActor,tick,ref LastSequence)) continue;
            Console.WriteLine("Private input edge peer="+peer+" actor="+e.Actor.Index+" seq="+e.Sequence+" captured="+e.Tick+
                " tick="+tick+" aim="+e.Aim+" length="+e.Length+" hover="+e.Hover+" held="+e.Held+" pressed="+e.Pressed);
            Console.WriteLine("Input peer="+peer+" ack="+Ack+" actor="+e.Actor+" hover="+e.Hover+
                " aim="+e.Aim+" move="+Movement+" pressed="+e.Pressed);
            dispatch(new NativeTrainingInput{Ack=Ack,CommandEndTime=CommandEndTime,Actor=e.Actor,Hover=e.Hover,
                Direction=e.Aim,CursorDirection=CursorDirection,AimLength=e.Length,HasAimLength=true,Held=e.Held,Pressed=e.Pressed});
        }
        edges.Clear();
    }
    public bool Read(NetIncomingMessage incoming)
    {
        Pressed = 0;
        edges.Clear();
        if(incoming.LengthBytes<5) return false;
        int bits=incoming.ReadInt32();
        if(bits<38 || bits>(incoming.LengthBytes-4)*8) return false;
        var envelope = new NetBufferIn(incoming.ReadBytes((bits+7)/8),bits,0);
        if(envelope.ReadRangedInteger(0,63)!=1) return false;
        int size=envelope.ReadInt32();
        if(size<19 || size>bits-envelope.Position || ((size+7)/8)*8>bits-envelope.Position) return false;
        var data = new NetBufferIn(envelope.ReadBytes((size+7)/8),size,0);
        int ack = data.ReadRangedInteger(-1,108000);
        bool hasActor = data.ReadBoolean(), hasSamples = data.ReadBoolean();
        data.ReadPadBits();
        if(ack>WorldAck)WorldAck=ack;
        if(hasActor)ActorAck=ack;
        if(hasSamples)SampleAck=ack;
        if (!hasActor || ack < newestAck) return false;
        object control=Activator.CreateInstance(controls);
        object[] args={data};
        readControls.Invoke(control,args);
        data=(NetBufferIn)args[0];
        if(!hasSamples) return false;
        data.ReadPadBits();
        int n=data.ReadByte();
        if(n==0 || n>25) return false;
        float endTime=data.ReadFloat();
        object state=Activator.CreateInstance(sample);
        for(int i=0;i<n;i++) {
            float duration=data.ReadFloat();
            if(duration<0 || float.IsNaN(duration) || float.IsInfinity(duration)) return false;
            endTime+=duration;
            data.ReadRangedInteger(-1,108000);
            data.ReadPadBits();
            object[] s={data,state,false};
            state=readSample.Invoke(null,s);
            data=(NetBufferIn)s[0];
            data.ReadPadBits();
        }
        int remaining=size-data.Position,receipt=-1;
        if(remaining!=0) {
            if(remaining<0 || (remaining&7)!=0 || remaining/8>PrivateInputEdges.HeaderBytes+4+PrivateInputEdges.MaxRecords*PrivateInputEdges.RecordBytes ||
               !PrivateInputEdges.Read(data.ReadBytes(remaining/8),Ticket,edges,out receipt))
                throw new System.IO.InvalidDataException("Unrecognized private input extension.");
        }
        if(float.IsNaN(endTime) || float.IsInfinity(endTime)) return false;
        var current=(InputFlags)buttons.GetValue(state);
        Ack=ack;
        CommandEndTime=endTime;
        Actor=(GameObjectId)actor.GetValue(control);
        Hover=(GameObjectId)hover.GetValue(control);
        Direction=(MathCore.Vector2)aim.GetValue(control);
        CursorDirection=(MathCore.Vector2)aimOffset.GetValue(control);
        AimLength=(float)aimLength.GetValue(control);
        HasAimLength=true;
        Movement=(MathCore.Vector2)movement.GetValue(control);
        Held=current;
        Pressed=current & ~last;
        if(remaining>0) UsesIntent=true;
        if(receipt>=0) {Receipts=true;CueWindow.Acknowledge(receipt);}
        if(UsesIntent) Pressed&=~PrivateInputEdges.Actions;
        last=current;
        newestAck=Ack;
        return true;
    }
}
