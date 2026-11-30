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
            // Client cast path probes (live drills): every result of the client's cast check #f.#mY::#WX (with the ability row
            // it checked), and entry of the local-player cast intake #f.#JY::#AY / queue step #f.#JY::#DY.
            var wp=observer.GetType("TrainingWireProfile");
            var mY=source.GetType("#f.#mY");var JY=source.GetType("#f.#JY");
            if(mY!=null && JY!=null && wp.Methods.Any(m=>m.Name=="ObserveWX"))
            {
                var wx=mY.Methods.Single(m=>m.Name=="#WX" && m.Parameters.Count==4);
                var cm=wx.Parameters[2].ParameterType;
                var hookWX=source.ImportReference(wp.Methods.Single(m=>m.Name=="ObserveWX"));
                var il=wx.Body.GetILProcessor();
                foreach(var ret in wx.Body.Instructions.Where(x=>x.OpCode==OpCodes.Ret).ToArray())
                {
                    ret.OpCode=OpCodes.Ldarg_2;ret.Operand=null;
                    var box=il.Create(OpCodes.Box,cm);var call=il.Create(OpCodes.Call,hookWX);
                    il.InsertAfter(ret,box);il.InsertAfter(box,call);il.InsertAfter(call,il.Create(OpCodes.Ret));
                }
                // #JY.Update(GameClient, ref #Edc, float) entry: does the AbilityStateSystem update run at all, and its guards
                if(wp.Methods.Any(m=>m.Name=="ObserveJY"))
                {
                    var up=JY.Methods.Single(x=>x.Name=="Update" && x.Parameters.Count==3);
                    var edcU=((ByReferenceType)up.Parameters[1].ParameterType).ElementType;
                    var hookU=source.ImportReference(wp.Methods.Single(x=>x.Name=="ObserveJY"));
                    var pu=up.Body.GetILProcessor();var firstU=up.Body.Instructions[0];
                    pu.InsertBefore(firstU,pu.Create(OpCodes.Ldarg_0));
                    pu.InsertBefore(firstU,pu.Create(OpCodes.Ldarg_1));
                    pu.InsertBefore(firstU,pu.Create(OpCodes.Ldobj,edcU));
                    pu.InsertBefore(firstU,pu.Create(OpCodes.Box,edcU));
                    pu.InsertBefore(firstU,pu.Create(OpCodes.Call,hookU));
                    var hookX=source.ImportReference(wp.Methods.Single(x=>x.Name=="ObserveJYExit"));
                    foreach(var ret in up.Body.Instructions.Where(x=>x.OpCode==OpCodes.Ret).ToArray())
                    {
                        // ret -> ldarg.1; ldobj; box; call exit; ret (branches into the ret still land on the probe)
                        ret.OpCode=OpCodes.Ldarg_1;ret.Operand=null;
                        var lo=pu.Create(OpCodes.Ldobj,edcU);var bx=pu.Create(OpCodes.Box,edcU);var cl=pu.Create(OpCodes.Call,hookX);
                        pu.InsertAfter(ret,lo);pu.InsertAfter(lo,bx);pu.InsertAfter(bx,cl);pu.InsertAfter(cl,pu.Create(OpCodes.Ret));
                    }
                }
                foreach(var name in new[]{"#AY","#DY"})
                {
                    var m=JY.Methods.Single(x=>x.Name==name);
                    var edc=((ByReferenceType)m.Parameters[1].ParameterType).ElementType;
                    var hook=source.ImportReference(wp.Methods.Single(x=>x.Name==(name=="#AY"?"ObserveAY":"ObserveDY")));
                    var p=m.Body.GetILProcessor();var first=m.Body.Instructions[0];
                    p.InsertBefore(first,p.Create(OpCodes.Ldarg_0));
                    p.InsertBefore(first,p.Create(OpCodes.Ldarg_1));
                    p.InsertBefore(first,p.Create(OpCodes.Ldobj,edc));
                    p.InsertBefore(first,p.Create(OpCodes.Box,edc));
                    p.InsertBefore(first,p.Create(OpCodes.Call,hook));
                }
            }
            source.Write(args[2]);
        }
    }
}
