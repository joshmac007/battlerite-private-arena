// RetailServerPatch.exe <game root> <out dir>
// Writes a PRIVATE copy of MergedUnity.dll (never the install) where Gameplay.GameClient.IsServer (#hTb, retail body "ldc.i4.0; ret")
// returns a new public static field Gameplay.GameClient.RetailServerIsServer (default false). A host flips it to run the
// IsServer-gated branches of the shared gameplay code (#f.#mY ability state machine, #f.#fe input commands, #vNb.#E7b movement,
// #vNb.#S0b/#U0b timers) in a headless GameClient. Second change: GameClient.#CUb (id allocator) stops refusing network spawns while the
// toggle is on, so the server release (#mY.#aY) can spawn its CastObject. Nothing else changes; patched/PATCH.txt lists both SHA-256.
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;

class PatchServer
{
    static string Sha(string f) { using (var s = SHA256.Create()) using (var fs = File.OpenRead(f)) return BitConverter.ToString(s.ComputeHash(fs)).Replace("-", "").ToLowerInvariant(); }
    static int Main(string[] a)
    {
        string managed = Path.Combine(a[0], "Battlerite_Data", "Managed"), src = Path.Combine(managed, "MergedUnity.dll");
        string outDir = Directory.CreateDirectory(a[1]).FullName, dst = Path.Combine(outDir, "MergedUnity.dll");
        if (Path.GetFullPath(dst).StartsWith(Path.GetFullPath(managed), StringComparison.OrdinalIgnoreCase)) { Console.Error.WriteLine("refusing to write into the game install"); return 2; }
        var res = new DefaultAssemblyResolver(); res.AddSearchDirectory(managed);
        var asm = AssemblyDefinition.ReadAssembly(src, new ReaderParameters { AssemblyResolver = res, ReadingMode = ReadingMode.Immediate });
        var mod = asm.MainModule;
        var gc = mod.GetType("Gameplay.GameClient");
        var get = gc.Methods.Single(m => m.Name == "#hTb" && m.Parameters.Count == 0 && m.ReturnType.FullName == "System.Boolean");
        string before = string.Join(" ; ", get.Body.Instructions.Select(i => i.ToString()));
        if (before != "IL_0000: ldc.i4.0 ; IL_0001: ret") { Console.Error.WriteLine("unexpected GameClient.IsServer body: " + before); return 3; }
        var field = new FieldDefinition("RetailServerIsServer", FieldAttributes.Public | FieldAttributes.Static, mod.TypeSystem.Boolean);
        gc.Fields.Add(field);
        get.Body.Instructions.Clear();
        var il = get.Body.GetILProcessor();
        il.Emit(OpCodes.Ldsfld, field);
        il.Emit(OpCodes.Ret);
        // GameClient.#CUb(bool network, out GameObjectId) is the client's id allocator: "if (network) { Log.Error('Tried to create a network
        // game object on the client!'); return false; }". The server core allocated network ids itself. With the toggle on, skip the refusal
        // and allocate from the same local id pool (prepend: ldsfld RetailServerIsServer; brtrue <local path>).
        var cub = gc.Methods.Single(m => m.Name == "#CUb" && m.Parameters.Count == 2 && m.Parameters[0].ParameterType.FullName == "System.Boolean");
        var first = cub.Body.Instructions[0]; var br = cub.Body.Instructions[1];
        if (first.OpCode != OpCodes.Ldarg_1 || (br.OpCode != OpCodes.Brfalse_S && br.OpCode != OpCodes.Brfalse)) { Console.Error.WriteLine("unexpected GameClient.#CUb head: " + first + " ; " + br); return 4; }
        var localPath = (Instruction)br.Operand;
        var cil = cub.Body.GetILProcessor();
        cil.InsertBefore(first, cil.Create(OpCodes.Ldsfld, field));
        cil.InsertBefore(first, cil.Create(OpCodes.Brtrue, localPath));
        asm.Write(dst);
        File.WriteAllText(Path.Combine(outDir, "PATCH.txt"),
            "Private copy of MergedUnity.dll for the RetailServer probe. Do not copy into the game install.\r\n" +
            "source  " + src + "  sha256 " + Sha(src) + "\r\n" +
            "patched " + dst + "  sha256 " + Sha(dst) + "\r\n" +
            "change  Gameplay.GameClient::#hTb (IsServer getter): '" + before + "' -> 'ldsfld bool Gameplay.GameClient::RetailServerIsServer ; ret'\r\n" +
            "change  Gameplay.GameClient::#CUb (id allocator): prepended 'ldsfld RetailServerIsServer ; brtrue <local id path>' so network spawns get an id when the toggle is on\r\n" +
            "added   public static bool Gameplay.GameClient::RetailServerIsServer (default false)\r\n");
        Console.WriteLine("patched " + dst);
        return 0;
    }
}
