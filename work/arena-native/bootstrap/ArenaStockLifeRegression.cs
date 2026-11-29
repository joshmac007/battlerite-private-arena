using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;
using StunNetwork;

internal static partial class NativeTrainingFrames {
    internal static void VerifyDeathFields(string registry,string observation) {
        GameValue.InitializeConverters();
        var schemas=NativeArenaSchemas.Load(registry,1422481252,1463164578);
        var reference=File.ReadLines(observation).First(line=>line.StartsWith("5977\t") && line.Contains("\t20\t1\t1463164578\tUPDATE\t") && line.Contains("IsDead=True"));
        var expected=reference.Split('\t')[6].Split('|').Select(p=>p.Split('=')).ToDictionary(p=>p[0],p=>p[1]);
        var roundSpawn=File.ReadLines(observation).First(line=>line.StartsWith("6360\t") && line.Contains("\t18\t2\t1463164578\tSPAWN\t"));
        if(!roundSpawn.Contains("MaxRecoveryHealth=260"))throw new InvalidDataException("Fresh round's native Thorn missing.");
        foreach(int champion in new[]{1463164578,1422481252}) {
            var row=schemas[champion];
            foreach(bool isDead in new[]{true,false}) {
                var life=isDead?ArenaDeathState.Killed(201.8886f,new Vector2(-4.7f,5.4f),new GameObjectId(26,1),3022,.05f):ArenaDeathState.Living;
                var fields=new Dictionary<int,Action<Bits>>();
                ArenaWriteDeathFields(fields,row,life);
                fields.Add(row.Slot("Health"),b=>b.Write(isDead?937:3600,15));
                var data=new Bits();
                data.Write(0,1);data.Write(20,10);StateTable(data,row.Ends,row.Skip,fields);
                var reader=new NetBufferIn(data.Bytes(),data.Length,0);
                if(reader.ReadBoolean()||reader.ReadRangedInteger(0,1023)!=20)throw new InvalidDataException();
                var read=new Dictionary<string,string>();ArenaDeathStudy.Fields(ref reader,row,read);
                if(reader.ReadBoolean()||reader.Position!=reader.LengthBits)throw new InvalidDataException("Life update length mismatch.");
                if(isDead) {
                    foreach(string key in read.Keys) {
                        if(read[key]!=expected[key])throw new InvalidDataException(key+" read "+read[key]+" expected "+expected[key]);
                    }
                } else if(read["IsDead"]!="False" || read["Health"]!="260" || read["TimeOfDeath"]!="0" ||
                    read["DeathForceStrength"]!="0" || read["DeathOwner"]!="{ Id: 0 Gen: 0}" || read["DeathOriginType"]!="0")
                    throw new InvalidDataException("A death value survived the clearing update.");
                if(read.Count!=7)throw new InvalidDataException("Expected seven native fields.");
            }
            Console.WriteLine("Stock parser matched seven terminal-state fields and decoded all seven cleared fields for type "+champion+".");
        }
    }
}
internal static class ArenaStockLifeRegression {
    static void Main(string[] args) {
        CultureInfo.DefaultThreadCurrentCulture=CultureInfo.InvariantCulture;
        NativeTrainingFrames.VerifyDeathFields(args[0],args[1]);
    }
}
