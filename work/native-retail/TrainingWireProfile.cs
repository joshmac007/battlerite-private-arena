using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Gameplay;
using Gameplay.GameObjects;
using StunNetwork;

public static class TrainingWireProfile
{
    static PrivateInputEdges intent=new PrivateInputEdges();
    static GameClient inputWorld;
    static void InputWorld(GameClient world)
    {
        if(object.ReferenceEquals(world,inputWorld)) return;
        inputWorld=world;
        intent=new PrivateInputEdges();
    }
    internal static void InputSync(int ticket,int actor,int sequence,bool receipts) {if(privateRegistry) intent.Sync(ticket,actor,sequence,receipts);}
    internal static void ReceiveCue(VesperCue cue,Action<VesperCue> accept) {intent.Cues.Receive(cue,accept);}
    public static void CaptureInput(GameClient world,GameObjectId actor,int tick,ref ClientInputData sample)
    {
        if(privateRegistry) {InputWorld(world);intent.Capture(actor,tick,sample);}
    }
    public static byte[] PrivateInputTrailer(GameClient world,int tick) {InputWorld(world);return intent.Write(tick);}
    static readonly bool enabled = Array.IndexOf(Environment.GetCommandLineArgs(), "-profileTrainingWire") >= 0;
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static bool captured;
    static GameObjectId target;
    static int frames;
    static string previous;
    static MethodInfo read;
    static readonly bool simulate = Array.IndexOf(Environment.GetCommandLineArgs(), "-simulateVesperInput") >= 0;
    static readonly bool simulateWalk = Array.IndexOf(Environment.GetCommandLineArgs(), "-simulateVesperWalk") >= 0;
    static readonly bool simulateBank = Array.IndexOf(Environment.GetCommandLineArgs(), "-simulateVesperBank") >= 0;
    static readonly bool simulateSupport = Array.IndexOf(Environment.GetCommandLineArgs(), "-simulateVesperSupport") >= 0;
    static readonly bool simulateRites = Array.IndexOf(Environment.GetCommandLineArgs(), "-simulateVesperRites") >= 0;
    static readonly FieldInfo nativeTick = typeof(GameClient).GetFields(Any | BindingFlags.DeclaredOnly)
        .Single(f=>f.Name=="#g" && f.FieldType==typeof(int));
    static int observedTick = -1, walkOwner, walkStart = -1;
    static string walkStartFile;
    static MathCore.Vector2 walkPosition, correction;
    static int correctionUntil=-1;
    static int kitFirstInput=-1,kitLastInput=-1,kitSamples;
    static bool kitInputReady;
    static readonly bool waitForArt = Array.IndexOf(Environment.GetCommandLineArgs(), "-waitForVesperArt") >= 0;
    static int artInputStart=-1;
    static readonly bool privateRegistry = Array.IndexOf(Environment.GetCommandLineArgs(), "-vesperTrainingProfile") >= 0;
    public static int CompareGameTypes(int a, int b)
    {
        if(privateRegistry) {
            bool newA=a>=1937802501 && a<=1937802531, newB=b>=1937802501 && b<=1937802531;
            if (newA!=newB) return newA ? 1 : -1;
        }
        return a.CompareTo(b);
    }
    static bool reported;
    static GameObjectId player;
    static MathCore.Vector2 aim;
    static string ResultFile(string name)
    {
        var args = Environment.GetCommandLineArgs();
        int at = Array.IndexOf(args,"-wireResultDir");
        return at >= 0 ? Path.Combine(args[at+1],name) : name;
    }

    internal static void ObserveRiteCue(VesperCue cue)
    {
        if(!enabled || !privateRegistry) return;
        if(VesperOffenseInput.Mode=="illaoi" || VesperOffenseInput.UsesKitWarmup(VesperOffenseInput.Mode)) {
            string eventPath=ResultFile("illaoi-events.csv");
            string eventRow=string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4},{5},{6:R},{7:R},{8}\n",
                cue.Tick,cue.Actor,cue.Kind,cue.Marks,cue.DurationTicks,cue.Flags,cue.X,cue.Y,cue.Heading);
            File.AppendAllText(eventPath,(File.Exists(eventPath) ? "" : "tick,actor,action,marks,duration,flags,x,y,heading\n")+eventRow);
        }
        if(!simulateRites) return;
        string path=ResultFile("rite-events.csv");
        string row=string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4},{5}\n",
            cue.Tick,cue.Actor,cue.Kind,cue.Marks,cue.DurationTicks,cue.Flags);
        File.AppendAllText(path,(File.Exists(path) ? "" : "tick,actor,action,marks,duration,flags\n")+row);
    }

    static object Field(object record, string type, string name)
    {
        return record.GetType().GetFields(Any).Single(f => f.Name == name && f.FieldType.FullName == type).GetValue(record);
    }
    static object Call(object instance, string name, params object[] args)
    {
        return instance.GetType().GetMethod(name,Any,null,args.Select(a=>a.GetType()).ToArray(),null).Invoke(instance,args);
    }
    static readonly MethodInfo lookupType=typeof(GameClient).BaseType.GetMethods(Any)
        .Single(m=>m.Name=="TryGetTypeId" && m.GetParameters().Length==2);
    static bool TryType(GameClient world,GameObjectId entity,out int type)
    {
        var query=new object[]{entity,new GameObjectTypeId()};
        bool exists=(bool)lookupType.Invoke(world,query);
        type=exists ? ((GameObjectTypeId)query[1]).Id : 0;
        return exists;
    }

    static void Schema(GameClient world,GameObjectId id,string filename)
    {
        if(File.Exists(ResultFile(filename))) return;
        try {DescribeEntity(world,id,filename);}
        catch(Exception ex) {File.WriteAllText(ResultFile(filename),ex.ToString());}
    }
    static void DescribeEntity(GameClient world,GameObjectId id,string file)
    {
        var common=typeof(GameClient).BaseType;
        var type=(GameObjectTypeId)common.GetMethod("GetTypeId",Any,null,new[]{typeof(GameObjectId)},null).Invoke(world,new object[]{id});
        object net=common.GetProperty("NetworkStructure",Any).GetValue(world,null);
        object row=Call(Call(net,"#zPb"),"GetTypeData",type);
        var log=new List<string>();
        log.Add("entity="+id.Index+"/"+id.Generation+" type="+type.Id+" ungrouped="+Field(row,"System.UInt16","#a"));
        foreach(object group in (Array)Field(row,"#vNb.#SOb[]","#a"))
            log.Add("group="+Field(group,"System.UInt16","#a")+","+Field(group,"System.UInt16","#b"));
        var states=(Array)Field(row,"#vNb.#TOb[]","#a");
        var names=new Dictionary<int,string>();
        var hash=typeof(GameClient).Assembly.GetType("#vNb.#bm").GetMethod("#TQb",Any);
        foreach(string name in new[]{"Position","LastPosition","Health","MaxHealth","Character","CharacterId","ControlledObject","Team","UserId","Owner","AimDirection","Ability1","Ability7","CharacterType","CharacterTypeId","IsDead","Model"})
            names[(int)hash.Invoke(null,new object[]{name})]=name;
        var get=common.GetMethods(Any).Single(m=>m.Name=="TryGetState"&&!m.IsGenericMethod && m.GetParameters().Length==3 && m.GetParameters()[1].ParameterType==typeof(int) && m.GetParameters()[2].ParameterType==typeof(GameValue).MakeByRefType());
        foreach(object state in states) {
            int key=(int)Field(state,"System.Int32","#a"); string name;
            names.TryGetValue(key,out name);
            object[] args={id,key,null};
            bool found=(bool)get.Invoke(world,args);
            log.Add("key="+key+" name="+name+" sync="+Convert.ToInt32(Field(state,"Gameplay.DataIO.SyncType","#a"))+
                    " type="+((GameValue)Field(state,"Gameplay.GameValue","#a")).Type+
                    " min="+Field(state,"Gameplay.GameValue","#b")+" max="+Field(state,"Gameplay.GameValue","#c")+
                    " prec="+Field(state,"System.Int32","#b")+" value="+(found?args[2]:null));
        }
        foreach(var field in typeof(GameClient).GetFields(Any)) {
            if(!field.FieldType.IsGenericType || !field.FieldType.FullName.StartsWith("Gameplay.Functions.GameFunction")) continue;
            var delegateType=field.FieldType.GetGenericArguments()[0];
            var invoke=delegateType.GetMethod("Invoke");
            if(invoke==null || !invoke.GetParameters().Any(p=>p.ParameterType==typeof(NetBufferIn).MakeByRefType())) continue;
            foreach(object func in (Array)Call(field.GetValue(world),"#qic",type)) {
                foreach(var f in func.GetType().GetFields(Any)) {
                    var d=f.GetValue(func) as Delegate;
                    if(d!=null) log.Add("reader="+d.Method.DeclaringType.FullName+"::"+d.Method.Name);
                }
            }
        }
        File.WriteAllLines(ResultFile(file),log.ToArray());
    }
    public static void Dummy(GameObjectTypeId type, GameClient world, GameObjectId entity)
    {
        if (!enabled || captured || type.Id != 402645651 || entity.Index != 16) return;
        captured = true;
        target = entity;
        if(privateRegistry) target=new GameObjectId{Index=201,Generation=1};
        var log = new List<string>();
        try
        {
            var common = typeof(GameClient).BaseType;
            read = common.GetMethods(Any).Single(m => m.Name == "TryGetState" && !m.IsGenericMethod &&
                m.GetParameters().Length == 3 && m.GetParameters()[1].ParameterType == typeof(string) &&
                m.GetParameters()[2].ParameterType == typeof(GameValue).MakeByRefType());
            object net = common.GetProperty("NetworkStructure",Any).GetValue(world,null);
            if(privateRegistry) {
                var index=net.GetType().GetMethod("#iOb",Any);
                log.Add("VesperIndex="+index.Invoke(net,new object[]{new GameObjectTypeId(1937802501)}));
            }
            object row = Call(Call(net,"#zPb"),"GetTypeData",type);
            int hash = (int)typeof(GameClient).Assembly.GetType("#vNb.#bm").GetMethod("#TQb",Any).Invoke(null,new object[]{"Health"});
            log.Add("maxFrame=" + ((int)common.GetMethod("#s2b",Any).Invoke(world,null) * (int)common.GetMethod("#t2b",Any).Invoke(world,null)));
            log.Add("healthHash=" + hash);
            log.Add("ungrouped=" + Field(row,"System.UInt16","#a"));
            foreach(object group in (Array)Field(row,"#vNb.#SOb[]","#a"))
                log.Add("group=" + Field(group,"System.UInt16","#a") + "," + Field(group,"System.UInt16","#b"));
            foreach(object state in (Array)Field(row,"#vNb.#TOb[]","#a"))
                log.Add("state=" + Field(state,"System.Int32","#a") + " sync=" + Convert.ToInt32(Field(state,"Gameplay.DataIO.SyncType","#a")) +
                        " default=" + Field(state,"Gameplay.GameValue","#a") + " min=" + Field(state,"Gameplay.GameValue","#b") +
                        " max=" + Field(state,"Gameplay.GameValue","#c") + " precision=" + Field(state,"System.Int32","#b"));
        }
        catch (Exception ex) { log.Add("error=" + ex); }
        File.WriteAllLines(ResultFile("dummy-schema.txt"), log.ToArray());
    }
    public static void Frame(GameClient world, ref NetBufferIn buffer)
    {
        VesperPresentation.Track(world);
        if (!enabled) return;
        if (frames++ < 12)
            File.AppendAllText(ResultFile("frame-prefix.txt"), buffer.Position + " " + buffer.LengthBits + " " +
                BitConverter.ToString(buffer.Data,0,Math.Min(16,buffer.LengthBytes)) + Environment.NewLine);
        if (read == null) return;
        if (privateRegistry && (simulateWalk || simulateBank || simulateSupport || simulateRites || VesperOffenseInput.Enabled)) ObserveWalk(world);
        if (VesperPresentation.CaptureImages && privateRegistry && frames==140) UnityEngine.Application.CaptureScreenshot(ResultFile("native-training-view.png"));
        if (privateRegistry && frames%45==0) {
            object[] coords={target,"Position",null};
            if((bool)read.Invoke(world,coords))
                File.AppendAllText(ResultFile("dummy-positions.txt"),frames+" "+coords[2]+Environment.NewLine);
        }
        if (privateRegistry && frames%45==0) {
            var own=(GameObjectId)Call(world,"#8Tb");
            if(own.Generation==1 && (own.Index==200 || own.Index==202)) {
                int tick=(int)nativeTick.GetValue(world);
                string csv=ResultFile("champion-types.csv");
                var rows=new List<string>();
                if(!File.Exists(csv)) rows.Add("tick,controlled,actor,type");
                foreach(uint seat in new uint[]{200,202}) {
                    var id=new GameObjectId{Index=seat,Generation=1};int type;
                    if(!TryType(world,id,out type)) continue;
                    rows.Add(tick+","+own.Index+","+seat+","+type);
                    File.AppendAllText(ResultFile("spawned-champion.txt"),frames+" entity="+seat+"/1 type="+type+Environment.NewLine);
                    if(type==1937802501) Schema(world,id,"vesper-schema.txt");
                    if(type==1937802518) Schema(world,id,"illaoi-schema.txt");
                }
                if(rows.Count!=0) File.AppendAllText(csv,string.Join(Environment.NewLine,rows.ToArray())+Environment.NewLine);
                if(!File.Exists(ResultFile("user-schema.txt"))) {
                    object user=Call(world,"GetUser",Call(world,"#6Sb"));
                    Schema(world,(GameObjectId)Field(user,"Gameplay.GameObjects.GameObjectId","#a"),"user-schema.txt");
                }
                Schema(world,own,"actor-schema.txt");
                int targetType;if(TryType(world,target,out targetType)) Schema(world,target,"target-schema.txt");
            }
        }
        if (!reported && frames >= (privateRegistry ? 100 : 55))
        {
            player = (GameObjectId)Call(world,"#8Tb");
            object[] from = {player,"Position",null}, to = {target,"Position",null};
            if ((bool)read.Invoke(world,from) && (bool)read.Invoke(world,to)) {
                MathCore.Vector2 a = (GameValue)from[2], b = (GameValue)to[2];
                aim = b-a;
                File.WriteAllText(ResultFile("training-positions.txt"), player + " " + a + " -> " + target + " " + b + " distance=" + aim.Length());
                reported = true;
            }
        }
        object[] args = {target,"Health",null};
        if (!(bool)read.Invoke(world,args)) return;
        string hp = args[2].ToString();
        if (hp == previous) return;
        previous = hp;
        File.AppendAllText(ResultFile("frame-health.txt"), frames + " " + target.Index + "/" + target.Generation + " " + hp + Environment.NewLine);
        if (VesperPresentation.CaptureImages && privateRegistry && hp=="36") UnityEngine.Application.CaptureScreenshot(ResultFile("vesper-aimed-hit.png"));
    }
    static void ObserveWalk(GameClient world)
    {
        // This callback runs before the incoming frame is applied. Log the last
        // fully applied world tick alongside positions read from that same world.
        int tick=(int)nativeTick.GetValue(world);
        if(tick<=observedTick) return;
        var owner=(GameObjectId)Call(world,"#8Tb");
        if(owner.Generation!=1 || (owner.Index!=200 && owner.Index!=202)) return;
        var ids=new[]{200,202};
        var rows=new string[2];
        var vitals=new string[2];
        for(int i=0;i<ids.Length;i++) {
            var id=new GameObjectId{Index=(ushort)ids[i],Generation=1};
            object[] query={id,"Position",null};
            if(!(bool)read.Invoke(world,query)) return;
            MathCore.Vector2 position=(GameValue)query[2];
            if(id.Index==owner.Index) walkPosition=position;
            if(VesperOffenseInput.Mode=="illaoi-kit") IllaoiKitInput.ObservePosition(ids[i],position);
            rows[i]=string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3:R},{4:R}\n",
                tick,owner.Index,id.Index,position.X,position.Y);
            if(simulateSupport || simulateRites || VesperOffenseInput.Enabled) {
                object[] hp={id,"Health",null}, energy={id,"Energy",null};
                if((bool)read.Invoke(world,hp) && (bool)read.Invoke(world,energy))
                    vitals[i]=string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3:R},{4:R}\n",
                        tick,owner.Index,id.Index,(float)(GameValue)hp[2],(float)(GameValue)energy[2]);
            }
        }
        string path=ResultFile("champion-positions.csv");
        File.AppendAllText(path,(observedTick<0 ? "tick,controlled,actor,x,y\n" : "")+rows[0]+rows[1]);
        if(vitals[0]!=null && vitals[1]!=null) {
            string vitalsPath=ResultFile("support-vitals.csv");
            File.AppendAllText(vitalsPath,(File.Exists(vitalsPath) ? "" : "tick,controlled,actor,hp,energy\n")+vitals[0]+vitals[1]);
        }
        observedTick=tick;
        walkOwner=(int)owner.Index;
        if(walkStart<0) {
            if(walkStartFile==null) walkStartFile=Path.Combine(Directory.GetParent(Path.GetDirectoryName(path)).FullName,"walk-start.txt");
            int value;
            if(File.Exists(walkStartFile) && int.TryParse(File.ReadAllText(walkStartFile).Trim(),out value) && value>=0)
                walkStart=value;
        }
    }

    static void BankInput(int age, ref ClientInputData input)
    {
        var move=new MathCore.Vector2(0f,0f);
        input.InputFlags=InputFlags.None;
        if(walkStart>=0 && walkOwner==200) {
            // Plant north from the origin, then approach the fork from its west.
            input.AimDirection=age<10 ? new MathCore.Vector2(0f,1f) : new MathCore.Vector2(1f,0f);
            input.AimLength=3f;
            if(age>=0 && age<9) input.InputFlags=InputFlags.Ability2;
            if(age>=10 && age<25) move=new MathCore.Vector2(-1f,0f);
            if(age>=28 && age<50) move=new MathCore.Vector2(0f,1f);
            if(age>=57 && age<69) {
                // One bounded correction accounts for the variable delivery ticks
                // of the two release edges. The 0.45-unit fork radius is physical.
                if(correctionUntil<0) {
                    var error=new MathCore.Vector2(-2f,3f)-walkPosition;
                    int ticks=(int)Math.Round(error.Length()*30f/4f);
                    correctionUntil=Math.Min(69,age+Math.Min(8,ticks));
                    if(ticks>0) correction=error.Normalized;
                }
                if(age<correctionUntil) move=correction;
            }
            if((age>=73 && age<81) || (age>=93 && age<101)) input.InputFlags=InputFlags.Ability1;
        }
        input.InputDirection=move;
        input.LocalSpaceInputDirection=move;
        if(move.X!=0f || move.Y!=0f) input.InputFlags|=InputFlags.Move;
    }

    public static void SimulatedInput(ref ClientInputData input)
    {
        if(privateRegistry && enabled && simulateRites) {
            VesperRiteInput.Apply(observedTick,walkStart,walkOwner,walkPosition,ref input);
            return;
        }
        if(privateRegistry && enabled && VesperOffenseInput.Enabled) {
            if(VesperOffenseInput.UsesKitWarmup(VesperOffenseInput.Mode) && !kitInputReady && walkOwner!=0 && observedTick!=kitLastInput) {
                if(kitFirstInput<0 || observedTick-kitLastInput>8) {kitFirstInput=observedTick;kitSamples=0;}
                kitLastInput=observedTick;
                kitSamples++;
                if(observedTick-kitFirstInput>=30 && kitSamples>=10) {
                    File.WriteAllText(ResultFile("kit-input-ready.txt"),observedTick.ToString(CultureInfo.InvariantCulture));
                    kitInputReady=true;
                }
            }
            VesperOffenseInput.Apply(VesperOffenseInput.Mode,observedTick,walkStart,walkOwner,walkPosition,ref input);
            return;
        }
        if(privateRegistry && enabled && simulateSupport) {
            VesperSupportInput.Apply(observedTick,walkStart,walkOwner,ref input);
            return;
        }
        if(privateRegistry && enabled && simulateBank) {
            BankInput(observedTick-walkStart,ref input);
            return;
        }
        if(privateRegistry && enabled && simulateWalk) {
            int walkAge=observedTick-walkStart;
            var move=new MathCore.Vector2(0f,0f);
            if(walkStart>=0 && walkOwner==200 && walkAge>=0 && walkAge<30) move=new MathCore.Vector2(-1f,0f);
            if(walkStart>=0 && walkOwner==202 && walkAge>=90 && walkAge<120) move=new MathCore.Vector2(0f,1f);
            input.InputDirection=move;
            input.LocalSpaceInputDirection=move;
            input.InputFlags=move.X!=0f || move.Y!=0f ? InputFlags.Move : InputFlags.None;
            return;
        }
        if (!simulate || !enabled || !reported || frames < 120) return;
        if(waitForArt && artInputStart<0) {
            var parent=Directory.GetParent(Path.GetDirectoryName(ResultFile("frame-health.txt")));
            if(!File.Exists(Path.Combine(parent.FullName,"art-ready"))) return;
            artInputStart=frames;
        }
        int age=frames-(waitForArt ? artInputStart : 120);
        if(age>=250) return;
        int slot=age/45;
        // Even the deliberate miss hovers the dummy. The host has to test the shot.
        input.AimDirection = slot==1 ? -aim.Normalized : aim.Normalized;
        input.AimLength = aim.Length();
        input.HoveredGameObject = target;
        if ((age % 45) < 18)
        {
            var button = slot==0 || slot==5 ? InputFlags.Ability7 : InputFlags.Ability1;
            input.InputFlags |= button;
        }
    }
}
