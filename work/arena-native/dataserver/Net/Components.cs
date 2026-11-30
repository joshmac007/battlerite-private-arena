// Component section ("tail") of an entity entry: the bits after the state-table fields and the
// component flag. The retail client reads it in GameClient.#TRb: for the object's type it walks
// GameDataInner.GetSortedScriptTypes(type) and calls every registered script class that has a
// Deserialize(GameClient, #Edc&, NetBufferIn&) method, in that order. Only a handful of those
// methods actually read bits; see Net/COMPONENTS.md for the layouts (taken from the retail IL).
//
// ComponentRegistry resolves the per-type chain with the retail data layer (DataIO.Load +
// GameDataInner, ~3 s once per process). ComponentCodec decodes the tail into typed payloads and
// writes them back with the retail writer.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Gameplay;
using StunNetwork;

namespace DataHost
{
    // Retail script type ids of the component deserializers that read wire bits.
    public static class ComponentIds
    {
        public const int NetworkMovement=306461617;            // #f.#cf
        public const int NetworkMovementLightweight=211763491; // #f.#ZK
        public const int Movement=1922345830;                  // #f.#vQ (#uQ)
        public const int Arena=1733162751;                     // #f.#yz
        public const int DeathRecapComponent=1906103926;       // #f.#TN
        public const int EggBrawlMode=620491620;               // #f.#7U
        public const int EasterEventArena=809212413;           // #f.#RE
        public const int PreMatchLobbyPlayer=65123262;         // #f.#aT
        public static bool IsGameModeEvents(int id){return id==Arena || id==DeathRecapComponent || id==EggBrawlMode || id==EasterEventArena;}
    }

    // One component's slice of the tail.
    public abstract class ComponentPayload
    {
        public int ComponentTypeId;      // retail script type id (the deserializer's GameObjectTypeId)
        public string Name;              // Gameplay.go.bin name of that type
        public int BitOffset=-1;         // offset inside the entry (decoded payloads only)
        public int Bits;                 // bits consumed on decode
        public override string ToString(){return Name+" ("+Bits+" bits)";}
    }

    // NetworkMovement (#f.#cf::Deserialize):
    //   IsInLineOfSight:1  HasPosition:1  [Position.X:float32  Position.Y:float32]
    // HasPosition=false: client sets SkipInterpolation (no position this snapshot, fog of war).
    // Velocity, From/ToPosition, From/ToTime, ErrorCorrection are derived client side; not on the wire.
    public sealed class NetworkMovementPayload : ComponentPayload
    {
        public bool IsInLineOfSight;
        public bool HasPosition;
        public MathCore.Vector2 Position;
        public NetworkMovementPayload(){ComponentTypeId=ComponentIds.NetworkMovement;Name="NetworkMovement";}
        public override string ToString(){return "NetworkMovement los="+IsInLineOfSight+(HasPosition?" pos="+Position.X.ToString("R")+","+Position.Y.ToString("R"):" no pos");}
    }

    // NetworkMovementLightweight (#f.#ZK): HasPosition:1 [float32 X, float32 Y].
    public sealed class LightweightMovementPayload : ComponentPayload
    {
        public bool HasPosition;
        public MathCore.Vector2 Position;
        public LightweightMovementPayload(){ComponentTypeId=ComponentIds.NetworkMovementLightweight;Name="NetworkMovementLightweight";}
    }

    // Movement (#f.#vQ::#uQ): HasPosition:1 [Position: ranged Vector2 (-250..250, precision 2) via #e6b::#uQ].
    public sealed class MovementPayload : ComponentPayload
    {
        public bool HasPosition;
        public MathCore.Vector2 Position;
        public MovementPayload(){ComponentTypeId=ComponentIds.Movement;Name="Movement";}
    }

    // One #vNb.#Z7b record: float32 X, float32 Y, GameObjectTypeId (type index ranged(-1, #8Nb)).
    // In v410 replays X,Y are world positions tagged with an ability type (e.g. AstralBeamAbility path points);
    // the client hands them to #vNb.#b::#vz(list, typeId, x, y).
    public struct GameModeEvent
    {
        public float X,Y;
        public MathCore.Vector2 Position{get{return new MathCore.Vector2(X,Y);}}
        public int TypeIndex;            // -1 = empty
        public int TypeId;               // resolved GameObjectTypeId.Id (0 when empty/unknown)
        public string TypeName;
        public override string ToString(){return X.ToString("R")+","+Y.ToString("R")+" "+(TypeName??TypeIndex.ToString());}
    }

    // Arena / DeathRecapComponent / EggBrawlMode / EasterEventArena (#f.#yz and siblings):
    //   Present:1  [ { More:1=1  event } ... More:1=0 ]
    public sealed class GameModeEventsPayload : ComponentPayload
    {
        public bool Present;
        public List<GameModeEvent> Events=new List<GameModeEvent>();
        public override string ToString(){return Name+" "+(Present?Events.Count+" events":"empty");}
    }

    // PreMatchLobbyPlayer (#f.#aT): two GameObjectTypeIds (ranged(-1, #8Nb) each).
    public sealed class PreMatchLobbyPlayerPayload : ComponentPayload
    {
        public int TypeIndex1=-1,TypeIndex2=-1;
        public PreMatchLobbyPlayerPayload(){ComponentTypeId=ComponentIds.PreMatchLobbyPlayer;Name="PreMatchLobbyPlayer";}
    }

    // Undecoded bits: an unknown component, or whatever is left when decoding failed.
    public sealed class RawComponentPayload : ComponentPayload
    {
        public byte[] Data;
        public string Reason;
        public RawComponentPayload(){Name="Raw";}
    }

    public sealed class ComponentRegistry
    {
        // Script type ids with a Deserialize method (38 in v410) -> class name.
        public IDictionary<int,string> Deserializers{get{return deser;}}
        // Max of the type-index range used by GameObjectTypeId on the wire (#vNb.#BPb::#8Nb).
        public int TypeIndexMax{get;private set;}
        public string Error{get;private set;}
        public bool Loaded{get{return Error==null;}}
        // Throws when the registry failed to load. Without it every component section decodes as raw bits (no positions,
        // no movement), which silently corrupts replay-driven results. DATAHOST_ALLOW_RAW_COMPONENTS=1 opts out.
        public ComponentRegistry Require()
        {
            if(Error!=null && Environment.GetEnvironmentVariable("DATAHOST_ALLOW_RAW_COMPONENTS")!="1")
                throw new InvalidOperationException("ComponentRegistry failed to load the retail data layer ("+(GameplayDataDir??schema.GameplayDataDir)+"): "+Error);
            return this;
        }
        // Directory whose Gameplay.go.bin built the chains (NetworkSchema.GameplayDataDir).
        public string GameplayDataDir{get;private set;}
        // Object types with a non-empty deserializing chain.
        public int TypesWithChain{get{return chains.Count;}}
        readonly Dictionary<int,string> deser=new Dictionary<int,string>();
        readonly Dictionary<int,int[]> chains=new Dictionary<int,int[]>();
        readonly NetworkSchema schema;

        static readonly object gate=new object();
        static readonly Dictionary<NetworkSchema,ComponentRegistry> cache=new Dictionary<NetworkSchema,ComponentRegistry>();
        public static ComponentRegistry For(NetworkSchema schema)
        {
            lock(gate){
                ComponentRegistry r;
                if(!cache.TryGetValue(schema,out r))cache[schema]=r=new ComponentRegistry(schema);
                return r;
            }
        }

        // Deserializing component chain (retail order) of an object type: script type ids.
        public int[] Chain(int typeId){int[] c;return chains.TryGetValue(typeId,out c)?c:new int[0];}
        public string NameOf(int componentTypeId){return schema.TypeName(componentTypeId)??componentTypeId.ToString();}

        ComponentRegistry(NetworkSchema s)
        {
            schema=s;
            try{Load();}catch(Exception ex){Error=ex.GetBaseException().GetType().Name+": "+ex.GetBaseException().Message;}
        }

        void Load()
        {
            var game=Retail.Game;
            TypeIndexMax=(int)schema.Net.GetType().GetMethod("#8Nb",Retail.All,null,Type.EmptyTypes,null).Invoke(schema.Net,null);
            Type[] types;
            try{types=game.GetTypes();}catch(ReflectionTypeLoadException ex){types=ex.Types.Where(t=>t!=null).ToArray();}
            foreach(var t in types){
                try{
                    foreach(var at in t.GetCustomAttributesData()){
                        if(at.AttributeType.Name!="GameObjectTypeIdAttribute")continue;
                        var m=t.GetMethod("Deserialize",Retail.All);
                        if(m!=null && m.GetParameters().Length==3)deser[(int)at.ConstructorArguments[0].Value]=t.FullName;
                    }
                }catch{}
            }
            var dataio=game.GetType("Gameplay.DataIO.DataIO",true);
            // The schema's own gameplay data (a private client's Battlerite folder carries custom types such as
            // Illaoi, 1937802518, that retail Gameplay.go.bin lacks).
            GameplayDataDir=schema.GameplayDataDir??RetailPaths.DataDir;
            // DataIO.Load holds Gameplay.go.bin / Enums exclusively while it reads: load from a private copy so concurrent
            // processes (other gates, hosts) never see the shared folder locked (specs/concurrency.md).
            string copy=RetailDataCopy.Create(GameplayDataDir);
            try{LoadChains(dataio,copy);}finally{RetailDataCopy.Delete(copy);}
        }

        void LoadChains(Type dataio,string copy)
        {
            var game=Retail.Game;
            var gp=dataio.GetMethod("Load",Retail.All).Invoke(null,new object[]{copy,schema.GameplayVersion==0?410:schema.GameplayVersion,(ushort)0,0,null,false,true});
            if(gp==null)throw new InvalidOperationException("DataIO.Load returned no data for "+GameplayDataDir);
            var innerT=game.GetType("Gameplay.GameDataInner",true);
            var inner=Activator.CreateInstance(innerT,true);
            innerT.GetMethods(Retail.All).First(m=>m.Name=="SetData" && m.GetParameters()[0].ParameterType==gp.GetType())
                .Invoke(inner,new object[]{gp,schema.Registry,false,null,null});
            var sorted=innerT.GetMethod("GetSortedScriptTypes",Retail.All);
            foreach(var row in schema.Types){
                var list=(System.Collections.IList)sorted.Invoke(inner,new object[]{new Gameplay.GameObjects.GameObjectTypeId(row.TypeId)});
                var c=new List<int>();
                foreach(Gameplay.GameObjects.GameObjectTypeId id in list)if(deser.ContainsKey(id.Id))c.Add(id.Id);
                if(c.Count>0)chains[row.TypeId]=c.ToArray();
            }
            if(chains.Count==0)throw new InvalidOperationException("no component chains resolved from "+GameplayDataDir);
        }
    }

    internal delegate MathCore.Vector2 ReadMoveVecFn(ref NetBufferIn r,int precision);
    internal delegate void WriteMoveVecFn(object writerBox,MathCore.Vector2 v,int precision);
    internal delegate void WriteFloatFn(object writerBox,float v);

    // Decodes/encodes the component section of one entity type. Thread-safe (stateless apart from caches).
    public sealed class ComponentCodec
    {
        public readonly NetworkSchema Schema;
        public readonly ComponentRegistry Registry;
        static ReadMoveVecFn readMoveVec;static WriteMoveVecFn writeMoveVec;static WriteFloatFn writeFloat;
        static readonly object gate=new object();

        public ComponentCodec(NetworkSchema schema){Schema=schema;Registry=ComponentRegistry.For(schema);InitBridges();}

        static void InitBridges()
        {
            lock(gate){
                if(writeFloat!=null)return;
                var e6b=Retail.Game.GetType("#vNb.#e6b",true);
                {
                    var m=e6b.GetMethod("#uQ",Retail.All,null,new[]{typeof(NetBufferIn).MakeByRefType(),typeof(int)},null);
                    var dm=new DynamicMethod("DH_ReadMoveVec",typeof(MathCore.Vector2),new[]{typeof(NetBufferIn).MakeByRefType(),typeof(int)},typeof(Retail).Module,true);
                    var il=dm.GetILGenerator();il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldarg_1);il.Emit(OpCodes.Call,m);il.Emit(OpCodes.Ret);
                    readMoveVec=(ReadMoveVecFn)dm.CreateDelegate(typeof(ReadMoveVecFn));
                }
                {
                    var m=e6b.GetMethod("#f5b",Retail.All,null,new[]{Retail.WriterType.MakeByRefType(),typeof(MathCore.Vector2),typeof(int)},null);
                    var dm=new DynamicMethod("DH_WriteMoveVec",typeof(void),new[]{typeof(object),typeof(MathCore.Vector2),typeof(int)},typeof(Retail).Module,true);
                    var il=dm.GetILGenerator();il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Unbox,Retail.WriterType);il.Emit(OpCodes.Ldarg_1);il.Emit(OpCodes.Ldarg_2);il.Emit(OpCodes.Call,m);il.Emit(OpCodes.Ret);
                    writeMoveVec=(WriteMoveVecFn)dm.CreateDelegate(typeof(WriteMoveVecFn));
                }
                {
                    var m=Retail.WriterType.GetMethod("Write",Retail.All,null,new[]{typeof(float)},null);
                    var dm=new DynamicMethod("DH_WriteFloat",typeof(void),new[]{typeof(object),typeof(float)},typeof(Retail).Module,true);
                    var il=dm.GetILGenerator();il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Unbox,Retail.WriterType);il.Emit(OpCodes.Ldarg_1);il.Emit(OpCodes.Call,m);il.Emit(OpCodes.Ret);
                    writeFloat=(WriteFloatFn)dm.CreateDelegate(typeof(WriteFloatFn));
                }
            }
        }

        // Decodes the tail (reader positioned after the component flag, limit = entry end).
        // Never throws: undecodable or leftover bits end up in a RawComponentPayload.
        public List<ComponentPayload> Decode(ref NetBufferIn r,ObjectSchema type)
        {
            var list=new List<ComponentPayload>();
            int start=r.Position;
            if(Registry.Loaded){
                var save=r;
                try{
                    foreach(var id in Registry.Chain(type.TypeId)){
                        var p=DecodeOne(ref r,id);
                        if(p!=null)list.Add(p);
                    }
                    if(r.Position>r.LengthBits)throw new FormatException("component section overrun");
                }catch(Exception ex){
                    r=save;list.Clear();
                    list.Add(TakeRaw(ref r,"decode failed: "+ex.GetBaseException().Message));
                    return list;
                }
            }
            if(r.Position<r.LengthBits)list.Add(TakeRaw(ref r,Registry.Loaded?"bits left after known components":"registry unavailable: "+Registry.Error));
            return list;
        }

        static RawComponentPayload TakeRaw(ref NetBufferIn r,string reason)
        {
            int left=r.LengthBits-r.Position;
            var p=new RawComponentPayload{BitOffset=r.Position,Bits=left,Data=new byte[(left+7)/8],Reason=reason};
            for(int i=0;i<left;i+=8){int n=Math.Min(8,left-i);p.Data[i/8]=(byte)r.ReadUInt32(n);}
            return p;
        }

        ComponentPayload DecodeOne(ref NetBufferIn r,int id)
        {
            int at=r.Position;
            ComponentPayload p;
            switch(id){
                case ComponentIds.NetworkMovement:{
                    var m=new NetworkMovementPayload{IsInLineOfSight=r.ReadBoolean(),HasPosition=r.ReadBoolean()};
                    if(m.HasPosition){float x=r.ReadFloat(),y=r.ReadFloat();m.Position=new MathCore.Vector2(x,y);}
                    p=m;break;}
                case ComponentIds.NetworkMovementLightweight:{
                    var m=new LightweightMovementPayload{HasPosition=r.ReadBoolean()};
                    if(m.HasPosition){float x=r.ReadFloat(),y=r.ReadFloat();m.Position=new MathCore.Vector2(x,y);}
                    p=m;break;}
                case ComponentIds.Movement:{
                    var m=new MovementPayload{HasPosition=r.ReadBoolean()};
                    if(m.HasPosition)m.Position=readMoveVec(ref r,2);
                    p=m;break;}
                case ComponentIds.PreMatchLobbyPlayer:{
                    var m=new PreMatchLobbyPlayerPayload();
                    m.TypeIndex1=r.ReadRangedInteger(-1,Registry.TypeIndexMax);
                    m.TypeIndex2=r.ReadRangedInteger(-1,Registry.TypeIndexMax);
                    p=m;break;}
                default:
                    if(!ComponentIds.IsGameModeEvents(id))return null;      // reads no bits
                    {
                        var m=new GameModeEventsPayload{ComponentTypeId=id,Name=Registry.NameOf(id),Present=r.ReadBoolean()};
                        if(m.Present){
                            while(r.ReadBoolean()){
                                if(r.Position>r.LengthBits)throw new FormatException("event list overrun");
                                var ev=new GameModeEvent{X=r.ReadFloat(),Y=r.ReadFloat(),TypeIndex=r.ReadRangedInteger(-1,Registry.TypeIndexMax)};
                                var s=ev.TypeIndex<0?null:Schema.ByWire(ev.TypeIndex+1);
                                if(s!=null){ev.TypeId=s.TypeId;ev.TypeName=s.Name;}
                                m.Events.Add(ev);
                            }
                        }
                        p=m;break;
                    }
            }
            p.BitOffset=at;p.Bits=r.Position-at;
            if(p.Name==null)p.Name=Registry.NameOf(id);
            return p;
        }

        // Writes the payloads (in list order) with the retail writer.
        internal void Encode(object w,List<ComponentPayload> list)
        {
            foreach(var p in list){
                var nm=p as NetworkMovementPayload;
                if(nm!=null){
                    Retail.WriteBool(w,nm.IsInLineOfSight);Retail.WriteBool(w,nm.HasPosition);
                    if(nm.HasPosition){writeFloat(w,nm.Position.X);writeFloat(w,nm.Position.Y);}
                    continue;
                }
                var lw=p as LightweightMovementPayload;
                if(lw!=null){
                    Retail.WriteBool(w,lw.HasPosition);
                    if(lw.HasPosition){writeFloat(w,lw.Position.X);writeFloat(w,lw.Position.Y);}
                    continue;
                }
                var mv=p as MovementPayload;
                if(mv!=null){
                    Retail.WriteBool(w,mv.HasPosition);
                    if(mv.HasPosition)writeMoveVec(w,mv.Position,2);
                    continue;
                }
                var ev=p as GameModeEventsPayload;
                if(ev!=null){
                    Retail.WriteBool(w,ev.Present);
                    if(ev.Present){
                        foreach(var e in ev.Events){
                            Retail.WriteBool(w,true);writeFloat(w,e.X);writeFloat(w,e.Y);
                            int idx=e.TypeIndex;
                            if(idx<0 && e.TypeId!=0){var s=Schema.ByTypeId(e.TypeId);if(s!=null)idx=s.Wire-1;}
                            Retail.WriteRanged(w,-1,Registry.TypeIndexMax,idx);
                        }
                        Retail.WriteBool(w,false);
                    }
                    continue;
                }
                var pl=p as PreMatchLobbyPlayerPayload;
                if(pl!=null){Retail.WriteRanged(w,-1,Registry.TypeIndexMax,pl.TypeIndex1);Retail.WriteRanged(w,-1,Registry.TypeIndexMax,pl.TypeIndex2);continue;}
                var raw=p as RawComponentPayload;
                if(raw!=null){for(int i=0;i<raw.Bits;i+=8){int n=Math.Min(8,raw.Bits-i);Retail.WriteBits(w,raw.Data[i/8],n);}continue;}
                throw new FormatException("Cannot encode component payload "+p.GetType().Name);
            }
        }

        // Builds the default payloads for a host-built entry of this type (all components, nothing synced).
        public List<ComponentPayload> CreateDefault(ObjectSchema type)
        {
            var list=new List<ComponentPayload>();
            foreach(var id in Registry.Chain(type.TypeId)){
                switch(id){
                    case ComponentIds.NetworkMovement:list.Add(new NetworkMovementPayload{IsInLineOfSight=true});break;
                    case ComponentIds.NetworkMovementLightweight:list.Add(new LightweightMovementPayload());break;
                    case ComponentIds.Movement:list.Add(new MovementPayload());break;
                    case ComponentIds.PreMatchLobbyPlayer:list.Add(new PreMatchLobbyPlayerPayload());break;
                    default:if(ComponentIds.IsGameModeEvents(id))list.Add(new GameModeEventsPayload{ComponentTypeId=id,Name=Registry.NameOf(id)});break;
                }
            }
            return list;
        }
    }
}
