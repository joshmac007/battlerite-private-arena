using System;
using System.Collections.Generic;

// Gameplay version 410. Encodes an existing Training Dummy's Health state using
// the schema exported by the retail client in TrainingWireProfile.
internal static partial class NativeTrainingFrames
{
    // Wire IDs are one greater than the sorted native type index.
    const int VesperWireType=11826, IllaoiWireType=11843;
    static int ChampionWireType(int actor,bool illaoiMatch) {return illaoiMatch && actor==200 ? IllaoiWireType : VesperWireType;}
    sealed class Bits
    {
        readonly List<byte> bytes = new List<byte>();
        public int Length { get; private set; }
        public void Write(int value, int width)
        {
            if (value < 0 || (value >> width) != 0) throw new ArgumentOutOfRangeException("value");
            for (int i = 0; i < width; i++, Length++) {
                if ((Length & 7) == 0) bytes.Add(0);
                if ((value & (1 << i)) != 0) bytes[Length >> 3] |= (byte)(1 << (Length & 7));
            }
        }
        public byte[] Bytes() { return bytes.ToArray(); }
        public void Append(byte[] data) { foreach(byte b in data) Write(b,8); }
        public void AlignedFloat(float value) {
            Write(0,(8-(Length & 7)) & 7);
            Append(BitConverter.GetBytes(value));
        }
    }

    static void EntityId(Bits data,int id)
    {
        EntityId(data,id,1);
    }
    static void EntityId(Bits data,int id,int generation)
    {
        data.Write(id,10);
        data.Write(generation,8);
    }
    static void StateTable(Bits entry,int[] ends,int[] privateSlots,Dictionary<int,Action<Bits>> values,bool updateComponents=false,bool local=false)
    {
        entry.Write(1,1);
        entry.Write(local?1:0,1);
        int start=0;
        foreach(int end in ends) {
            bool include=start==0;
            if(start!=0) {
                foreach(int field in values.Keys) if(field>=start && field<end) include=true;
                entry.Write(include ? 1 : 0,1);
            }
            if(include) for(int field=start; field<end; field++) {
                if(Array.IndexOf(privateSlots,field)>=0) continue;
                Action<Bits> write;
                bool changed=values.TryGetValue(field,out write);
                entry.Write(changed ? 1 : 0,1);
                if(changed) write(entry);
            }
            start=end;
        }
        entry.Write(updateComponents ? 1 : 0,1);
    }
    static void AddEntry(Bits world,Bits entry)
    {
        world.Write(entry.Length,14);
        world.Append(entry.Bytes());
    }
    public static byte[] PreloadVesper(out int bitCount)
    {
        return PreloadVesper(out bitCount,false);
    }
    public static byte[] PreloadVesper(out int bitCount,bool illaoi)
    {
        return PreloadChampion(illaoi ? IllaoiWireType : VesperWireType,out bitCount);
    }
    internal static byte[] PreloadChampion(int wire,out int bitCount)
    {
        var body=new Bits();
        body.Write(11,8);
        body.Write(wire,14);
        var packet=new Bits();
        packet.Write(3,6);
        packet.Write(body.Length,16);
        packet.Write(0,16);
        packet.Append(body.Bytes());
        bitCount=packet.Length;
        return packet.Bytes();
    }
    static void SpawnChampion(Bits world,int actor,int team,bool owned,MathCore.Vector2 position,bool illaoiMatch)
    {
        var spawn=new Bits();
        spawn.Write(1,1);
        EntityId(spawn,actor);
        spawn.Write(ChampionWireType(actor,illaoiMatch),14);
        var fields=new Dictionary<int,Action<Bits>>{
            {74,b=>b.Write(team,7)},
            {89,b=>b.Write(2900,15)} // 190 HP, relative to -100, in tenths.
        };
        if(owned) fields.Add(79,b=>{b.Write(0,6);b.Write(1,8);});
        StateTable(spawn,new[]{48,51,74,81,83,103},new[]{18,27,35,83,86,91},fields,true);
        ChampionTransform(spawn,position);
        AddEntry(world,spawn);
    }
    static void SetControlledChampion(Bits world,int actor,int team,bool illaoiMatch)
    {
        var user=new Bits();
        user.Write(0,1);user.Write(1,10);
        StateTable(user,new[]{35},new[]{19,27,30},new Dictionary<int,Action<Bits>>{
            {1,b=>b.Write(team,7)},
            {9,b=>EntityId(b,actor)}, {10,b=>EntityId(b,actor)}, {11,b=>EntityId(b,actor)},
            {15,b=>b.Write(ChampionWireType(actor,illaoiMatch),14)}
        });
        AddEntry(world,user);
    }
    static void SpawnDummy(Bits world)
    {
        var dummy=new Bits();
        dummy.Write(1,1);EntityId(dummy,201);dummy.Write(DummyTypeIndex+1,14);
        StateTable(dummy,new[]{14,26,30,34},new int[0],new Dictionary<int,Action<Bits>>{
            {2,b=>b.Write(1600,13)},{7,DummyPosition},{8,DummyPosition}
        },true);
        AddEntry(world,dummy);
    }
    public static int DummyTypeIndex;
    public static byte[] Presentation(VesperCue cue,out int bitCount)
    {
        // 1 message tag, 4 magic, 1 action, 2 entity, 1 generation, 4 tick,
        // 1 marks, 2 lifetime, 2 heading, and 3 reserved bytes.
        var body = new Bits();
        body.Write(VesperCue.Message,8);
        body.Append(BitConverter.GetBytes(VesperCue.Magic));
        body.Write((int)cue.Kind,8);
        body.Write(cue.Actor,16); body.Write(1,8);
        body.Append(BitConverter.GetBytes(cue.Tick));
        body.Write(cue.Marks,8); body.Write(cue.DurationTicks,16);
        body.Write(cue.Heading,16); body.Write(cue.Flags,8); body.Write(0,16);
        body.Append(BitConverter.GetBytes(cue.X));body.Append(BitConverter.GetBytes(cue.Y));
        if(cue.Sequence>0) {
            body.Append(BitConverter.GetBytes(cue.Sequence));
            body.Append(BitConverter.GetBytes(cue.Floor));
        }
        var packet = new Bits();
        packet.Write(3,6); packet.Write(body.Length,16); packet.Write(0,16);
        packet.Append(body.Bytes()); bitCount=packet.Length;
        return packet.Bytes();
    }
    static void ChampionTransform(Bits entry,MathCore.Vector2 pos)
    {
        entry.Write(1,1); // The champion is visible to this player.
        entry.Write(1,1); // Position follows. A zero ends this component before either float is read.
        entry.Append(BitConverter.GetBytes(pos.X));
        entry.Append(BitConverter.GetBytes(pos.Y));
    }
    static void DummyPosition(Bits b)
    {
        WriteDummyPosition(b,NativeVesperCombat.TrainingDummyPosition);
    }
    static void WriteDummyPosition(Bits b,MathCore.Vector2 target)
    {
        b.Write(30000+(int)Math.Round(target.X*100),16);
        b.Write(30000+(int)Math.Round(target.Y*100),16);
    }

    public static bool TryReadTick(byte[] packet, out int tick, out int millis)
    {
        tick = millis = 0;
        if (packet.Length < 8 || packet[0] != 65 || (packet[3] & 1) == 0) return false;
        int count = packet[1] | (packet[2] << 8);
        if (count < 40 || packet.Length != 3 + (count + 7) / 8) return false;
        long head = 0;
        for (int i=0;i<5;i++) head |= (long)packet[3+i] << (8*i);
        tick = (int)((head >> 1) & 131071);
        millis = (int)(head >> 18);
        return true;
    }

    public static byte[] World(int tick, int millis, int entity, int? healthTenths, bool spawnVesper=false,bool position=false,
        NativeVesperPlayers players=null,int recipient=0,NativeVesperSupport support=null,MathCore.Vector2? dummyPosition=null,bool duel=false,bool illaoiMatch=false)
    {
        var world = new Bits();
        world.Write(1,1);
        world.Write(tick,17);
        world.Write(millis,22);
        world.Write(0,6); // No destroyed objects.
        int count=players==null ? 1 : players.Count;
        bool updateDummy=!duel && (healthTenths.HasValue || position);
        world.Write((updateDummy ? 1 : 0) + (spawnVesper ? count+(duel ? 1 : 2) : 0) + (position ? count : 0),10);
        if(spawnVesper) {
            for(int i=0;i<count;i++) SpawnChampion(world,players==null ? 200 : players.ActorForPeer(i),duel ? i+1 : 1,
                i==recipient,players==null ? NativeVesperCombat.TrainingStart : players.OriginForPeer(i),illaoiMatch);
            SetControlledChampion(world,players==null ? 200 : players.ActorForPeer(recipient),duel ? recipient+1 : 1,illaoiMatch);
            if(!duel) SpawnDummy(world);
        }
        if(position) {
          for(int i=0;i<count;i++) {
            var actor=new Bits();
            actor.Write(0,1);actor.Write(players==null ? 200 : players.ActorForPeer(i),10);
            if(players!=null && (i==recipient || support!=null)) {
                // Native local prediction removes commands through this time and replays newer input.
                var fields=new Dictionary<int,Action<Bits>>();
                if(i==recipient) fields.Add(14,b=>b.AlignedFloat(players.CommandTimeForPeer(i)));
                if(support!=null) {
                    fields.Add(89,b=>b.Write((int)Math.Round((support.HealthForPeer(i)+100)*10),15));
                    fields.Add(92,b=>b.Write(support.EnergyForPeer(i),7));
                }
                StateTable(actor,new[]{48,51,74,81,83,103},new[]{18,27,35,83,86,91},fields,true);
            } else {
                actor.Write(0,1);
                actor.Write(1,1);
            }
            ChampionTransform(actor,players==null ? NativeVesperCombat.TrainingStart : players.OriginForPeer(i));
            AddEntry(world,actor);
          }
        }
        if (updateDummy)
        {
            var entry = new Bits();
            entry.Write(0,1); // Update an existing entity by index.
            entry.Write(entity,10);
            var fields=new Dictionary<int,Action<Bits>>();
            if(healthTenths.HasValue) fields.Add(2,b=>b.Write(healthTenths.Value+1000,13));
            if(position) {
                var at=dummyPosition??NativeVesperCombat.TrainingDummyPosition;
                fields.Add(7,b=>WriteDummyPosition(b,at)); fields.Add(8,b=>WriteDummyPosition(b,at));
            }
            StateTable(entry,new[]{14,26,30,34},new int[0],fields,position);
            AddEntry(world,entry);
        }
        var packet = new Bits();
        packet.Write(65,8); // Game message with one length-prefixed update.
        packet.Write(world.Length,16);
        packet.Append(world.Bytes());
        return packet.Bytes();
    }
}
