// Every row of a NetworkStructure.bin (retail or private), loaded with the client's own loader
// (Gameplay.DataIO.DataIO.#4ic -> Gameplay.NetworkStructureData, #vNb.#QOb) and wrapped in the
// client's network type table (#vNb.#DPb), which the retail GameValueSerializer uses for
// GameObjectTypeId and EffectAsset indices.
//
// Type index (wire-1) = position in NetworkStructureData's object array. The retail loader builds it
// in NetworkStructureData.Builder.#cob, sorting rows by GameObjectTypeId.Id (Builder.<>c.#pOb,
// Int32.CompareTo). The private client patches that comparator to TrainingWireProfile.CompareGameTypes
// (work/native-retail/TrainingWireProfile.cs:51), which sorts the private custom ids
// 1937802501..1937802531 after every retail id; the private host uses the same order
// (ArenaFrames.cs ArenaWireTypes). For a private file the schema rebuilds NetworkStructureData from the
// loaded rows in that order, so every index the retail serializer emits or reads (spawn wire types,
// nested StateTable type indices, GameObjectTypeId values, component TypeIndex fields) uses it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gameplay;

namespace DataHost
{
    public enum NetSync : byte {None=0,LocalUser=1,All=2,Code=4,OtherUsers=8}

    public sealed class FieldDescriptor
    {
        public int Slot;                 // index in the row's state table (wire order)
        public int Hash;                 // MurMurHash3 of the state name
        public string Name;              // resolved from Gameplay.go.bin state names, or null
        public NetSync Sync;
        public byte SyncOptions;         // Gameplay.DataIO.SyncOptions
        public byte KeepHistory;         // Gameplay.DataIO.KeepHistoryType
        public int Extra;                // #TOb.#c (unidentified int)
        public GameValueType ValueType{get{return Default.Type;}}
        public GameValue Default,Min,Max;
        public GameValueType ElementType; // list element type (None when free-typed)
        public int Precision;
        public int Group;                // index into ObjectSchema.GroupEnds
        // Field participates in a snapshot for the given audience (LocalUser vs others).
        public bool SentTo(bool local){return Sync==NetSync.All || Sync==(local?NetSync.LocalUser:NetSync.OtherUsers);}
        public string Label{get{return Name??("#"+Hash);}}
        public override string ToString(){return Slot+":"+Label+" "+ValueType+" "+Sync;}
    }

    public sealed class ObjectSchema
    {
        public int Wire;                 // 1-based wire type index as sent in spawns (= type index + 1)
        public int Row;                  // row order in NetworkStructure.bin
        public int TypeId;               // GameObjectTypeId.Id
        public string Name;              // Gameplay.go.bin name, or null
        public FieldDescriptor[] Fields;
        public int[] GroupEnds;          // exclusive end slot of each group; group 0 always present
        readonly Dictionary<int,int> byHash=new Dictionary<int,int>();
        internal object Raw;             // Gameplay.NetworkedGameObject
        internal void Index(){foreach(var f in Fields)if(!byHash.ContainsKey(f.Hash))byHash.Add(f.Hash,f.Slot);}
        public int SlotOf(string name){int s;return byHash.TryGetValue(StunShared.MurMurHash3.Hash(name),out s)?s:-1;}
        public int SlotOf(int hash){int s;return byHash.TryGetValue(hash,out s)?s:-1;}
        public FieldDescriptor Field(string name){int s=SlotOf(name);return s<0?null:Fields[s];}
        public override string ToString(){return (Name??"?")+" ("+TypeId+", wire "+Wire+")";}
    }

    // How type indices are assigned (see the file comment).
    public enum TypeOrdering
    {
        Auto=0,            // PrivateAppended when the file contains a custom id, else Retail (identical then)
        Retail=1,          // retail client: sorted by id
        PrivateAppended=2  // private client/host: sorted by id with the custom id range appended
    }

    public sealed class NetworkSchemaOptions
    {
        public TypeOrdering Ordering=TypeOrdering.Auto;
        // Custom id range the private client sorts last (TrainingWireProfile.CompareGameTypes).
        public int CustomIdMin=NetworkSchema.PrivateCustomIdMin,CustomIdMax=NetworkSchema.PrivateCustomIdMax;
        // Directory holding the Gameplay.go.bin the component registry loads (DataIO.Load).
        // Null: the directory of the gameplayBin passed to Load, else the retail data directory.
        public string GameplayDataDir;
        // Gameplay version passed to DataIO.Load for the component registry.
        public int GameplayVersion=410;
    }

    public sealed class NetworkSchema
    {
        public const int PrivateCustomIdMin=1937802501,PrivateCustomIdMax=1937802531;
        public ObjectSchema[] Types{get;private set;}     // indexed by Wire-1
        public string[] EffectGuids{get;private set;}     // indexed by effect index (as #eOb returns)
        public int NumTypes{get;private set;}
        public int NumEffects{get;private set;}
        internal object Net{get;private set;}             // #vNb.#DPb, implements #vNb.#BPb
        internal object Registry{get;private set;}        // #vNb.#QOb
        readonly Dictionary<int,ObjectSchema> byTypeId=new Dictionary<int,ObjectSchema>();
        readonly Dictionary<int,string> names=new Dictionary<int,string>();
        readonly Dictionary<int,string> typeNames=new Dictionary<int,string>();

        public ObjectSchema ByWire(int wire){return wire>=1 && wire<=Types.Length?Types[wire-1]:null;}
        public ObjectSchema ByTypeId(int id){ObjectSchema s;return byTypeId.TryGetValue(id,out s)?s:null;}
        public string NameOfHash(int hash){string n;return names.TryGetValue(hash,out n)?n:null;}
        public string TypeName(int typeId){string n;return typeNames.TryGetValue(typeId,out n)?n:null;}
        public IDictionary<int,string> StateNames{get{return names;}}
        // Ordering actually applied (never Auto) and its custom range.
        public TypeOrdering Ordering{get;private set;}
        public int CustomIdMin{get;private set;}
        public int CustomIdMax{get;private set;}
        public bool IsCustomTypeId(int id){return id>=CustomIdMin && id<=CustomIdMax;}
        public int CustomTypeCount{get;private set;}       // rows with an id in the custom range
        public string NetworkStructurePath{get;private set;}
        public string GameplayBin{get;private set;}       // file the state/type names came from (null if none)
        public string GameplayDataDir{get;private set;}   // directory the component registry loads
        public int GameplayVersion{get;private set;}
        // 0-based type index as written on the wire for GameObjectTypeId values and nested tables (-1 if unknown).
        public int TypeIndexOf(int typeId){var s=ByTypeId(typeId);return s==null?-1:s.Wire-1;}
        public int WireOf(int typeId){var s=ByTypeId(typeId);return s==null?0:s.Wire;}
        public ObjectSchema ByTypeIndex(int index){return ByWire(index+1);}
        // Type index the retail GameValueSerializer uses for this id (asks this schema's #DPb directly).
        public int SerializerTypeIndex(int typeId)
        {
            return (int)Net.GetType().GetMethod("#iOb",Retail.All).Invoke(Net,new object[]{new Gameplay.GameObjects.GameObjectTypeId(typeId)});
        }

        static NetworkSchema shared;
        static readonly object gate=new object();
        // Process-wide instance for the default install (immutable after load; safe across threads).
        public static NetworkSchema Default{get{lock(gate){return shared??(shared=Load(RetailPaths.NetworkStructure,RetailPaths.GameplayBin));}}}

        // Loads any NetworkStructure.bin with Auto ordering: a private file (custom ids present) gets the
        // private client's index order, a retail file the retail order. gameplayBin (optional) supplies names
        // and, for the component registry, the gameplay data directory (its folder).
        public static NetworkSchema Load(string networkStructure,string gameplayBin=null)
        {
            return Load(networkStructure,gameplayBin,null);
        }

        // A client directory (the folder containing Battlerite\NetworkStructure.bin and Gameplay.go.bin,
        // or that Battlerite data folder itself).
        public static NetworkSchema LoadClient(string clientDir,NetworkSchemaOptions options=null)
        {
            string data=File.Exists(Path.Combine(clientDir,"NetworkStructure.bin"))?clientDir:Path.Combine(clientDir,"Battlerite");
            string gp=Path.Combine(data,"Gameplay.go.bin");
            return Load(Path.Combine(data,"NetworkStructure.bin"),File.Exists(gp)?gp:null,options);
        }

        public static NetworkSchema Load(string networkStructure,string gameplayBin,NetworkSchemaOptions options)
        {
            options=options??new NetworkSchemaOptions();
            Retail.Init();
            var s=new NetworkSchema();
            s.NetworkStructurePath=networkStructure;s.CustomIdMin=options.CustomIdMin;s.CustomIdMax=options.CustomIdMax;
            s.GameplayVersion=options.GameplayVersion;
            if(gameplayBin!=null && File.Exists(gameplayBin)){s.LoadNames(gameplayBin);s.GameplayBin=gameplayBin;}
            s.GameplayDataDir=options.GameplayDataDir??(s.GameplayBin!=null?Path.GetDirectoryName(Path.GetFullPath(s.GameplayBin)):RetailPaths.DataDir);
            var load=Retail.Game.GetType("Gameplay.DataIO.DataIO",true).GetMethod("#4ic",Retail.All,null,new[]{typeof(Stream)},null);
            using(var file=SharedFile.Open(networkStructure))s.Registry=load.Invoke(null,new object[]{file});
            if(s.Registry==null)throw new InvalidDataException("Retail loader rejected "+networkStructure);
            s.ApplyOrdering(options.Ordering);
            var netType=Retail.Game.GetType("#vNb.#DPb",true);
            s.Net=Activator.CreateInstance(netType,Retail.All,null,new[]{s.Registry,null},null);
            var nt=s.Net.GetType();
            s.NumTypes=(int)nt.GetProperty("NumOfTypes",Retail.All).GetValue(s.Net,null);
            s.NumEffects=(int)nt.GetProperty("NumOfEffects",Retail.All).GetValue(s.Net,null);
            var iOb=nt.GetMethod("#iOb",Retail.All);
            var objects=(Array)s.Registry.GetType().GetProperty("GameObjects",Retail.All).GetValue(s.Registry,null);
            var types=new ObjectSchema[s.NumTypes];
            for(int row=0;row<objects.Length;row++){
                var raw=objects.GetValue(row);
                var tid=(Gameplay.GameObjects.GameObjectTypeId)Retail.Field(raw,"Gameplay.GameObjects.GameObjectTypeId","#a");
                int index=(int)iOb.Invoke(s.Net,new object[]{tid});
                var o=new ObjectSchema{Row=row,TypeId=tid.Id,Wire=index+1,Raw=raw,Name=s.TypeName(tid.Id)};
                var ends=new List<int>{(ushort)Retail.Field(raw,"System.UInt16","#a")};
                foreach(var g in (Array)Retail.Field(raw,"#vNb.#SOb[]","#a"))
                    ends.Add((ushort)Retail.Field(g,"System.UInt16","#a")+(ushort)Retail.Field(g,"System.UInt16","#b"));
                o.GroupEnds=ends.ToArray();
                var states=(Array)Retail.Field(raw,"#vNb.#TOb[]","#a");
                o.Fields=new FieldDescriptor[states.Length];
                int group=0;
                for(int slot=0;slot<states.Length;slot++){
                    var st=states.GetValue(slot);
                    while(group<o.GroupEnds.Length-1 && slot>=o.GroupEnds[group])group++;
                    var f=new FieldDescriptor{
                        Slot=slot,Hash=(int)Retail.Field(st,"System.Int32","#a"),
                        Default=(GameValue)Retail.Field(st,"Gameplay.GameValue","#a"),
                        Min=(GameValue)Retail.Field(st,"Gameplay.GameValue","#b"),
                        Max=(GameValue)Retail.Field(st,"Gameplay.GameValue","#c"),
                        Precision=(int)Retail.Field(st,"System.Int32","#b"),
                        Extra=(int)Retail.Field(st,"System.Int32","#c"),
                        ElementType=(GameValueType)Retail.Field(st,"Gameplay.GameValueType","#a"),
                        Sync=(NetSync)Convert.ToByte(Retail.Field(st,"Gameplay.DataIO.SyncType","#a")),
                        SyncOptions=Convert.ToByte(Retail.Field(st,"Gameplay.DataIO.SyncOptions","#a")),
                        KeepHistory=Convert.ToByte(Retail.Field(st,"Gameplay.DataIO.KeepHistoryType","#a")),
                        Group=group};
                    f.Name=s.NameOfHash(f.Hash);
                    o.Fields[slot]=f;
                }
                o.Index();
                if(index<0 || index>=types.Length || types[index]!=null)throw new InvalidDataException("Unexpected type index "+index+" for "+tid.Id);
                types[index]=o;
                s.byTypeId[o.TypeId]=o;
            }
            s.Types=types;
            var kOb=nt.GetMethod("#kOb",Retail.All);
            s.EffectGuids=new string[s.NumEffects];
            for(int i=0;i<s.NumEffects;i++){
                var e=(Gameplay.View.EffectAsset)kOb.Invoke(s.Net,new object[]{i});
                s.EffectGuids[i]=e.GUID.ToString();
            }
            return s;
        }

        // Re-creates NetworkStructureData with the rows in the requested order (the private client runs the
        // same Builder with a patched comparator; NetworkStructureData's constructor assigns index = position).
        void ApplyOrdering(TypeOrdering requested)
        {
            var regType=Registry.GetType();
            var objects=(Array)regType.GetMethod("#bOb",Retail.All,null,Type.EmptyTypes,null).Invoke(Registry,null);
            var effects=(Array)regType.GetMethod("#cOb",Retail.All,null,Type.EmptyTypes,null).Invoke(Registry,null);
            var ids=new int[objects.Length];
            for(int i=0;i<objects.Length;i++)
                ids[i]=((Gameplay.GameObjects.GameObjectTypeId)Retail.Field(objects.GetValue(i),"Gameplay.GameObjects.GameObjectTypeId","#a")).Id;
            CustomTypeCount=ids.Count(IsCustomTypeId);
            Ordering=requested==TypeOrdering.Auto?(CustomTypeCount>0?TypeOrdering.PrivateAppended:TypeOrdering.Retail):requested;
            int lo=CustomIdMin,hi=CustomIdMax;
            Comparison<int> cmp;
            if(Ordering==TypeOrdering.PrivateAppended)
                cmp=(a,b)=>{bool x=ids[a]>=lo && ids[a]<=hi,y=ids[b]>=lo && ids[b]<=hi;return x!=y?(x?1:-1):ids[a].CompareTo(ids[b]);};
            else cmp=(a,b)=>ids[a].CompareTo(ids[b]);
            var order=Enumerable.Range(0,ids.Length).ToArray();
            Array.Sort(order,cmp);
            bool same=true;for(int i=0;i<order.Length;i++)if(order[i]!=i){same=false;break;}
            if(same)return;                                       // the loader's order already matches
            var sorted=Array.CreateInstance(objects.GetType().GetElementType(),objects.Length);
            for(int i=0;i<order.Length;i++)sorted.SetValue(objects.GetValue(order[i]),i);
            var ctor=regType.GetConstructors(Retail.All).First(c=>c.GetParameters().Length==2 && c.GetParameters()[0].ParameterType.IsGenericType);
            Registry=ctor.Invoke(new object[]{sorted,effects});
        }

        void LoadNames(string gameplayBin)
        {
            var decode=typeof(StunShared.MurMurHash3).Assembly.GetType("StunShared.SJSONBinary").GetMethod("Decode");
            Dictionary<string,object> root;
            using(var file=new BinaryReader(SharedFile.Open(gameplayBin)))root=(Dictionary<string,object>)decode.Invoke(null,new object[]{file});
            foreach(Dictionary<string,object> row in (List<object>)root["GameObjects"]){
                object id,name;
                if(row.TryGetValue("Id",out id) && row.TryGetValue("Name",out name))typeNames[Convert.ToInt32(id)]=(string)name;
                object states;
                if(!row.TryGetValue("States",out states))continue;
                foreach(Dictionary<string,object> field in (List<object>)states){
                    var n=(string)field["Name"];
                    int h=StunShared.MurMurHash3.Hash(n);
                    if(!names.ContainsKey(h))names.Add(h,n);
                }
            }
        }
    }
}
