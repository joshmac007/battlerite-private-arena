using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
class DumpStockRows {
 const BindingFlags All=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
 static object Field(object r,string type,string name){return r.GetType().GetFields(All).Single(f=>f.Name==name&&f.FieldType.FullName==type).GetValue(r);}
 static void Main(string[] args) {
 string game=args[0],managed=Path.Combine(game,@"Battlerite_Data\Managed"); var a=Assembly.LoadFrom(Path.Combine(managed,"MergedUnity.dll"));
 var b=a.GetType("StunNetwork.NetBufferIn");
 var get=a.GetType("Gameplay.DataIO.DataIO").GetMethod("#6ic",All);
 var hash=Assembly.LoadFrom(Path.Combine(managed,"MergedShared.dll")).GetType("StunShared.MurMurHash3").GetMethod("Hash",new[]{typeof(string)});
 var names="Health MaxHealth RecoverableHealth Energy Rage MaxRage Position Direction Owner Team AbilityType TargetsHit AimDirection MainCast CastTime AbilityCastTime AbilityCastTimer CastingAbility CastObject RageOnCast ActiveAbility ControlledObject CastStartTime LastCastTime IsCasting AbilityState LastAbility AttackDuration Orientation".Split(' ').ToDictionary(s=>(int)hash.Invoke(null,new object[]{s}));
 var targets=new HashSet<int>(args.Skip(1).Select(int.Parse));
 using(var r=new BinaryReader(File.OpenRead(Environment.GetEnvironmentVariable("STOCK_NETWORK_RECORD") ?? Path.Combine(game,@"Battlerite\NetworkStructure.bin")))){
 r.ReadInt32();int count=r.ReadInt32();
 for(int i=0;i<count;i++){int bits=r.ReadInt32();var data=r.ReadBytes((bits+7)/8);int id=BitConverter.ToInt32(data,0);if(!targets.Contains(id))continue;
 var buffer=Activator.CreateInstance(b,All,null,new object[]{data,bits,0},null);
 var builder=get.Invoke(null,new object[]{buffer});
 var row=builder.GetType().GetMethod("#cob",All).Invoke(builder,new object[]{false});
 Console.WriteLine("ID "+id+" ungrouped "+Field(row,"System.UInt16","#a"));
 foreach(var g in (Array)Field(row,"#vNb.#SOb[]","#a")) Console.WriteLine(" GROUP "+Field(g,"System.UInt16","#a")+" "+Field(g,"System.UInt16","#b"));
 int slot=0;
 foreach(var s in (Array)Field(row,"#vNb.#TOb[]","#a")){
 int key=(int)Field(s,"System.Int32","#a");string name;names.TryGetValue(key,out name);
 var v=Field(s,"Gameplay.GameValue","#a");
 Console.WriteLine(" SLOT {0,2} {1,12} {2,-18} sync={3} type={4} min={5} max={6} prec={7} def={8} elem={9}",slot++,key,name,Field(s,"Gameplay.DataIO.SyncType","#a"),v.GetType().GetField("Type").GetValue(v),Field(s,"Gameplay.GameValue","#b"),Field(s,"Gameplay.GameValue","#c"),Field(s,"System.Int32","#b"),v,Field(s,"Gameplay.GameValueType","#a"));
 }
 }
 }
 }
}
