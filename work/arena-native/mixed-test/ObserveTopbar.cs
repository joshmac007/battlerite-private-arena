using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class ObserveTopbar
{
    static void Main(string[] args)
    {
        var resolver=new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(System.IO.Path.GetDirectoryName(args[0]));
        resolver.AddSearchDirectory(System.IO.Path.GetDirectoryName(args[1]));
        using(var source=ModuleDefinition.ReadModule(args[0],new ReaderParameters{AssemblyResolver=resolver}))
        using(var observer=ModuleDefinition.ReadModule(args[1]))
        {
            foreach(var definition in new []{
                new[]{"UI_TopBarBinding","GetRoundTimerData","ObserveMixedTopbar"},
                new[]{"UI_AbilityBarBinding","GetAbilityBarData","ObserveStockAbilityBar"}})
            {
                var getter=source.GetType("BloodGUI_Binding.HUD."+definition[0]).Methods.Single(m=>m.Name==definition[1]);
                var hook=observer.GetType("TrainingWireProfile").Methods.Single(m=>m.Name==definition[2]);
                var il=getter.Body.GetILProcessor();
                foreach(var ret in getter.Body.Instructions.Where(x=>x.OpCode==OpCodes.Ret).ToArray())
                {
                    // Preserve both the original return value and all incoming branches.
                    ret.OpCode=OpCodes.Dup;
                    var binding=il.Create(OpCodes.Ldarg_0);
                    var call=il.Create(OpCodes.Call,source.ImportReference(hook));
                    il.InsertAfter(ret,binding);il.InsertAfter(binding,call);il.InsertAfter(call,il.Create(OpCodes.Ret));
                }
            }
            source.Write(args[2]);
        }
    }
}
