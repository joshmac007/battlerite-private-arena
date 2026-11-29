using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Gameplay;
using Gameplay.GameObjects;
using StunNetwork;
using UnityEngine;
using UnityMain;

public sealed partial class VesperPresentation : MonoBehaviour
{
    static readonly string[] Args=Environment.GetCommandLineArgs();
    internal static readonly bool HideReviewLabels=Array.IndexOf(Args,"-privateReadabilityReview")>=0;
    static readonly bool Private=Array.IndexOf(Args,"-vesperTrainingProfile")>=0;
    static readonly bool Capture=Array.IndexOf(Args,"-profileTrainingWire")>=0;
    static readonly bool RemoteProofOnly=Array.IndexOf(Args,"-captureRemoteVesper")>=0;
    internal static readonly bool CaptureImages=!RemoteProofOnly &&
        (Array.IndexOf(Args,"-waitForVesperArt")>=0 || Array.IndexOf(Args,"-captureVesperCasts")>=0);
    const BindingFlags Any=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly MethodInfo Controlled=typeof(GameClient).GetMethod("#8Tb",Any);
    static readonly MethodInfo LocalUser=typeof(GameClient).GetMethod("#6Sb",Any);
    static readonly FieldInfo LocalInput=typeof(GameClient).GetFields(Any).FirstOrDefault(f=>f.FieldType==typeof(ClientInputData));
    static readonly FieldInfo WorldTick=typeof(GameClient).GetFields(Any|BindingFlags.DeclaredOnly).Single(f=>f.Name=="#g" && f.FieldType==typeof(int));
    static readonly MethodInfo TypeOf=typeof(GameClient).BaseType.GetMethods(Any).Single(m=>m.Name=="TryGetTypeId" && m.GetParameters().Length==2);
    static readonly MethodInfo ReadState=typeof(GameClient).BaseType.GetMethod("TryGetState",Any,null,new[]{typeof(GameObjectId),typeof(int),typeof(GameValue).MakeByRefType()},null);
    static readonly FieldInfo Map=typeof(ModelSystem).GetField("_PrefabMap",Any);
    static readonly FieldInfo States=typeof(ModelSystem).GetField("_PrefabStates",Any);
    static readonly int[] actorIds={200,202};
    static readonly VesperPresentation[] views=new VesperPresentation[2];
    internal const int IllaoiType=1937802518;
    const int VesperType=1937802501;
    static readonly int[] championTypes=new int[2];
    int boundType;
    bool IsIllaoi {get{return championTypes[slot]==IllaoiType;}}
    static ModelSystem modelSystem;
    GameObjectId actor;
    static volatile int localIndex;
    static volatile int lastParticipant;
    static StunNetwork.UserId localUserId;
    static volatile int localEnergy;
    internal static volatile int LocalHealth,LocalMaxHealth,LocalMaxEnergy;
    internal static int HudEnergy {get{return localEnergy;}}
    static int duelWinner,duelLoser;
    static volatile bool exHeld;
    static MathCore.Vector2 aimOffset;
    static volatile int visibility;
    static readonly MathCore.Vector2[] groundPositions=new MathCore.Vector2[2];
    static readonly int[] groundTicks=new int[2];
    static volatile int knownPositions;
    int slot;
    int sampledTick=-1;
    bool IsLocal { get {return localIndex==actor.Index;} }
    static long lastNetworkFrame;
    static readonly Queue<VesperCue>[] pending={new Queue<VesperCue>(),new Queue<VesperCue>()};
    static bool failed;
    VesperRig rig;
    VesperCastFx lastBolt,fork,echo,knellWindup;
    Transform source;
    readonly Dictionary<Renderer,bool> originals=new Dictionary<Renderer,bool>();
    readonly Dictionary<string,Texture2D> icons=new Dictionary<string,Texture2D>();
    float retryAt,markDeadline,chimeReady,undertoneReady,flashChime,flashKnell,flashUndertone,flashRejected,shotAt;
    float stepReady,echoEnd,flashStep,flashRing;
    float knellReady;
    bool canBackbeat;
    Vector3 echoPoint;
    string shotName;
    bool frontIdlePending;
    int marks;
    float yaw;
    Vector3 priorPosition;
    float movingUntil;
    bool wasRunning;
    GUIStyle text;

    static string ArtDirectory {get {return Path.Combine(Path.GetDirectoryName(Application.dataPath),"VesperArt");}}
    static string Result(string name) {
        int i=Array.IndexOf(Args,"-wireResultDir");
        return i>=0 && i+1<Args.Length ? Path.Combine(Args[i+1],name) : null;
    }
    static void Note(string message) {
        string path=Result("art-runtime.txt");
        if(path!=null) File.AppendAllText(path,message+Environment.NewLine);
    }
    public static void Track(GameClient world) {
        if(!Private || failed) return;
        System.Threading.Interlocked.Exchange(ref lastNetworkFrame,System.Diagnostics.Stopwatch.GetTimestamp());
        var local=(GameObjectId)Controlled.Invoke(world,null);
        localIndex=local.Generation==1 ? (int)local.Index : 0;
        if(localIndex==200 || localIndex==202) lastParticipant=localIndex;
        int mask=0,positionMask=0;
        int tick=(int)WorldTick.GetValue(world);
        for(int i=0;i<actorIds.Length;i++) {
            var id=new GameObjectId{Index=(ushort)actorIds[i],Generation=1};
            var data=new object[]{id,new GameObjectTypeId()};
            int type=(bool)TypeOf.Invoke(world,data)?((GameObjectTypeId)data[1]).Id:0;
            if(type==VesperType || type==IllaoiType) {
                championTypes[i]=type;
                mask|=1<<i;
                var pos=new object[]{id,-362475842,new GameValue()};
                if((bool)ReadState.Invoke(world,pos)) {
                    lock(groundPositions) {
                        groundPositions[i]=(MathCore.Vector2)(GameValue)pos[2];groundTicks[i]=tick;
                    }
                    positionMask|=1<<i;
                }
                if(championTypes[0]==IllaoiType) {
                    pos[1]=-239124529;pos[2]=null;
                    int hp=(bool)ReadState.Invoke(world,pos)?(int)(float)(GameValue)pos[2]:-1;
                    System.Threading.Interlocked.Exchange(ref replicatedHp[i],hp);
                }
            }
            else System.Threading.Interlocked.Exchange(ref replicatedHp[i],-1);
        }
        knownPositions=positionMask;
        visibility=mask;
        if((localIndex==200 || localIndex==202) && mask!=0) {
            localUserId=(StunNetwork.UserId)LocalUser.Invoke(world,null);
            var energy=new object[]{local,1432216812,new GameValue()};
            localEnergy=ReadHudValue(world,energy,1432216812);
            LocalHealth=ReadHudValue(world,energy,-239124529);
            LocalMaxHealth=ReadHudValue(world,energy,1767346623);
            LocalMaxEnergy=ReadHudValue(world,energy,-1143046521);
            if(LocalInput!=null) {
                var current=(ClientInputData)LocalInput.GetValue(world);
                exHeld=(current.InputFlags&InputFlags.EX)!=0;
                var direction=current.AimDirection;
                aimOffset=direction.Length()>.001f ? direction.Normalized*current.AimLength : MathCore.Vector2.Zero;
            }
        }
    }
    static int ReadHudValue(GameClient world,object[] args,int key) {
        args[1]=key;
        return (bool)ReadState.Invoke(world,args)?(int)(float)(GameValue)args[2]:0;
    }
    Transform Avatar {get {return rig.Root.transform;}}
    internal static int HudChampionType(GameObjectId id,bool local) {
        if(!IsVesperHudRow(id,local)) return 0;
        int idx=Array.IndexOf(actorIds,(int)id.Index);
        if(id.Generation!=1 || idx<0 || (visibility&(1<<idx))==0) idx=Array.IndexOf(actorIds,localIndex);
        return idx<0?0:championTypes[idx];
    }
    internal static bool IsVesperHudRow(GameObjectId id,bool local) {
        if(!Private) return false;
        int i=Array.IndexOf(actorIds,(int)id.Index);
        if(i>=0 && id.Generation==1 && (visibility&(1<<i))!=0) return true;
        int own=Array.IndexOf(actorIds,localIndex);
        return local && own>=0 && (visibility&(1<<own))!=0;
    }
    internal static bool IsVesperPlayerRow(StunNetwork.UserId uid,bool local) {
        return (local || (!uid.Equals(default(StunNetwork.UserId)) && uid.Equals(localUserId))) &&
            IsVesperHudRow(default(GameObjectId),true);
    }
    Vector3 ActorPosition(Transform nativeView,out int tick) {
        var position=nativeView.position;
        tick=-1;
        if((knownPositions&(1<<slot))!=0) lock(groundPositions) {
            position.x=groundPositions[slot].X;position.z=groundPositions[slot].Y;
            tick=groundTicks[slot];
        }
        return position;
    }
    void SampleRig(int tick,Vector3 native) {
        if(!Capture || tick<0 || (sampledTick>=0 && tick-sampledTick<6)) return;
        string path=Result("rig-positions.csv");
        if(path==null) return;
        var actual=Avatar.position;
        var header=File.Exists(path)?"":"tick,renderSeconds,controlled,actor,nativeX,nativeY,rigX,rigY\n";
        File.AppendAllText(path,header+string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "{0},{1:R},{2},{3},{4:R},{5:R},{6:R},{7:R}\n",tick,Time.unscaledTime,localIndex,actor.Index,native.x,native.z,actual.x,actual.z));
        sampledTick=tick;
    }
    public static void ObservedModels(ModelSystem models) {
        if(!Private || failed) return;
        modelSystem=models;
        for(int i=0;i<views.Length;i++) if(views[i]==null) {
            var component=new GameObject("Vesper native presentation "+actorIds[i]);
            var view=component.AddComponent<VesperPresentation>();
            view.slot=i;
            view.actor=new GameObjectId{Index=(ushort)actorIds[i],Generation=1};
            views[i]=view;
            UnityEngine.Object.DontDestroyOnLoad(component);
        }
    }
    Transform ViewForActor() {
        if(modelSystem==null) return null;
        var map=(Dictionary<GameObjectId,int>)Map.GetValue(modelSystem);
        int slot;
        if(map==null || !map.TryGetValue(actor,out slot)) return null;
        object list=States.GetValue(modelSystem);
        var values=(Array)list.GetType().GetField("Values",Any).GetValue(list);
        if(slot<0 || slot>=values.Length) return null;
        object state=values.GetValue(slot);
        var type=state.GetType();
        if(!actor.Equals(type.GetField("Id",Any).GetValue(state))) return null;
        var view=(Component)type.GetField("InstanceView",Any).GetValue(state);
        return view!=null && view.gameObject.activeInHierarchy ? view.transform : null;
    }
    public static void Receive(ref NetBufferIn packet) {
        int bits=packet.LengthBits-packet.Position;
        if(!Private || (bits!=VesperCue.BodyBytes*8 && bits!=VesperCue.LegacyBodyBytes*8 && bits!=VesperCue.SequencedBytes*8)) return;
        var read=packet;
        if(read.ReadByte()!=VesperCue.Message || read.ReadInt32()!=VesperCue.Magic) return;
        var kind=(VesperCue.Action)read.ReadByte();
        int id=read.ReadUInt16(),generation=read.ReadByte(),tick=read.ReadInt32();
        int count=read.ReadByte(),ticks=read.ReadUInt16(),heading=read.ReadUInt16();
        if(kind==VesperCue.Action.InputSync && bits==VesperCue.BodyBytes*8 && generation==1) {
            int features=read.ReadByte();read.ReadUInt16();
            int lo=(int)BitConverter.ToSingle(BitConverter.GetBytes(read.ReadInt32()),0);
            int hi=(int)BitConverter.ToSingle(BitConverter.GetBytes(read.ReadInt32()),0);
            if(lo>=0 && lo<=65535 && hi>=0 && hi<=32767)
                TrainingWireProfile.InputSync(lo|(hi<<16),id,heading|(ticks<<16),(features&1)!=0);
            return;
        }
        int slot=Array.IndexOf(actorIds,id);
        if(slot<0 || generation!=1 || count>3 || ticks>330 || kind<VesperCue.Action.Chime || kind>VesperCue.Action.TentacleMend) return;
        int flags=read.ReadByte();read.ReadUInt16();
        float x=float.NaN,y=float.NaN;
        if(bits>=VesperCue.BodyBytes*8) {
            x=BitConverter.ToSingle(BitConverter.GetBytes(read.ReadInt32()),0);
            y=BitConverter.ToSingle(BitConverter.GetBytes(read.ReadInt32()),0);
            if(float.IsNaN(x) || float.IsInfinity(x) || float.IsNaN(y) || float.IsInfinity(y)) return;
        } else if(kind>=VesperCue.Action.Undertone) return;
        var cue=new VesperCue{Kind=kind,Actor=id,Tick=tick,Marks=count,DurationTicks=ticks,Heading=heading,X=x,Y=y,Flags=flags};
        if(bits==VesperCue.SequencedBytes*8) {
            cue.Sequence=read.ReadInt32();cue.Floor=read.ReadInt32();
            TrainingWireProfile.ReceiveCue(cue,EnqueueCue);
        } else EnqueueCue(cue);
    }
    static void EnqueueCue(VesperCue cue) {
        int slot=Array.IndexOf(actorIds,cue.Actor);
        if(cue.Kind==VesperCue.Action.DuelWon && Array.IndexOf(actorIds,cue.Flags)>=0) {
            duelWinner=cue.Actor;duelLoser=cue.Flags;
        }
        var queue=pending[slot];
        lock(queue) {
            if(queue.Count>=64) queue.Dequeue();
            queue.Enqueue(cue);
        }
    }
    void Cue(VesperCue cue) {
        TrainingWireProfile.ObserveRiteCue(cue);
        VesperOffenseInput.ObserveIllaoiCue(cue);
        var kind=cue.Kind;
        float now=Time.unscaledTime;
        if(kind<VesperCue.Action.Hush || (kind>VesperCue.Action.CanticleHeal && kind<=VesperCue.Action.DiscordPulse) ||
           kind==VesperCue.Action.KnellRelease || kind==VesperCue.Action.KnellFailed) {
            marks=cue.Marks;markDeadline=now+cue.DurationTicks/30f;
        }
        float direction=cue.Heading*360f/65536;
        var point=float.IsNaN(cue.X) ? Avatar.position : new Vector3(cue.X,source.position.y,cue.Y);
        if(kind>=VesperCue.Action.IdolStrike) {
            if(IsIllaoi) IllaoiCue(cue,point,direction);
        } else if(kind==VesperCue.Action.Chime || kind==VesperCue.Action.Knell) {
            yaw=direction;
            bool primary=kind==VesperCue.Action.Chime;
            if(primary) {chimeReady=now+.45f;flashChime=now+.46f;} else {knellReady=0f;flashKnell=now+.75f;}
            string animation=primary?"Chime":"Death Knell";
            if(rig!=null) rig.Play(animation,false);
            if(source!=null) {
                var effect=VesperCastFx.Cast(Avatar,point,yaw,kind);
                if(primary) lastBolt=effect;
                else {Remove(ref knellWindup);knellWindup=effect;}
            }
            if(CaptureImages && IsLocal && rig!=null) {
                shotAt=now+(primary?.43f:.47f);
                shotName=!primary ? "vesper-art-knell.png" : Mathf.Abs(Mathf.DeltaAngle(yaw,180f))<10f ? "vesper-art-chime-front.png" : "vesper-art-chime.png";
                frontIdlePending=shotName=="vesper-art-chime-front.png";
            }
        } else if(kind==VesperCue.Action.Undertone) {
            yaw=direction;
            rig.Play("Undertone",false);
            undertoneReady=now+5f;flashUndertone=now+.5f;
            if(fork!=null) Destroy(fork.gameObject);
            fork=VesperCastFx.Cast(Avatar,point,yaw,kind);
            if(CaptureImages && IsLocal) {shotAt=now+.6f;shotName="vesper-art-undertone.png";}
        } else if(kind==VesperCue.Action.ForkSpent) {
            if(fork!=null) Destroy(fork.gameObject);
            if(lastBolt!=null) lastBolt.Hit();
            lastBolt=VesperCastFx.Cast(Avatar,point,direction,kind);
        } else if(kind==VesperCue.Action.EchoStep) {
            yaw=direction;rig.Play("Echo Step",false);
            stepReady=now+3.5f;echoEnd=now+4f;flashStep=now+.45f;
            echoPoint=point;
            canBackbeat=(cue.Flags&1)!=0;
            if(echo!=null) Destroy(echo.gameObject);
            echo=VesperCastFx.Cast(Avatar,point,direction,kind);
            CaptureEcho("step",now+.35f);
        } else if(kind==VesperCue.Action.RingEcho || kind==VesperCue.Action.Backbeat) {
            bool ring=kind==VesperCue.Action.RingEcho;
            yaw=direction;rig.Play(ring?"Ring the Echo":"Backbeat",false);
            echoEnd=0f;
            if(echo!=null) Destroy(echo.gameObject);
            if(ring) {chimeReady=now+.45f;flashRing=now+.65f;} else flashStep=now+.55f;
            VesperCastFx.Cast(Avatar,point,direction,kind);
            CaptureEcho(ring?"ring":"backbeat",now+.18f);
        } else if(kind==VesperCue.Action.EchoRelease) {
            lastBolt=VesperCastFx.Cast(Avatar,point,direction,kind);
        } else if(kind==VesperCue.Action.DummyReset) {
            marks=0;markDeadline=0f;
            if(lastBolt!=null) Destroy(lastBolt.gameObject);
        } else if(kind==VesperCue.Action.KnellRelease) {
            VesperCastFx.Cast(Avatar,point,direction,kind);
            flashKnell=now+.4f;
        } else if(kind==VesperCue.Action.KnellFailed) {
            Remove(ref knellWindup);
            knellReady=now+2f;flashKnell=0;flashRejected=now+.3f;
            if(rig.Playing=="Death Knell") rig.Play("Idle",true);
            if(shotName=="vesper-art-knell.png") shotName=null;
        } else if(kind==VesperCue.Action.Mark) {
            if(lastBolt!=null) lastBolt.Hit();
        } else if(kind==VesperCue.Action.Unprimed) flashRejected=now+.32f;
        else ArenaCue(cue,point,direction);
        if(CaptureImages && !IsLocal && source!=null && views[1-slot]!=null && views[1-slot].source!=null &&
            (kind==VesperCue.Action.ForkSpent || kind==VesperCue.Action.RingEcho || kind==VesperCue.Action.EchoRelease || kind==VesperCue.Action.GateSpent || kind==VesperCue.Action.Undertone)) {
            shotAt=now+(kind==VesperCue.Action.Undertone?.63f:kind==VesperCue.Action.RingEcho?.19f:.075f);
            shotName="vesper-duo-"+actor.Index+"-"+kind+".png";
        }
        if(RemoteProofOnly && actor.Index==200 && localIndex==202 &&
            views[1-slot]!=null && views[1-slot].source!=null &&
            (kind==VesperCue.Action.ForkSpent || kind==VesperCue.Action.DuelWon || kind==VesperCue.Action.TentacleCoil || kind==VesperCue.Action.TentacleSlam)) {
            shotAt=now+(kind==VesperCue.Action.DuelWon?.2f:.065f);
            shotName="vesper-duo-200-"+kind+".png";
        }
        Note("cue="+kind+" actor="+actor.Index+"/"+actor.Generation+" role="+(IsLocal?"local":"remote")+" tick="+cue.Tick+" marks="+marks+
            " clip="+(rig==null?"pending":rig.Playing));
    }
    void CaptureEcho(string name,float when) {
        if(CaptureImages && IsLocal) {shotAt=when;shotName="vesper-art-"+name+".png";}
    }
    void LoadLocalIcons() {
        if(!IsLocal || icons.Count!=0) return;
        foreach(string slug in IsIllaoi?IllaoiIcons:new[]{"chime","undertone","echo-step","ring-the-echo","backbeat","tollgate","hush","canticle","discord","sanctuary","death-knell","resonance"}) {
                var icon=new Texture2D(2,2,TextureFormat.ARGB32,false);
                icons.Add(slug,icon);
                if(!icon.LoadImage(File.ReadAllBytes(Path.Combine(Path.Combine(ArtDirectory,IsIllaoi?"illaoi":"icons"),slug+".png")))) throw new InvalidDataException("Invalid HUD image "+slug);
                icon.filterMode=FilterMode.Bilinear;icon.wrapMode=TextureWrapMode.Clamp;
        }
    }
    void Bind(Transform view) {
        if(boundType!=championTypes[slot]) {
            if(rig!=null) {rig.Dispose();rig=null;}
            foreach(var icon in icons.Values) if(icon!=null) Destroy(icon);
            icons.Clear();
            boundType=championTypes[slot];
        }
        if(rig==null) rig=new VesperRig(Path.Combine(ArtDirectory,IsIllaoi?Path.Combine("illaoi","IllaoiArt.bin"):"VesperArt.bin"),IsIllaoi);
        LoadLocalIcons();
        source=view;
        RememberOriginals(view);
        rig.Root.layer=view.gameObject.layer;
        foreach(var r in rig.Root.GetComponentsInChildren<SkinnedMeshRenderer>()) r.gameObject.layer=rig.Root.layer;
        rig.Root.SetActive(true);
        if(championTypes[0]==IllaoiType) rig.PrepareHitReaction();
        displayedHp=-1;
        yaw=view.eulerAngles.y;
        rig.Root.transform.rotation=Quaternion.Euler(0,yaw,0);
        int tick;
        priorPosition=ActorPosition(view,out tick);
        Avatar.position=priorPosition;
        movingUntil=0f;
        if(Capture) Note("shader="+rig.Root.GetComponentInChildren<SkinnedMeshRenderer>().sharedMaterial.shader.name+
            " nativeShaders="+string.Join(",",originals.Keys.Where(r=>r!=null && r.sharedMaterial!=null).Select(r=>r.sharedMaterial.shader.name).Distinct().ToArray())+
            " layer="+rig.Root.layer+" position="+view.position);
        Note("bound actor="+actor.Index+"/"+actor.Generation+" role="+(IsLocal?"local":"remote")+" native="+view.name+" originalRenderers="+originals.Count+
            " meshes="+rig.MeshCount+" bones="+rig.BoneCount+" clips="+rig.ClipCount+" icons="+icons.Count+" champion="+(IsIllaoi?"Illaoi":"Vesper"));
    }
    void RememberOriginals(Transform view) {
        foreach(var r in view.GetComponentsInChildren<Renderer>(true)) {
            if((r is SkinnedMeshRenderer || r is MeshRenderer) && !originals.ContainsKey(r)) originals.Add(r,r.enabled);
        }
    }
    void Unbind() {
        foreach(var old in originals) if(old.Key!=null) old.Key.enabled=old.Value;
        originals.Clear();source=null;
        if(fork!=null) Destroy(fork.gameObject);
        if(echo!=null) Destroy(echo.gameObject);
        if(lastBolt!=null) Destroy(lastBolt.gameObject);
        Remove(ref knellWindup);
        ClearArenaEffects();if(boundType==IllaoiType) ClearIllaoi();
        if(rig!=null) {rig.ResetHitReaction();rig.Root.SetActive(false);}
    }
    void LateUpdate() {
        if((visibility & (1<<slot))==0 || System.Diagnostics.Stopwatch.GetTimestamp()-System.Threading.Interlocked.Read(ref lastNetworkFrame)>1.5*System.Diagnostics.Stopwatch.Frequency) {
            if(originals.Count>0) Unbind();
            return;
        }
        try {
            // Revalidate the pooled model by entity generation before hiding any old renderers.
            if(Time.unscaledTime>=retryAt || source==null) {
                retryAt=Time.unscaledTime+.12f;
                var view=ViewForActor();
                if(view!=source || (view!=null && (rig==null || boundType!=championTypes[slot]))) {Unbind();if(view!=null) Bind(view);}
                else if(view!=null) {
                    int prior=originals.Count;
                    RememberOriginals(view);
                    if(Capture && prior!=originals.Count) Note("native attachments updated originalRenderers="+originals.Count);
                }
            }
            if(source==null || rig==null) return;
            if(IsIllaoi) IllaoiAudio.WarmNext();
            if(Capture && IsLocal) VesperPortrait.VerifyCatalog();
            LoadLocalIcons();
            if(IsLocal) VesperPortrait.RefreshPlayerRows();
            int tick;
            var pos=ActorPosition(source,out tick);
            if(!IsIllaoi) Avatar.position=pos;
            var queue=pending[slot];
            lock(queue) while(queue.Count>0) Cue(queue.Dequeue());
            foreach(var r in originals.Keys) if(r!=null && r.enabled) r.enabled=false;
            var delta=pos-priorPosition;
            float distance=delta.x*delta.x+delta.z*delta.z;
            if(distance>.000025f && distance<1f) {
                float now=Time.unscaledTime;
                if(IsIllaoi && now>=movingUntil+.19f) ResetIllaoiWalkHeading();
                movingUntil=now+.13f;
                if(rig.Playing=="Idle" || rig.Playing=="Run") {
                    if(IsIllaoi) FaceIllaoiWalk(pos,delta,now);
                    else yaw=Mathf.Atan2(delta.x,delta.z)*Mathf.Rad2Deg;
                }
            }
            priorPosition=pos;
            rig.Locomotion(Time.unscaledTime<movingUntil,distance<1f?Mathf.Sqrt(distance):0f);
            bool running=rig.Playing=="Run";
            if(Capture && running && !wasRunning) Note("motion actor="+actor.Index+"/"+actor.Generation+" role="+(IsLocal?"local":"remote")+" clip=Run position="+pos);
            wasRunning=running;
            if(IsIllaoi) {
                Avatar.position=IllaoiRenderPosition(pos,tick);
                float dt=Time.unscaledDeltaTime;
                float facing=rig.TurnFacing(Avatar.eulerAngles.y,yaw,rig.Playing=="Run"?19f:43f,dt);
                Avatar.rotation=Quaternion.Euler(0,facing,0);
            } else rig.Root.transform.rotation=Quaternion.Euler(0,yaw,0);
            rig.Pose();
            if(IsIllaoi) rig.PoseFootPlant();
            ShowDamageReaction(tick);
            if(IsIllaoi && Capture && (VesperOffenseInput.Mode=="illaoi-flow" || VesperOffenseInput.Mode=="illaoi-movement" || VesperOffenseInput.Mode=="illaoi-readability")) SampleIllaoiMotion(tick,pos);
            SampleRig(tick,pos);
            if(shotName!=null && Time.unscaledTime>=shotAt) {
                string path=Result(shotName);
                if(path!=null) Application.CaptureScreenshot(path);
                shotName=null;
            }
            if(frontIdlePending && rig.Playing=="Idle") {
                Application.CaptureScreenshot(Result("vesper-art-idle-front.png"));
                frontIdlePending=false;
            }
        } catch(Exception ex) {
            Note("presentation error="+ex);
            failed=true;Unbind();enabled=false;
        }
    }
    static void Fill(Rect rect,Color color) {
        GUI.color=color;GUI.DrawTexture(rect,Texture2D.whiteTexture);GUI.color=Color.white;
    }
    void Slot(Rect r,string slug,string key,string label,bool ready,float flash,float readyAt=0f,float labelPadding=20f) {
        float now=Time.unscaledTime;
        Color edge=now<flash ? new Color(1f,.88f,.42f) : new Color(.6f,.49f,.28f,.9f);
        Fill(r,edge);
        r=new Rect(r.x+2,r.y+2,r.width-4,r.height-4);
        GUI.color=ready?Color.white:new Color(.43f,.46f,.5f,1);
        GUI.DrawTexture(r,icons[slug],ScaleMode.ScaleAndCrop);GUI.color=Color.white;
        if(now<readyAt) {
            var timer=new Rect(r.xMax-24,r.y,24,15);
            Fill(timer,new Color(.025f,.035f,.055f,.84f));
            text.fontSize=10;text.alignment=TextAnchor.MiddleCenter;
            float seconds=readyAt-now;
            GUI.Label(timer,seconds<1f?seconds.ToString("0.0"):Mathf.CeilToInt(seconds).ToString(),text);
        }
        var lower=new Rect(r.x,r.yMax-13,r.width,13);
        Fill(lower,new Color(.025f,.035f,.055f,.91f));
        text.fontSize=10;text.alignment=TextAnchor.MiddleCenter;
        GUI.Label(lower,key,text);
        text.fontSize=11;
        GUI.Label(new Rect(r.x-labelPadding,r.yMax+4,r.width+2f*labelPadding,16),label,text);
    }
    void OnGUI() {
        if(HideReviewLabels) return;
        if(slot==0 && duelWinner!=0 && (duelWinner==lastParticipant || duelLoser==lastParticipant)) {
            var label=new GUIStyle(GUI.skin.label);
            label.normal.textColor=Color.white;label.alignment=TextAnchor.MiddleCenter;
            label.fontStyle=FontStyle.Bold;label.fontSize=Mathf.RoundToInt(Mathf.Clamp(Screen.height/48f,16,36));
            var banner=new Rect(Screen.width*.5f-137,Screen.height*.25f,274,48);
            var oldColor=GUI.color;
            Fill(banner,new Color(.035f,.043f,.055f,.92f));
            GUI.Label(banner,duelWinner==lastParticipant?"DUEL VICTORY":"DUEL DEFEAT",label);GUI.color=oldColor;
        }
        if(!IsLocal || rig==null || source==null || !rig.Root.activeSelf || icons.Count!=(IsIllaoi?IllaoiIcons.Length:12)) return;
        if(text==null) {
            text=new GUIStyle(GUI.skin.label);
            text.normal.textColor=new Color(.93f,.93f,.88f);text.fontStyle=FontStyle.Bold;
        }
        var prev=GUI.matrix;var color=GUI.color;int depth=GUI.depth;
        try {
            GUI.depth=-70;
            float scale=Mathf.Clamp(Screen.height/700f,.75f,2f);
            GUI.matrix=Matrix4x4.TRS(new Vector3(Screen.width*.5f,Screen.height-12*scale,0),Quaternion.identity,new Vector3(scale,scale,1));
            if(IsIllaoi) {IllaoiHud();return;}
            Fill(new Rect(-263,-103,526,104),new Color(.035f,.043f,.055f,.89f));
            float now=Time.unscaledTime;
            bool echoLive=now<echoEnd;
            var aim=Avatar.position+new Vector3(aimOffset.X,0,aimOffset.Y);
            bool ringing=now<flashRing || (echoLive && (echoPoint-aim).sqrMagnitude<=.65f*.65f);
            bool backbeat=echoLive && canBackbeat;
            Slot(new Rect(-249,-73,49,49),ringing?"ring-the-echo":"chime","M1",ringing?"RING THE ECHO":"CHIME",now>=chimeReady,Mathf.Max(flashChime,flashRing),chimeReady);
            bool discord=exHeld || now<flashDiscord;
            Slot(new Rect(-174,-73,49,49),discord?"discord":"undertone",discord?"EX M2":"M2",discord?"DISCORD":"UNDERTONE",now>=undertoneReady && (!discord || localEnergy>=25),Mathf.Max(flashUndertone,flashDiscord),undertoneReady);
            Slot(new Rect(-99,-73,49,49),backbeat?"backbeat":"echo-step","SPACE",backbeat?"BACKBEAT":"ECHO STEP",backbeat || now>=stepReady,flashStep,backbeat?0f:stepReady);
            ArenaSlots(now);
            int live=Time.unscaledTime<markDeadline?marks:0;
            Slot(new Rect(201,-73,49,49),"death-knell","F","DEATH KNELL",now>=knellReady && (live==3 || now<flashKnell),Mathf.Max(flashKnell,flashRejected),knellReady);
            text.fontSize=10;text.alignment=TextAnchor.MiddleRight;
            GUI.Label(new Rect(-71,-100,72,18),"RESONANCE",text);
            text.alignment=TextAnchor.MiddleLeft;
            GUI.Label(new Rect(-243,-100,112,18),"ENERGY  "+localEnergy+" / 100",text);
            for(int i=0;i<3;i++) {
                GUI.color=i<live?Color.white:new Color(.25f,.29f,.33f,1);
                GUI.DrawTexture(new Rect(8+20*i,-101,17,17),icons["resonance"]);
            }
        } finally {GUI.matrix=prev;GUI.color=color;GUI.depth=depth;}
    }
    void OnDestroy() {
        Unbind();if(rig!=null) rig.Dispose();
        foreach(var icon in icons.Values) if(icon!=null) Destroy(icon);
        if(views[slot]==this) views[slot]=null;
    }
}
