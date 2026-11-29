using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class AddReplayOption
{
    static void Main(string[] args)
    {
        using (var resolver = new DefaultAssemblyResolver())
        {
            resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
            using (var module = ModuleDefinition.ReadModule(args[0], new ReaderParameters { AssemblyResolver = resolver }))
            using (var helper = ModuleDefinition.ReadModule(args[1]))
            {
                var hooks = helper.Types.Single(t => t.Name == "LocalReplay");
                AddObserver(module, hooks, "HomeViewBinding", "Register");
                AddObserver(module, hooks, "SelectReplayPopupViewBinding", "ObservePicker");
                module.Write(args[2]);
            }
        }
    }

    static void AddObserver(ModuleDefinition module, TypeDefinition hooks, string binding, string observer)
    {
        var get = module.Types.Single(t => t.Name == binding).Methods.Single(m => m.Name == "GetData");
        var hook = module.ImportReference(hooks.Methods.Single(m => m.Name == observer));
        var il = get.Body.GetILProcessor();
        var start = get.Body.Instructions[0];
        il.InsertBefore(start, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(start, il.Create(OpCodes.Call, hook));
    }
}
