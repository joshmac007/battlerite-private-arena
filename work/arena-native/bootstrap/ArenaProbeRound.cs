using System;
using System.Linq;
internal sealed class ArenaProbeRound : IArenaRoundWorld {
    public readonly int[] Teams;
    public readonly bool[] Alive;
    public ArenaProbeRound(int[] teams){Teams=teams;Alive=new bool[teams.Length];}
    public void ResetRound(int round){for(int i=0;i<Alive.Length;i++)Alive[i]=true;}
    public bool IsAlive(int seat){return Alive[seat];}
    public float DistanceSquaredFromVortexCenter(int seat){return 0;}
    public void ApplyVortexDamage(int seat,int amount){}
    public void TestWipe(){for(int i=0;i<Teams.Length;i++)if(Teams[i]==2)Alive[i]=false;}
}
internal static partial class NativeTrainingFrames {
    internal static byte[] PhaseFrame(int tick,int millis,ArenaHudFrame hud){
        var world=new Bits();world.Write(1,1);world.Write(tick,17);world.Write(millis,22);world.Write(hud.Destroyed.Count,6);
        foreach(var d in hud.Destroyed){world.Write(d.Index,10);world.Write(d.Generation,8);world.Write(0,1);}
        world.Write(hud.Entries.Count,10);
        foreach(var e in hud.Entries){world.Write(e.Bits,14);world.Append(e.Data);}
        var packet=new Bits();packet.Write(65,8);packet.Write(world.Length,16);packet.Append(world.Bytes());return packet.Bytes();
    }
}
