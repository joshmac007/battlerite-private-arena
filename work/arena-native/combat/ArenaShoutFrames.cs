using System;
using System.Collections.Generic;
using MathCore;

internal static partial class NativeTrainingFrames
{
    internal sealed class ArenaWarShout : ArenaSwing
    {
        public int Type,Ability;
        public Vector2 Position,Heading;
        public double ServerSeconds;
    }
    static void WriteWarShout(Bits world,NativeArenaSchemas schemas,Dictionary<int,int> wire,ArenaWarShout shout)
    {
        var row=schemas[shout.Type];var e=new Bits();
        e.Write(1,1);EntityId(e,(int)shout.Object.Index,(int)shout.Object.Generation);e.Write(wire[shout.Type],14);
        var values=new Dictionary<int,Action<Bits>>{
            {row.Slot("Position"),b=>{b.Write((int)Math.Round((shout.Position.X+300)*100),16);b.Write((int)Math.Round((shout.Position.Y+300)*100),16);}},
            {row.Slot("Direction"),b=>{b.AlignedFloat(shout.Heading.X);b.AlignedFloat(shout.Heading.Y);}},
            {row.Slot("Team"),b=>b.Write(shout.Team,7)},
            {row.Slot("ServerCreateTime"),b=>b.Write((int)Math.Round(shout.ServerSeconds*100),19)},
            {row.Slot("Owner"),b=>EntityId(b,(int)shout.Owner.Index,(int)shout.Owner.Generation)},
            {row.Slot("AbilityType"),b=>b.Write(wire[shout.Ability],14)}};
        StateTable(e,row.Ends,row.Skip,values);AddEntry(world,e);
    }
}
