using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using Gameplay;
using StunNetwork;

// Independent parser for stock Arena owner rows. Primitive payloads use the retail reader.
internal sealed class ArenaOwnerStudy
{
    const BindingFlags Any=BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly MethodInfo Decode=typeof(GameClient).Assembly.GetType("Gameplay.GameValueSerializer").GetMethod("Deserialize",Any);
    readonly GenericListSystem<GameValue,GameValueType> lists=new GenericListSystem<GameValue,GameValueType>(1,16,64,1,16,false,"owner study");
    readonly Dictionary<int,NativeArenaSchemas.Row> rows=new Dictionary<int,NativeArenaSchemas.Row>();
    readonly string registry;
    readonly int[] ids;
    readonly Dictionary<int,int> wire;
    static readonly string[] names={"AbilityIndex","AbilityGroupIndex","CooldownEndTime","Cooldown","IsDisabled","IsComboAbility","IsEXAbility","Charges","MaxCharges","SlotId","Disabled","AbilitiesInGroup","ShareCharges","ShareCooldown"};
    static readonly Dictionary<int,string> labels=names.ToDictionary(k=>StunShared.MurMurHash3.Hash(k),k=>k);
    ArenaOwnerStudy(string path){
        registry=path;var sorted=new List<int>();
        using(var r=new BinaryReader(File.OpenRead(path))){
            if(r.ReadInt32()!=1)throw new InvalidDataException("Registry version");
            int n=r.ReadInt32();
            for(int i=0;i<n;i++){int bits=r.ReadInt32();sorted.Add(r.ReadInt32());r.BaseStream.Position+=(bits+7)/8-4;}
        }
        // Private clients append their custom types after the original wire table.
        ids=new[]{0}.Concat(sorted.OrderBy(type=>type>=1937802501 && type<=1937802531).ThenBy(type=>type)).ToArray();
        wire=ids.Select((id,i)=>new{id,i}).ToDictionary(x=>x.id,x=>x.i);
    }
    sealed class Table{
        internal int Type;
        internal readonly Dictionary<string,string> Values=new Dictionary<string,string>();
        internal int Index(string field){return Values.ContainsKey(field)?int.Parse(Values[field]):0;}
    }
    NativeArenaSchemas.Row Schema(int type){
        if(!rows.ContainsKey(type))rows[type]=NativeArenaSchemas.Load(registry,type)[type];
        return rows[type];
    }
    string Field(ref NetBufferIn input,object desc){
        var zero=(GameValue)NativeArenaSchemas.Field(desc,"Gameplay.GameValue","#a");
        object[] args={null,input,zero,NativeArenaSchemas.Field(desc,"Gameplay.GameValue","#b"),
            NativeArenaSchemas.Field(desc,"Gameplay.GameValue","#c"),zero,NativeArenaSchemas.Field(desc,"Gameplay.GameValueType","#a"),
            NativeArenaSchemas.Field(desc,"System.Int32","#b"),zero,null,lists,true,true};
        if(!(bool)Decode.Invoke(null,args))throw new FormatException("Unsupported stock value "+zero.Type);
        input=(NetBufferIn)args[1];var v=(GameValue)args[2];
        if(v.Type!=GameValueType.GameValueList)return v.ToString();
        var elements=new List<string>();
        foreach(var item in lists.GetList((GenericListId)v))elements.Add(item.ToString());
        return string.Join(",",elements);
    }
    Table[] ReadList(ref NetBufferIn input){
        int count=input.ReadVariableInt32();if(count<0 || count>127)throw new InvalidDataException("Nested row count");
        var result=new Table[count];
        for(int i=0;i<count;i++){
            if(!input.ReadBoolean())continue;
            int type=ids[input.ReadRangedInteger(0,16383)];var table=result[i]=new Table{Type=type};
            var row=Schema(type);int start=0;
            foreach(int end in row.Ends){
                if(start!=0 && !input.ReadBoolean()){start=end;continue;}
                for(int slot=start;slot<end;slot++){
                    var f=row.Descriptors[slot];
                    int s=Convert.ToInt32(NativeArenaSchemas.Field(f,"Gameplay.DataIO.SyncType","#a"));
                    if((s!=1 && s!=2) || !input.ReadBoolean())continue;
                    int hash=(int)NativeArenaSchemas.Field(f,"System.Int32","#a");string name;
                    if(!labels.TryGetValue(hash,out name))name="hash:"+hash.ToString(CultureInfo.InvariantCulture);
                    table.Values.Add(name,Field(ref input,f));
                }
                start=end;
            }
        }
        return result;
    }
    void VerifyKit(ArenaOwnerKits kits,int champion,int[] expected){
        var e=kits.Initializer(champion,303,210,2);
        var input=new NetBufferIn(e.Data,e.Bits,0);
        if(!input.ReadBoolean() || input.ReadRangedInteger(0,1023)!=303 || input.ReadByte()!=1 ||
           ids[input.ReadRangedInteger(0,16383)]!=836664685 || !input.ReadBoolean() || !input.ReadBoolean() ||
           !input.ReadBoolean() || input.ReadRangedInteger(0,1023)!=210 || input.ReadByte()!=2)throw new InvalidDataException("Private owner reference");
        if(input.ReadBoolean())Field(ref input,Schema(836664685).Descriptors[1]);
        if(!input.ReadBoolean())throw new InvalidDataException("Missing groups");var groups=ReadList(ref input);
        if(!input.ReadBoolean())throw new InvalidDataException("Missing abilities");var abilities=ReadList(ref input);
        if(!input.ReadBoolean() || !input.ReadBoolean())throw new InvalidDataException("Missing slots");var slots=ReadList(ref input);
        if(!input.ReadBoolean() || input.Position!=input.LengthBits || slots.Length!=17)throw new InvalidDataException("Native owner baseline length");
        foreach(var a in abilities.Select((v,i)=>new{v,i}))if(a.i!=a.v.Index("AbilityIndex"))throw new InvalidDataException("Self index");
        foreach(var pair in expected.Select((type,i)=>new{type,i})){
            int index=slots[pair.i].Index("SlotId");
            if(abilities[index].Type!=pair.type || kits.AbilityIndex(champion,pair.type)!=index)throw new InvalidDataException("Slot does not resolve to native cast index");
        }
        var update=kits.Cooldowns(champion,303,new Dictionary<int,double>{{expected[1],21.3},{expected[3],0}});
        input=new NetBufferIn(update.Data,update.Bits,0);
        if(input.ReadBoolean() || input.ReadRangedInteger(0,1023)!=303 || !input.ReadBoolean() || !input.ReadBoolean() ||
           input.ReadBoolean() || input.ReadBoolean())throw new InvalidDataException("Private cooldown header");
        if(input.ReadBoolean())ReadList(ref input);
        if(!input.ReadBoolean())throw new InvalidDataException("Missing changed abilities");
        var changed=ReadList(ref input);
        foreach(int slot in new[]{1,3}){
            var updateRow=changed[slots[slot].Index("SlotId")];
            if(updateRow.Type!=expected[slot] || double.Parse(updateRow.Values["CooldownEndTime"],CultureInfo.InvariantCulture)!=(slot==1?21.3:0))throw new InvalidDataException("Cooldown update/reset");
        }
        if(input.ReadBoolean() || input.ReadBoolean() || input.Position!=input.LengthBits)throw new InvalidDataException("Cooldown tail");
        Console.WriteLine("Champion {0}, groups={1} abilities={2} slots={3}; owner relation, seven cast indexes, cooldown update and clear passed.",champion,groups.Length,abilities.Length,slots.Length);
    }
    object OwnerBaseline(ref NetBufferIn input){
        if(!input.ReadBoolean() || !input.ReadBoolean() || !input.ReadBoolean())
            throw new InvalidDataException("Not a complete owner baseline");
        int parent=input.ReadRangedInteger(0,1023),generation=input.ReadByte();
        string charged=input.ReadBoolean()?Field(ref input,Schema(836664685).Descriptors[1]):null;
        var groups=input.ReadBoolean()?ReadList(ref input):new Table[0];
        if(!input.ReadBoolean())throw new InvalidDataException("No ability table");
        var abilities=ReadList(ref input);
        if(!input.ReadBoolean() || !input.ReadBoolean())throw new InvalidDataException("No owner slots");
        var slots=ReadList(ref input);
        if(!input.ReadBoolean() || input.Position!=input.LengthBits || slots.Length!=17 ||
           abilities.Any(a=>a==null) || slots.Any(a=>a==null) || groups.Any(a=>a==null))
            throw new InvalidDataException("Incomplete baseline or unknown trailing state");
        Func<Table,object> row=t=>new{type=t.Type,fields=t.Values};
        var slotMap=slots.Select(s=>s.Index("SlotId")).ToArray();
        if(slotMap.Any(i=>i < -1 || i>=abilities.Length) ||
           abilities.Where((a,i)=>a.Index("AbilityIndex")!=i).Any())
            throw new InvalidDataException("Invalid slot or ability index");
        return new{parent,generation,charged,groups=groups.Select(row).ToArray(),
            abilities=abilities.Select(row).ToArray(),slots=slots.Select(row).ToArray(),
            boundTypes=slotMap.Select(i=>i<0?(int?)null:abilities[i].Type).ToArray()};
    }
    object OwnerDelta(ref NetBufferIn input){
        if(!input.ReadBoolean())return new{noStateChanges=true};
        if(!input.ReadBoolean())return new{publicTable=true};
        if(input.ReadBoolean()){input.ReadRangedInteger(0,1023);input.ReadByte();}
        if(input.ReadBoolean())Field(ref input,Schema(836664685).Descriptors[1]);
        var groups=input.ReadBoolean()?ReadList(ref input):new Table[0];
        var abilities=input.ReadBoolean()?ReadList(ref input):new Table[0];
        var slots=input.ReadBoolean() && input.ReadBoolean()?ReadList(ref input):new Table[0];
        if(input.Position<input.LengthBits)input.ReadBoolean();
        if(input.Position!=input.LengthBits)throw new InvalidDataException("Extra bits after owner delta");
        Func<Table[],object> compact=rows=>rows.Select((t,i)=>new{t,i}).Where(x=>x.t!=null)
            .Select(x=>new{index=x.i,type=x.t.Type,fields=x.t.Values}).ToArray();
        return new{groups=compact(groups),abilities=compact(abilities),slots=compact(slots)};
    }
    void DecodeBaselines(string path,bool deltas=false){
        var json=new JavaScriptSerializer();
        using(var stream=new BinaryReader(File.OpenRead(path)))
        using(var output=File.CreateText(path+".jsonl")){
            while(stream.BaseStream.Position<stream.BaseStream.Length){
                int length=stream.ReadInt32(),offset=stream.ReadInt32();
                var bytes=stream.ReadBytes((length+7)/8);
                if(bytes.Length!=(length+7)/8)throw new EndOfStreamException();
                var input=new NetBufferIn(bytes,length,0);input.Position=offset;
                try{output.WriteLine(json.Serialize(deltas?OwnerDelta(ref input):OwnerBaseline(ref input)));}
                catch(Exception e){output.WriteLine(json.Serialize(new{error=e.GetBaseException().Message}));}
            }
        }
    }
    static byte[] ExtractThorn(string replay){
        using(var stream=new BinaryReader(File.OpenRead(replay))){
            int header=stream.ReadInt32();stream.BaseStream.Position+=(header+7)/8;
            while(stream.BaseStream.Position<stream.BaseStream.Length){
                int category=stream.ReadByte();stream.ReadSingle();stream.ReadSingle();int bits=stream.ReadInt32();
                var bytes=stream.ReadBytes((bits+7)/8);if(category!=2 || bytes.Length<8 || bytes[0]!=65)continue;
                var frame=new NetBufferIn(bytes,bits,24);if(!frame.ReadBoolean())continue;
                frame.ReadRangedInteger(0,131071);frame.ReadRangedInteger(0,4194303);
                if(frame.ReadRangedInteger(0,63)!=0)continue;
                int count=frame.ReadRangedInteger(0,1023);
                for(int i=0;i<count;i++){
                    int length=frame.ReadRangedInteger(0,16383);var raw=frame.ReadBytes((length+7)/8);
                    if(length!=3382)continue;
                    var e=new NetBufferIn(raw,length,0);
                    if(e.ReadBoolean() && e.ReadRangedInteger(0,1023)==21 && e.ReadByte()==1 && e.ReadRangedInteger(0,16383)==4628)
                        return BitConverter.GetBytes(length).Concat(raw).ToArray();
                }
            }
        }
        throw new InvalidDataException("No expected private Thorn baseline in the selected stock v410 match.");
    }
    static void Main(string[] args){
        CultureInfo.DefaultThreadCurrentCulture=CultureInfo.InvariantCulture;GameValue.InitializeConverters();
        if(args.Length==3 && args[0]=="--decode-owner-deltas"){new ArenaOwnerStudy(args[1]).DecodeBaselines(args[2],true);return;}
        if(args.Length==3 && args[0]=="--decode-baselines"){new ArenaOwnerStudy(args[1]).DecodeBaselines(args[2]);return;}
        if(args.Length==3 && args[0]=="--generated-baseline"){
            var current=new ArenaOwnerStudy(Path.Combine(args[1],@"Battlerite\NetworkStructure.bin"));
            var kitsForBuild=ArenaOwnerKits.Load(args[1],current.wire);
            var baseline=kitsForBuild.Initializer(int.Parse(args[2]),303,210,2);
            var input=new NetBufferIn(baseline.Data,baseline.Bits,0);
            if(!input.ReadBoolean() || input.ReadRangedInteger(0,1023)!=303 || input.ReadByte()!=1 ||
               current.ids[input.ReadRangedInteger(0,16383)]!=836664685)throw new InvalidDataException("Unexpected child");
            Console.WriteLine(new JavaScriptSerializer().Serialize(current.OwnerBaseline(ref input)));return;
        }
        var registry=Path.Combine(args[0],@"Battlerite\NetworkStructure.bin");
        var probe=new ArenaOwnerStudy(registry);var kits=ArenaOwnerKits.Load(args[0],probe.wire);
        var fixture=Path.GetExtension(args[1])==".clientreplay"?ExtractThorn(args[1]):File.ReadAllBytes(args[1]);var generated=kits.Initializer(1463164578,21,20,1);
        if(!BitConverter.GetBytes(generated.Bits).Concat(generated.Data).SequenceEqual(fixture))throw new InvalidDataException("Thorn differs from authenticated stock owner baseline.");
        Console.WriteLine("Retail Thorn initialization matched all "+generated.Bits+" bits.");
        probe.VerifyKit(kits,1463164578,new[]{924650616,503632860,1959850778,1104790984,571225273,735405928,1086483653});
        probe.VerifyKit(kits,1,new[]{2031258179,5,47,776026463,64240820,1639501394,972014570});
        probe.VerifyKit(kits,1455985392,new[]{850881741,1291185906,716090704,1389576316,1007578494,353791176,248314929});
        probe.VerifyKit(kits,1422481252,new[]{713928362,375275413,1353508382,1445018825,1546404495,1283963825,16920816});
        if(kits.Initializer(1937802518,300,200,1)!=null)throw new InvalidDataException("Unexpected stock state on custom champion.");
    }
}
