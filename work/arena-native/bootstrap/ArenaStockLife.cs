using System;
using System.Collections.Generic;
using Gameplay.GameObjects;
using MathCore;

internal static partial class NativeTrainingFrames {
    // Optional snapshot fields for a terminal hit. One immutable value can be shared by
    // every recipient. A newly spawned, living stock champion already has these defaults.
    internal sealed class ArenaDeathState {
        internal readonly bool Dead;
        internal readonly float Seconds,Force;
        internal readonly Vector2 Origin;
        internal readonly GameObjectId Killer;
        internal readonly int OriginWire;
        internal static readonly ArenaDeathState Living=new ArenaDeathState(false,0,0,new Vector2(),new GameObjectId(),0);
        ArenaDeathState(bool dead,float seconds,float force,Vector2 origin,GameObjectId killer,int originWire) {
            Dead=dead;Seconds=seconds;Force=force;Origin=origin;Killer=killer;OriginWire=originWire;
        }
        internal static ArenaDeathState Killed(float serverSeconds,Vector2 damageOrigin,GameObjectId killer,int damageTypeWire,float force) {
            if(float.IsNaN(serverSeconds)||float.IsInfinity(serverSeconds)||serverSeconds<0 ||
               float.IsNaN(force)||float.IsInfinity(force)||force<0||force>1 ||
               float.IsNaN(damageOrigin.X)||float.IsNaN(damageOrigin.Y)||Math.Abs(damageOrigin.X)>1000||Math.Abs(damageOrigin.Y)>1000 ||
               damageTypeWire<0||damageTypeWire>16383)throw new ArgumentOutOfRangeException("Invalid retail death state.");
            return new ArenaDeathState(true,serverSeconds,force,damageOrigin,killer,damageTypeWire);
        }
    }
    static void ArenaWriteDeathFields(Dictionary<int,Action<Bits>> fields,NativeArenaSchemas.Row row,ArenaDeathState life) {
        if(life==null)return;
        fields.Add(row.Slot("IsDead"),b=>b.Write(life.Dead?1:0,1));
        fields.Add(row.Slot("TimeOfDeath"),b=>b.AlignedFloat(life.Seconds));
        fields.Add(row.Slot("DeathForceStrength"),b=>b.Write((int)Math.Round(life.Force*100),7));
        fields.Add(row.Slot("DeathOriginPosition"),b=>{
            b.Write((int)Math.Round((life.Origin.X+1000)*10),15);
            b.Write((int)Math.Round((life.Origin.Y+1000)*10),15);
        });
        fields.Add(row.Slot("DeathOwner"),b=>EntityId(b,(int)life.Killer.Index,(int)life.Killer.Generation));
        fields.Add(row.Slot("DeathOriginType"),b=>b.Write(life.OriginWire,14));
    }
}
