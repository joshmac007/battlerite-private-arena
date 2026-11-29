using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class ObserveTraining
{
    static void ConfigurePortraits(ModuleDefinition game,ModuleDefinition observer)
    {
        // Adjust the overhead bar's world anchor before the native visibility,
        // height, screen projection and edge limiting are applied.
        var overhead=game.GetType("BloodGUI.UI_CharacterHUDs").Methods.Single(m=>m.Name=="SetGUIState");
        var hudState=game.GetType("BloodGUI.PlayerHUDState");
        var anchor=observer.Types.Single(t=>t.Name=="VesperPresentation").Methods.Single(m=>m.Name=="IllaoiHudAnchor");
        var overheadIl=overhead.Body.GetILProcessor();
        foreach(string coordinate in new[]{"Position","WorldPosition"}) {
            var load=overhead.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldfld &&
                (FieldReference)i.Operand==hudState.Fields.Single(f=>f.Name==coordinate));
            var row=load.Previous.Operand as VariableDefinition;
            if(row==null || row.VariableType.FullName!=hudState.FullName)
                throw new InvalidDataException("Unexpected overhead bar coordinate source.");
            var next=load.Next;
            overheadIl.InsertBefore(next,overheadIl.Create(OpCodes.Ldloc,row));
            overheadIl.InsertBefore(next,overheadIl.Create(OpCodes.Ldfld,hudState.Fields.Single(f=>f.Name=="EntityID")));
            overheadIl.InsertBefore(next,overheadIl.Create(OpCodes.Call,game.ImportReference(anchor)));
        }
        var portrait=observer.Types.Single(t=>t.Name=="VesperPortrait");
        var catalog=game.GetType("StunGUI.BindingHelper").Methods.Single(m=>m.Name=="GetChampionIcon");
        var il=catalog.Body.GetILProcessor();
        var entry=catalog.Body.Instructions[0];
        var fallback=il.Create(OpCodes.Pop);
        il.InsertBefore(entry,il.Create(OpCodes.Ldarg_2));
        il.InsertBefore(entry,il.Create(OpCodes.Call,game.ImportReference(portrait.Methods.Single(m=>m.Name=="Catalog"))));
        il.InsertBefore(entry,il.Create(OpCodes.Dup));
        il.InsertBefore(entry,il.Create(OpCodes.Brfalse,fallback));
        il.InsertBefore(entry,il.Create(OpCodes.Ret));
        il.InsertBefore(entry,fallback);

        var ability=game.GetType("StunGUI.ChampionTabsAbilitiesViewBinding").Methods.Single(m=>m.Name=="GetAbilityData");
        il=ability.Body.GetILProcessor();
        var assign=ability.Body.Instructions.Single(i=>i.OpCode==OpCodes.Stfld && ((FieldReference)i.Operand).Name=="AbilityIcon");
        il.InsertBefore(assign,il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(assign,il.Create(OpCodes.Call,game.ImportReference(portrait.Methods.Single(m=>m.Name=="Ability"))));

        var hud=game.GetType("BloodGUI_Binding.HUD.UI_PlayersInfoBinding").Methods.Single(m=>m.Name=="GetPlayersInfo");
        il=hud.Body.GetILProcessor();
        var ins=hud.Body.Instructions;
        var assignIcon=ins.Single(i=>i.OpCode==OpCodes.Stfld && ((FieldReference)i.Operand).Name=="CharacterIcon");
        var localLoad=ins.Single(i=>i.OpCode==OpCodes.Stfld && ((FieldReference)i.Operand).Name=="LocalPlayer").Previous;
        var idRead=ins.First(i=>i.OpCode==OpCodes.Ldstr && (string)i.Operand=="ID").Next.Next.Next;
        var rowType=ins.First(i=>i.OpCode==OpCodes.Ldstr && (string)i.Operand=="Type").Next.Next.Next;
        if(idRead.OpCode!=OpCodes.Stloc_S || rowType.OpCode!=OpCodes.Pop || localLoad.OpCode!=OpCodes.Ldloc_S)
            throw new InvalidDataException("Unexpected live player portrait binding.");
        var typeVar=new VariableDefinition(((MethodReference)rowType.Previous.Operand).ReturnType);
        hud.Body.Variables.Add(typeVar);
        rowType.OpCode=OpCodes.Stloc;rowType.Operand=typeVar;
        // Wrap the living player's CharacterIcon lookup. The separate DeadPlayerPortrait branch jumps past it.
        var key=ins.Last(i=>i.Offset<assignIcon.Offset && i.OpCode==OpCodes.Ldstr && (string)i.Operand=="CharacterIcon");
        var after=ins.First(i=>i.Offset>key.Offset && i.OpCode==OpCodes.Call && ((MethodReference)i.Operand).Name=="GetSprite").Next;
        il.InsertBefore(after,il.Create(OpCodes.Ldloc,(VariableDefinition)idRead.Operand));
        il.InsertBefore(after,il.Create(OpCodes.Ldloc,typeVar));
        il.InsertBefore(after,il.Create(OpCodes.Ldloc,(VariableDefinition)localLoad.Operand));
        il.InsertBefore(after,il.Create(OpCodes.Call,game.ImportReference(portrait.Methods.Single(m=>m.Name=="Hud"))));
        var playerRow=game.GetType("BloodGUI.UI_PlayerInfo").Methods.Single(m=>m.Name=="UpdateData");
        il=playerRow.Body.GetILProcessor();entry=playerRow.Body.Instructions[0];
        il.InsertBefore(entry,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(entry,il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(entry,il.Create(OpCodes.Ldarga,playerRow.Parameters[1]));
        il.InsertBefore(entry,il.Create(OpCodes.Ldarg_3));
        il.InsertBefore(entry,il.Create(OpCodes.Ldarg,playerRow.Parameters[3]));
        il.InsertBefore(entry,il.Create(OpCodes.Ldarg,playerRow.Parameters[4]));
        il.InsertBefore(entry,il.Create(OpCodes.Call,game.ImportReference(portrait.Methods.Single(m=>m.Name=="ObservePlayerRow"))));
    }
    static void Main(string[] args)
    {
        using (var resolver = new DefaultAssemblyResolver())
        {
            resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
            using (var game = ModuleDefinition.ReadModule(args[0], new ReaderParameters {AssemblyResolver=resolver}))
            using (var observer = ModuleDefinition.ReadModule(args[1]))
            {
                var factory=game.Types.Single(t=>t.Name=="GameplayDataGlue").Methods.Single(m=>m.Name=="Instantiate");
                var returnData=factory.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
                var roster=observer.Types.Single(t=>t.Name=="RosterCheck").Methods.Single(m=>m.Name=="Inspect");
                var registry=factory.Body.GetILProcessor();
                registry.InsertBefore(returnData,registry.Create(OpCodes.Dup));
                registry.InsertBefore(returnData,registry.Create(OpCodes.Call,game.ImportReference(roster)));
                var method = game.Types.Single(t => t.FullName == "Gameplay.GameClient").Methods.Single(m => m.Name == "#TRb");
                if (method.Parameters[1].ParameterType.Name != "GameObjectTypeId") throw new InvalidDataException("Unexpected retail build.");
                var inspect = observer.Types.Single(t => t.Name == "TrainingTrace").Methods.Single(m => m.Name == "Observe");
                var il = method.Body.GetILProcessor();
                var first = method.Body.Instructions[0];
                il.InsertBefore(first, il.Create(OpCodes.Ldarg_2));
                il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
                il.InsertBefore(first, il.Create(OpCodes.Ldarg_1));
                il.InsertBefore(first, il.Create(OpCodes.Call, game.ImportReference(inspect)));
                var frames = method.DeclaringType.Methods.Single(m => m.Name == "#qGb");
                var observeFrame = observer.Types.Single(t => t.Name == "TrainingWireProfile").Methods.Single(m => m.Name == "Frame");
                var frameIl = frames.Body.GetILProcessor();
                var entry = frames.Body.Instructions[0];
                frameIl.InsertBefore(entry, frameIl.Create(OpCodes.Ldarg_0));
                frameIl.InsertBefore(entry, frameIl.Create(OpCodes.Ldarg_1));
                frameIl.InsertBefore(entry, frameIl.Create(OpCodes.Call, game.ImportReference(observeFrame)));
                var input = method.DeclaringType.Methods.Single(m => m.Name == "SetInput");
                var inject = observeFrame.DeclaringType.Methods.Single(m => m.Name == "SimulatedInput");
                var inputIl = input.Body.GetILProcessor();
                var inputEntry = input.Body.Instructions[0];
                inputIl.InsertBefore(inputEntry, inputIl.Create(OpCodes.Ldarga, input.Parameters[0]));
                inputIl.InsertBefore(inputEntry, inputIl.Create(OpCodes.Call, game.ImportReference(inject)));
                var tickField=input.DeclaringType.Fields.Single(f=>f.Name=="#g" && f.FieldType.FullName=="System.Int32");
                var captureAt=input.Body.Instructions.Single(i=>i.OpCode==OpCodes.Call && ((MethodReference)i.Operand).Name=="#TTb").Next;
                if(input.Body.Variables[2].VariableType.FullName!="Gameplay.GameObjects.GameObjectId")
                    throw new InvalidDataException("Missing verified input owner.");
                inputIl.InsertBefore(captureAt,inputIl.Create(OpCodes.Ldarg_0));
                inputIl.InsertBefore(captureAt,inputIl.Create(OpCodes.Ldloc_2));
                inputIl.InsertBefore(captureAt,inputIl.Create(OpCodes.Ldarg_0));
                inputIl.InsertBefore(captureAt,inputIl.Create(OpCodes.Ldfld,tickField));
                inputIl.InsertBefore(captureAt,inputIl.Create(OpCodes.Ldarga,input.Parameters[0]));
                inputIl.InsertBefore(captureAt,inputIl.Create(OpCodes.Call,game.ImportReference(observeFrame.DeclaringType.Methods.Single(m=>m.Name=="CaptureInput"))));
                var writer=input.DeclaringType.Methods.Single(m=>m.Name=="#zSb" && m.Parameters.Count==1);
                var bytesWriter=((ByReferenceType)writer.Parameters[0].ParameterType).ElementType.Resolve().Methods.Single(m=>
                    m.Name=="Write" && m.Parameters.Count==1 && m.Parameters[0].ParameterType.FullName=="System.Byte[]");
                var body=writer.Body.GetILProcessor();
                // All native exits branch to this ret. Replace the instruction at
                // that address so branches into the epilogue include the trailer.
                var end=writer.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
                end.OpCode=OpCodes.Ldarg_1;
                body.Append(body.Create(OpCodes.Ldarg_0));
                body.Append(body.Create(OpCodes.Ldarg_0));
                body.Append(body.Create(OpCodes.Ldfld,tickField));
                body.Append(body.Create(OpCodes.Call,game.ImportReference(observeFrame.DeclaringType.Methods.Single(m=>m.Name=="PrivateInputTrailer"))));
                body.Append(body.Create(OpCodes.Call,game.ImportReference(bytesWriter)));
                body.Append(body.Create(OpCodes.Ret));
                var compareType = game.Types.Single(t=>t.FullName=="Gameplay.NetworkStructureData")
                    .NestedTypes.Single(t=>t.Name=="Builder").NestedTypes.Single(t=>t.Name=="<>c");
                var compare = compareType.Methods.Single(m=>m.Name=="#pOb");
                var oldCompare = compare.Body.Instructions.Single(i=>i.OpCode==OpCodes.Call && ((MethodReference)i.Operand).Name=="CompareTo");
                var idAddress = compare.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldflda);
                idAddress.OpCode=OpCodes.Ldfld;
                oldCompare.Operand=game.ImportReference(observeFrame.DeclaringType.Methods.Single(m=>m.Name=="CompareGameTypes"));
                var visual=observer.Types.Single(t=>t.Name=="VesperPresentation");
                var models=game.Types.Single(t=>t.FullName=="UnityMain.ModelSystem").Methods.Single(m=>m.Name=="SetModels");
                var modelIl=models.Body.GetILProcessor();
                var modelEntry=models.Body.Instructions[0];
                modelIl.InsertBefore(modelEntry,modelIl.Create(OpCodes.Ldarg_0));
                modelIl.InsertBefore(modelEntry,modelIl.Create(OpCodes.Call,game.ImportReference(visual.Methods.Single(m=>m.Name=="ObservedModels"))));
                var packets=method.DeclaringType.Methods.Single(m=>m.Name=="#pGb");
                var packetIl=packets.Body.GetILProcessor();
                var packetEntry=packets.Body.Instructions[0];
                packetIl.InsertBefore(packetEntry,packetIl.Create(OpCodes.Ldarg_1));
                packetIl.InsertBefore(packetEntry,packetIl.Create(OpCodes.Call,game.ImportReference(visual.Methods.Single(m=>m.Name=="Receive"))));
                ConfigurePortraits(game,observer);
                game.Write(args[2]);
            }
        }
    }
}
