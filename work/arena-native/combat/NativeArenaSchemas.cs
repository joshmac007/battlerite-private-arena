using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

// Load only the requested stock types using the same row parser and builder
// as the retail client. Slot offsets and the shared-field masks vary by hero.
internal sealed class NativeArenaSchemas
{
    const BindingFlags All=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    internal sealed class Row
    {
        public int[] Ends,Skip,OwnerSkip;
        public object[] Descriptors;
        public string[] EffectAssets;
        public Dictionary<int,int> Slots=new Dictionary<int,int>();
        public int Slot(string name){return Slots[StunShared.MurMurHash3.Hash(name)];}
    }
    internal int EffectWidth {get;private set;}
    internal int ReflectEffectCode {get;private set;}
    internal int StunEffectCode {get;private set;}
    readonly Dictionary<int,Row> rows=new Dictionary<int,Row>();
    public Row this[int type] {get{return rows[type];}}
    internal static object Field(object item,string type,string name)
    {
        return item.GetType().GetFields(All).Single(f=>f.FieldType.FullName==type && f.Name==name).GetValue(item);
    }
    public static NativeArenaSchemas Load(string file,params int[] requested)
    {
        var needed=new HashSet<int>(requested);
        var result=new NativeArenaSchemas();
        bool needEffects=needed.Contains(84456417);
        var a=typeof(Gameplay.GameClient).Assembly;
        var buf=a.GetType("StunNetwork.NetBufferIn");
        var parse=a.GetType("Gameplay.DataIO.DataIO").GetMethod("#6ic",All);
        using(var input=new BinaryReader(File.OpenRead(file))) {
            if(input.ReadInt32()!=1) throw new InvalidDataException("Unsupported game network structure.");
            int count=input.ReadInt32();
            for(int i=0;i<count && (needed.Count>0 || needEffects);i++) {
                int bits=input.ReadInt32(), size=(bits+7)/8;
                if(bits<32 || size>input.BaseStream.Length-input.BaseStream.Position)
                    throw new InvalidDataException("Invalid network row.");
                int id=input.ReadInt32();
                if(!needed.Remove(id)){input.BaseStream.Position+=size-4;continue;}
                input.BaseStream.Position-=4;
                object buffer=Activator.CreateInstance(buf,All,null,new object[]{input.ReadBytes(size),bits,0},null);
                var build=parse.Invoke(null,new[]{buffer});
                var raw=build.GetType().GetMethod("#cob",All).Invoke(build,new object[]{false});
                var ends=new List<int>{(ushort)Field(raw,"System.UInt16","#a")};
                foreach(var g in (Array)Field(raw,"#vNb.#SOb[]","#a"))
                    ends.Add((ushort)Field(g,"System.UInt16","#a")+(ushort)Field(g,"System.UInt16","#b"));
                var states=((Array)Field(raw,"#vNb.#TOb[]","#a")).Cast<object>().ToArray();
                var row=new Row{Ends=ends.ToArray(),Descriptors=states};
                var skip=new List<int>();var ownerSkip=new List<int>();
                for(int slot=0;slot<states.Length;slot++) {
                    var s=states[slot];row.Slots.Add((int)Field(s,"System.Int32","#a"),slot);
                    int sync=Convert.ToInt32(Field(s,"Gameplay.DataIO.SyncType","#a"));
                    // Public snapshot table: All and EveryoneExceptLocalUser
                    // participate. LocalUser and Code fields are omitted.
                    if(sync!=2 && sync!=8)skip.Add(slot);
                    if(sync!=2 && sync!=1)ownerSkip.Add(slot);
                }
                row.Skip=skip.ToArray();row.OwnerSkip=ownerSkip.ToArray(); result.rows.Add(id,row);
            }
            if(needEffects) {
                int n=input.ReadInt32();
                var assets=new string[n+1];assets[0]="None";
                for(int max=n;max>0;max>>=1)result.EffectWidth++;
                for(int i=0;i<n;i++){
                    string guid=BitConverter.ToString(input.ReadBytes(16)).Replace("-","").ToLowerInvariant();
                    assets[i+1]=guid;
                    if(guid=="93cddb34c2aada04f9fdaca51723c493")result.ReflectEffectCode=i+1;
                    if(guid=="dc533188cf6d24c4486fb067a65062c7")result.StunEffectCode=i+1;
                }
                if(result.ReflectEffectCode==0 || result.StunEffectCode==0)throw new InvalidDataException("Missing native Bulwark impact assets.");
                result.rows[84456417].EffectAssets=assets;
            }
        }
        if(needed.Count>0)throw new InvalidDataException("Missing requested network rows: "+string.Join(",",needed));
        return result;
    }
}
