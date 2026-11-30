// Owner-state dump: what one client holds for its own AbilityStateSystem child (ability rows, groups, slots) and its
// hero's cast fields, per tick, with the envelope clock. Diagnoses client-held presses (client-side cast prediction).
// OwnerStateDump.exe <clientreplay> <client dir (schema)> <from tick> <to tick> [--child 300] [--hero 200] [--every N]
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gameplay;
using Gameplay.GameObjects;

namespace DataHost.Host
{
    static class OwnerStateDump
    {
        static readonly TextWriter Out=new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true};
        static string Arg(string[] a,string k){int i=Array.IndexOf(a,k);return i>=0 && i+1<a.Length?a[i+1]:null;}
        static int Main(string[] args){RetailBoot.Install();return Run(args);}
        static int Run(string[] args)
        {
            try{
                var schema=NetworkSchema.LoadClient(args[1]);
                int from=int.Parse(args[2]),to=int.Parse(args[3]),child=int.Parse(Arg(args,"--child")??"300"),hero=int.Parse(Arg(args,"--hero")??"200"),every=int.Parse(Arg(args,"--every")??"1");
                var rw=new ReplayWorld(args[0],schema);rw.Codec.DecodeComponents=false;
                string last=null;
                bool auto=Arg(args,"--auto")!=null;
                foreach(var t in rw.Ticks()){
                    if(auto && t.Number>=from){
                        foreach(var e in rw.Live){
                            if(!e.Local)continue;
                            if(e.Schema.Name=="AbilityStateSystem")child=e.Index;
                            else if(e.Has("LastClientCastCounter"))hero=e.Index;
                        }
                        Out.WriteLine("auto: hero "+hero+" ("+(rw.Entity(hero)==null?"?":rw.Entity(hero).Schema.Name)+") child "+child);auto=false;
                    }
                    if(t.Number<from)continue;if(t.Number>to)break;
                    var ass=rw.Entity(child);var h=rw.Entity(hero);
                    var sb=new System.Text.StringBuilder();
                    if(h!=null)foreach(var f in new[]{"IsCasting","IsPostCasting","CastingAbilityIsCasting","CastingAbilityIsPostCasting","CastingAbilityIndex","CastingAbilityType","AbilityCastCount","LastClientCastCounter","GlobalCooldownLeft","GlobalCooldown","IsInterrupted","IsMovementImpaired","IsDead","Energy"}){GameValue v;if(h.TryGet(f,out v))sb.Append(f+"="+Show(v,schema)+" ");}
                    if(ass!=null){
                        foreach(var slotName in new[]{"AbilityGroups","Abilities","AbilitySlots"}){
                            var tabs=ass.GetTables(slotName);if(tabs==null)continue;
                            sb.Append("| "+slotName+": ");
                            for(int k=0;k<tabs.Length;k++){
                                var tb=tabs[k];if(tb==null || tb.Schema==null)continue;
                                var parts=new List<string>();
                                for(int i=0;i<tb.Schema.Fields.Length;i++){
                                    var fn=tb.Schema.Fields[i].Label;
                                    if(Arg(args,"--all")==null && fn!="CooldownEndTime" && fn!="Charges" && fn!="SlotId" && fn!="IsDisabled" && fn!="ChargeEndTime" && fn!="GlobalCooldownEndTime")continue;
                                    var v=tb.Values[i];if(v.Equals(tb.Schema.Fields[i].Default))continue;
                                    parts.Add(fn+"="+Show(v,schema));
                                }
                                if(parts.Count>0 || Arg(args,"--all")!=null)sb.Append(k+":"+(slotName=="Abilities"?tb.Schema.Name:"")+"["+string.Join(",",parts)+"] ");
                            }
                        }
                    }
                    string line=sb.ToString();
                    if(line!=last || (t.Number-from)%every==0){Out.WriteLine(t.Number+" ms="+t.Ms+" "+line);last=line;}
                }
            }catch(Exception ex){Out.WriteLine(ex);return 2;}
            return 0;
        }
        static string Show(GameValue v,NetworkSchema s)
        {
            switch(v.Type){
                case GameValueType.Float:return ((float)v).ToString("0.###");
                case GameValueType.GameObjectTypeId:{int id=((GameObjectTypeId)v).Id;return id==0?"0":(s.TypeName(id)??id.ToString());}
                default:return v.ToString();
            }
        }
    }
}
