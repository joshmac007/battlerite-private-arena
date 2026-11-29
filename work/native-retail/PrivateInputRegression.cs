using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Gameplay;
using Gameplay.GameObjects;
using Lidgren.Network;
using MathCore;
using StunNetwork;

// Build a normal, overlapping native input batch with the retail serializers;
// use the same private sender, host decoder and per-seat deduplication as play.
internal static class PrivateInputRegression
{
    const BindingFlags All=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly Assembly Retail=typeof(GameClient).Assembly;
    static readonly Type Control=Retail.GetType("#vNb.#Obc",true), Sample=Retail.GetType("#vNb.#E7b+#Xd",true);
    static readonly MethodInfo WriteControl=Control.GetMethod("Serialize",All), WriteSample=Sample.GetMethod("Serialize",All);
    static readonly Type Writer=WriteControl.GetParameters()[0].ParameterType.GetElementType();
    static readonly GameObjectId Actor=new GameObjectId(200,1), Foe=new GameObjectId(202,1);
    static object Buffer() {return Activator.CreateInstance(Writer,All,null,new object[]{new byte[4096],0},null);}
    static void Put(object w,object v) {Writer.GetMethod("Write",All,null,new[]{v.GetType()},null).Invoke(w,new[]{v});}
    static void Range(object w,int lo,int hi,int value) {Writer.GetMethod("#swb",All).Invoke(w,new object[]{lo,hi,value});}
    static void Pad(object w) {Writer.GetMethod("#wwb",All,null,Type.EmptyTypes,null).Invoke(w,null);}
    static int Bits(object w) {return (int)Writer.GetProperty("LengthBits",All).GetValue(w,null);}
    static byte[] Bytes(object w) {return ((byte[])Writer.GetProperty("Data",All).GetValue(w,null)).Take((Bits(w)+7)/8).ToArray();}
    static void Field(object o,string name,Type type,object value) {o.GetType().GetFields(All).Single(f=>f.Name==name && f.FieldType==type).SetValue(o,value);}
    static NetIncomingMessage Packet(int ack,byte[] tail,params InputFlags[] samples)
    {
        object data=Buffer(),ctrl=Activator.CreateInstance(Control);
        Field(ctrl,"#a",typeof(GameObjectId),Actor);Field(ctrl,"#a",typeof(Vector2),new Vector2(0,1));
        Field(ctrl,"#c",typeof(Vector2),new Vector2(-1,0));Field(ctrl,"#a",typeof(float),6f);
        Range(data,-1,108000,ack);Put(data,true);Put(data,true);Pad(data);
        object[] args={data};WriteControl.Invoke(ctrl,args);data=args[0];
        Pad(data);Put(data,(byte)samples.Length);Put(data,10f);
        var previous=Activator.CreateInstance(Sample);
        foreach(var flags in samples) {
            Put(data,1f/60);Range(data,-1,108000,ack);Pad(data);
            var sample=Activator.CreateInstance(Sample);
            Field(sample,"#a",typeof(InputFlags),flags);
            args=new object[]{data,previous,false};WriteSample.Invoke(sample,args);data=args[0];previous=sample;Pad(data);
        }
        Put(data,tail);
        object env=Buffer();Range(env,0,63,1);Put(env,Bits(data));Put(env,Bytes(data));
        var bytes=BitConverter.GetBytes(Bits(env)).Concat(Bytes(env)).ToArray();
        var msg=(NetIncomingMessage)Activator.CreateInstance(typeof(NetIncomingMessage),true);
        typeof(NetIncomingMessage).GetField("m_data",All).SetValue(msg,bytes);
        typeof(NetIncomingMessage).GetField("m_bitLength",All).SetValue(msg,bytes.Length*8);
        return msg;
    }
    static ClientInputData Input(InputFlags flags,float x,float distance,GameObjectId hover)
    {
        return new ClientInputData{InputFlags=flags,AimDirection=new Vector2(x,0),AimLength=distance,HoveredGameObject=hover};
    }
    static void Need(bool ok,string reason) {if(!ok) throw new Exception("Private input: "+reason);}
    static VesperCue Delivered(VesperCue cue)
    {
        int bits;
        var bytes=NativeTrainingFrames.Presentation(cue,out bits);
        var frame=new NetBufferIn(bytes,bits,0);
        Need(frame.ReadRangedInteger(0,63)==3 && frame.ReadUInt16()==VesperCue.SequencedBytes*8 &&
            frame.ReadUInt16()==0 && frame.ReadByte()==VesperCue.Message && frame.ReadInt32()==VesperCue.Magic,"sequenced native cue envelope");
        var parsed=new VesperCue{Kind=(VesperCue.Action)frame.ReadByte(),Actor=frame.ReadUInt16()};
        Need(frame.ReadByte()==1,"source generation");
        parsed.Tick=frame.ReadInt32();parsed.Marks=frame.ReadByte();parsed.DurationTicks=frame.ReadUInt16();
        parsed.Heading=frame.ReadUInt16();parsed.Flags=frame.ReadByte();frame.ReadUInt16();
        parsed.X=frame.ReadFloat();parsed.Y=frame.ReadFloat();
        parsed.Sequence=frame.ReadInt32();parsed.Floor=frame.ReadInt32();
        Need(frame.Position==bits,"sequence and floor consume exact body");
        return parsed;
    }
    static void CueReceipts()
    {
        var sender=new NativeTrainingInput{Ticket=45};var window=sender.CueWindow;
        var client=new PrivateInputEdges();client.Sync(45,200,0,true);
        var seen=new List<VesperCue>();
        var first=window.First(new VesperCue{Actor=200,Tick=594,Kind=VesperCue.Action.SpiritLine},594);
        client.Cues.Receive(Delivered(first),seen.Add);
        Need(sender.Read(Packet(596,client.Write(596),0)) && sender.Receipts && window.Confirmed==1,"idle native input acknowledges accepted cast");
        var missing=window.First(new VesperCue{Actor=200,Tick=602,Kind=VesperCue.Action.SpiritAnchor,X=2,Y=0,Flags=8,DurationTicks=120},602);
        var later=window.First(new VesperCue{Actor=200,Tick=605,Kind=VesperCue.Action.IdolStrike},605);
        client.Cues.Receive(Delivered(later),seen.Add);client.Cues.Receive(Delivered(later),seen.Add);
        Need(seen.Count==1 && client.Cues.Acknowledged==1,"lost anchor holds subsequent animation without premature ack");
        var retries=new List<VesperCue>();window.Retry(608,retries.Add);
        Need(retries.Count==1 && retries[0].Sequence==missing.Sequence && window.Retried==1,"bounded retry targets missing anchor");
        client.Cues.Receive(Delivered(retries[0]),seen.Add);
        client.Cues.Receive(Delivered(missing),seen.Add);client.Cues.Receive(Delivered(later),seen.Add);
        Need(seen.Select(c=>c.Kind).SequenceEqual(new[]{VesperCue.Action.SpiritLine,VesperCue.Action.SpiritAnchor,VesperCue.Action.IdolStrike})
            && seen[1].Tick==602 && seen[1].X==2 && seen[1].Flags==8 && seen[1].DurationTicks==120,
            "late and duplicate deliveries produce each effect once, in original order and at the authoritative point");
        var ack=client.Write(609);
        Need(sender.Read(Packet(609,ack,0)) && sender.Read(Packet(610,ack,0)) && window.Confirmed==3,"repeated ACKs do not recount or replay");
        window.Retry(620,retries.Add);Need(retries.Count==1,"ACK stops all retries");
        var legacy=new PrivateInputEdges();legacy.Sync(45,200,0);
        var oldHostInput=new NativeTrainingInput{Ticket=45};
        Need(oldHostInput.Read(Packet(610,legacy.Write(610),0)) && !oldHostInput.Receipts,"legacy private client keeps original single-send format");
        window.First(new VesperCue{Actor=200,Tick=650,Kind=VesperCue.Action.Hush},650);
        var afterExpiry=window.First(new VesperCue{Actor=200,Tick=720,Kind=VesperCue.Action.Chime},720);
        client.Cues.Receive(Delivered(afterExpiry),seen.Add);
        Need(seen.Count==4 && seen[3].Kind==VesperCue.Action.Chime,"expired gap does not hold future live events");
        Console.WriteLine("PASS: sequenced native presentation, dropped SpiritAnchor, reordered next cast, bounded retransmit, duplicate receipts and legacy compatibility.");
    }
    public static void Run()
    {
        CueReceipts();
        const int ticket=12345;
        var send=new PrivateInputEdges();
        var host=new NativeTrainingInput{Ticket=ticket};
        var received=new List<NativeTrainingInput>();
        var ex=InputFlags.Ability2|InputFlags.EX;
        var empty=new GameObjectId();
        send.Capture(Actor,990,Input(0,-1,6,empty));
        Need(send.Write(990).Length==0,"old host never receives extension");
        send.Sync(ticket,200,0);
        send.Capture(Actor,1000,Input(ex,1,2,Foe));
        send.Capture(Actor,1000,Input(ex,1,2,Foe)); // held, no duplicate
        send.Capture(Actor,1000,Input(0,-1,6,empty)); // release, turn, change hover and release EX inside one batch
        byte[] tail=send.Write(1001);
        Need(host.Read(Packet(1001,tail,ex,ex,0)) && host.Pressed==0 && host.Held==0,"stock final sample released");
        host.DispatchEdges(0,200,1002,received.Add);
        Need(received.Count==1 && received[0].Pressed==InputFlags.Ability2 && received[0].Held==ex &&
            received[0].Direction.X==1 && received[0].AimLength==2 && received[0].Hover.Equals(Foe),"one-frame tap retains its own aim, distance, modifier and hovered entity");
        Need(host.Direction.X<-.99f && host.Movement.Y>.99f,"latest movement and steering remain immediate");
        Need(host.Read(Packet(1002,tail,ex,0)),"overlapping native history decodes");
        host.DispatchEdges(0,200,1003,received.Add);
        Need(received.Count==1,"retransmission cannot cast twice");
        send.Capture(Actor,1003,Input(InputFlags.Ability1,-1,4,empty));
        send.Capture(Actor,1003,Input(0,-1,4,empty));
        send.Capture(Actor,1003,Input(InputFlags.Ability4,1,3,Foe));
        send.Capture(Actor,1003,Input(0,-1,6,empty));
        Need(host.Read(Packet(1004,send.Write(1004),0)),"retry after a lost batch decodes");
        host.DispatchEdges(0,200,1004,received.Add);
        Need(received.Count==3 && received[1].Pressed==InputFlags.Ability1 && received[1].Direction.X==-1 &&
            received[2].Pressed==InputFlags.Ability4 && received[2].Direction.X==1,"distinct same-tick taps keep order and separate aim");
        send.Sync(ticket,200,host.LastSequence);
        Need(send.Write(1005).Length==PrivateInputEdges.HeaderBytes,"ack removes prior intent history");
        Need(host.Read(Packet(1005,new byte[0],InputFlags.Ability4)) && (host.Pressed&InputFlags.Ability4)==0,
            "late native-only packet cannot duplicate negotiated ability");
        var legacy=new NativeTrainingInput();
        Need(legacy.Read(Packet(1005,new byte[0],InputFlags.Ability1)) && legacy.Pressed==InputFlags.Ability1,"unmodified private client retains regular controls");
        send.Capture(Actor,1006,Input(InputFlags.Ability2,1,3,Foe));tail=send.Write(1006);
        Need(host.Read(Packet(1040,tail,0)),"expired retry decodes");host.DispatchEdges(0,200,1040,received.Add);
        Need(received.Count==3 && host.LastSequence==4,"expired commands acknowledged without casting");
        int watermark=0;
        var other=new PrivateInputEdges.Edge{Sequence=1,Actor=Foe,Tick=1040};
        Need(!PrivateInputEdges.Take(other,200,1040,ref watermark) && watermark==0,"cross-seat action cannot advance acknowledgement");
        var burst=new PrivateInputEdges();burst.Sync(47,200,0);
        for(int i=0;i<40;i++) {
            burst.Capture(Actor,1050,Input(InputFlags.Ability1,1,1,Foe));
            burst.Capture(Actor,1050,Input(0,-1,1,empty));
        }
        var records=new List<PrivateInputEdges.Edge>();
        for(int i=0;i<4;i++) {
            Need(PrivateInputEdges.Read(burst.Write(1050),47,records) && records.Count==8 &&
                records[0].Sequence==i*8+1 && records[7].Sequence==i*8+8,
                "a burst uses bounded ordered pages and acknowledgements free them");
            burst.Sync(47,200,records[7].Sequence);
        }
        Need(burst.Write(1051).Length==PrivateInputEdges.HeaderBytes,"backlog is bounded to 32 actionable edges");
        burst.Sync(51,202,0);
        Need(!PrivateInputEdges.Read(burst.Write(1051),47,records) && PrivateInputEdges.Read(burst.Write(1051),51,records),
            "new private session does not reuse the previous token or resend previous events");
        Console.WriteLine("PASS: retail-serialized quick tap with immutable cursor/hover/EX, ordinary steering, retries, ordered edges, expiry, legacy controls and seat ownership.");
    }
}
