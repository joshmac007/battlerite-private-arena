using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class ObserveRoster
{
    static void Main(string[] args)
    {
        using (var resolver = new DefaultAssemblyResolver())
        {
            resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
            using (var game = ModuleDefinition.ReadModule(args[0], new ReaderParameters {AssemblyResolver=resolver}))
            using (var observer = ModuleDefinition.ReadModule(args[1]))
            {
                var factory = game.Types.Single(t => t.Name == "GameplayDataGlue").Methods.Single(m => m.Name == "Instantiate");
                var ret = factory.Body.Instructions.Single(i => i.OpCode == OpCodes.Ret);
                var check = observer.Types.Single(t => t.Name == "RosterCheck").Methods.Single(m => m.Name == "Inspect");
                var il = factory.Body.GetILProcessor();
                il.InsertBefore(ret, il.Create(OpCodes.Dup));
                il.InsertBefore(ret, il.Create(OpCodes.Call, game.ImportReference(check)));
                var home = game.Types.Single(t => t.Name == "HomeViewBinding").Methods.Single(m => m.Name == "GetData");
                var preview = observer.Types.Single(t => t.Name == "VesperCollection").Methods.Single(m => m.Name == "Register");
                var homeIl = home.Body.GetILProcessor();
                homeIl.InsertBefore(home.Body.Instructions[0], homeIl.Create(OpCodes.Call, game.ImportReference(preview)));
                var grid = game.Types.Single(t => t.Name == "ChampionsCollectionViewBinding").Methods.Single(m => m.Name == "GetData");
                var gridObserver = observer.Types.Single(t => t.Name == "VesperCollection").Methods.Single(m => m.Name == "GridRendered");
                var gridIl = grid.Body.GetILProcessor();
                foreach (var end in grid.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray())
                {
                    gridIl.InsertBefore(end, gridIl.Create(OpCodes.Dup));
                    gridIl.InsertBefore(end, gridIl.Create(OpCodes.Ldarg_0));
                    gridIl.InsertBefore(end, gridIl.Create(OpCodes.Call, game.ImportReference(gridObserver)));
                }
                foreach (var name in new[] {"ChampionTabsAbilitiesViewBinding", "ChampionTabsLoadoutsViewBinding"})
                {
                    var binding = game.Types.Single(t => t.Name == name);
                    var getData = binding.Methods.Single(m => m.Name == "GetData");
                    var hook = observer.Types.Single(t => t.Name == "VesperCollection").Methods.Single(m => m.Name == "Observe" && m.Parameters[0].ParameterType.FullName == binding.FullName);
                    var entry = getData.Body.Instructions[0];
                    var code = getData.Body.GetILProcessor();
                    code.InsertBefore(entry, code.Create(OpCodes.Ldarg_0));
                    code.InsertBefore(entry, code.Create(OpCodes.Call, game.ImportReference(hook)));
                }
                game.Write(args[2]);
            }
        }
    }
}
