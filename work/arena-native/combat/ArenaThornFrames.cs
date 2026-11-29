using System;
using System.Collections.Generic;
using Gameplay.GameObjects;

internal static partial class NativeTrainingFrames
{
    internal const int ThornVolleyAbility=503632860,ThornProjectile=1613158271,ThornChannel=111315539,ThornBarbs=322727625;
    internal const int BarrageAbility=491882699,BarrageProjectile=1731431753,BarrageChannel=1722273303;
    internal sealed class ArenaThornStatus : ArenaSwing
    {
        public bool Debuff;
        public int SourceAbility;
        public bool Barrage;
        public GameObjectId Target;
        public double ServerSeconds,Duration;
    }
    static void ArenaWriteThornStatus(Bits world,NativeArenaSchemas rows,Dictionary<int,int> wire,ArenaThornStatus status)
    {
        int type=status.Debuff?ThornBarbs:status.Barrage?BarrageChannel:ThornChannel;
        var row=rows[type];var entry=new Bits();
        entry.Write(1,1);EntityId(entry,(int)status.Object.Index,(int)status.Object.Generation);entry.Write(wire[type],14);
        var fields=new Dictionary<int,Action<Bits>>{
            {row.Slot("Duration"),b=>b.Write((int)Math.Round(status.Duration*100),18)},
            {row.Slot("Team"),b=>b.Write(status.Team,7)},
            {row.Slot("ServerCreateTime"),b=>b.Write((int)Math.Round(status.ServerSeconds*100),19)},
            {row.Slot("Target"),b=>EntityId(b,(int)status.Target.Index,(int)status.Target.Generation)},
            {row.Slot("Owner"),b=>EntityId(b,(int)status.Owner.Index,(int)status.Owner.Generation)},
            {row.Slot("AbilityType"),b=>b.Write(wire[status.SourceAbility!=0?status.SourceAbility:status.Barrage?BarrageAbility:ThornVolleyAbility],14)}
        };
        StateTable(entry,row.Ends,row.Skip,fields);AddEntry(world,entry);
    }
    internal static readonly int[] ThornEffects={1385003140,787831847,899973599};
    internal static readonly int[] ThornAbilities={924650616,2085496928,1861865761};
    internal sealed class ArenaMeleeSwing : ArenaSwing
    {
        public int Type,Ability;
        public bool IncludeEmptyTargets;
        public double ServerSeconds;
        public GameObjectId? GrippedTarget;
    }
    static void ArenaWriteMeleeSwing(Bits world,NativeArenaSchemas rows,Dictionary<int,int> wire,ArenaMeleeSwing swing)
    {
        var entry=new Bits();
        int type=swing.Type;
        var row=rows[type];
        entry.Write(1,1);
        EntityId(entry,(int)swing.Object.Index,(int)swing.Object.Generation);
        entry.Write(wire[type],14);
        var fields=new Dictionary<int,Action<Bits>>{
            {row.Slot("Team"),b=>b.Write(swing.Team,7)},
            {row.Slot("ServerCreateTime"),b=>b.Write((int)Math.Round(swing.ServerSeconds*100),19)},
            {row.Slot("AbilityType"),b=>b.Write(wire[swing.Ability],14)},
            {row.Slot("Owner"),b=>EntityId(b,(int)swing.Owner.Index,(int)swing.Owner.Generation)}
        };
        if(swing.IncludeEmptyTargets || swing.Targets.Length>0)fields.Add(row.Slot("TargetsHit"),b=>{
            if(swing.Targets.Length>6)throw new ArgumentOutOfRangeException("Targets");
            b.Write(swing.Targets.Length*2,8);
            foreach(var target in swing.Targets)EntityId(b,(int)target.Index,(int)target.Generation);
        });
        if(swing.GrippedTarget.HasValue)fields.Add(row.Slot("GrippedTarget"),b=>{
            var target=swing.GrippedTarget.Value;EntityId(b,(int)target.Index,(int)target.Generation);
        });
        StateTable(entry,row.Ends,row.Skip,fields);
        AddEntry(world,entry);
    }
}
