using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Gameplay;
using Gameplay.GameObjects;
using StunNetwork;
internal static class ArenaDeathStudy {
    const BindingFlags All=BindingFlags.Static|BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static readonly MethodInfo Decode=typeof(GameClient).Assembly.GetType("Gameplay.GameValueSerializer").GetMethod("Deserialize",All);
    static readonly GenericListSystem<GameValue,GameValueType> Lists=new GenericListSystem<GameValue,GameValueType>(1,16,64,1,16,false,"Arena stock observation");
    static readonly string[] Keys={"Health","Shield","MaxRecoveryHealth","TimeOfDeath","IsDead","DeathOwner","DeathOriginType","DeathForceStrength","DeathOriginPosition","IsUntargetable","IsInvulnerable","IsHidden","IsMounted","CurrentRound","CharacterId","Character","ControlledObject","LastWinningTeam","ServerCreateTime"};
    static readonly Dictionary<int,string> Labels=Keys.Concat(new[]{"IsCasting","IsPostCasting","AbilityIsCasting","AbilityIsPostCasting",
        "AbilityCastCount","CastingAbilityType","CastingAbilityCastTime","AimDirection","AimDirectionOffset","Energy","Position",
        "IsUnHitable","IsImmaterial","IsTravelling","IsMovementImpaired","IsMovementControlled","MovementSpeed","InputDirection","OriginalInputDirection","Velocity","VisionRange","CastingAbilityIsCasting","CastingAbilityIsPostCasting",
        "CastingAbilityPostCastTime","Rage","MaxRage","Team"}).ToDictionary(k=>StunShared.MurMurHash3.Hash(k),k=>k);
    static int failed,ok,pub,priv;
    internal static void Fields(ref NetBufferIn reader,NativeArenaSchemas.Row row,Dictionary<string,string> output,
                                Dictionary<int,string> labels=null,bool preciseVectors=false) {
        if(!reader.ReadBoolean())return;
        bool local=reader.ReadBoolean();int begin=0;
        if(local)priv++;else pub++;
        foreach(int end in row.Ends) {
            if(begin!=0 && !reader.ReadBoolean()){begin=end;continue;}
            for(int i=begin;i<end;i++){
                var field=row.Descriptors[i];
                int sync=Convert.ToInt32(NativeArenaSchemas.Field(field,"Gameplay.DataIO.SyncType","#a"));
                if(sync!=2 && sync!=(local?1:8))continue;
                if(!reader.ReadBoolean())continue;
                string key;(labels??Labels).TryGetValue((int)NativeArenaSchemas.Field(field,"System.Int32","#a"),out key);
                var original=(GameValue)NativeArenaSchemas.Field(field,"Gameplay.GameValue","#a");
                object value;
                // The retail GameValueSerializer returns false without consuming any
                // bits for ModificationId. Full snapshots may mark this default slot.
                if(original.Type==GameValueType.ModificationId)continue;
                if(original.Type==GameValueType.GameObjectTypeId)value=reader.ReadRangedInteger(0,16383);
                else if(original.Type==GameValueType.EffectAsset && row.EffectAssets!=null){
                    int code=reader.ReadRangedInteger(0,row.EffectAssets.Length-1);
                    value=row.EffectAssets[code];
                }
                else{
                    object[] args={null,reader,original,NativeArenaSchemas.Field(field,"Gameplay.GameValue","#b"),NativeArenaSchemas.Field(field,"Gameplay.GameValue","#c"),
                                   original,NativeArenaSchemas.Field(field,"Gameplay.GameValueType","#a"),NativeArenaSchemas.Field(field,"System.Int32","#b"),original,null,Lists,true,true};
                    if(!(bool)Decode.Invoke(null,args))throw new FormatException("Unsupported native field "+i+" "+original.Type);
                    reader=(NetBufferIn)args[1];value=args[2];
                    if(preciseVectors && key!=null && original.Type==GameValueType.Vector2){
                        var vector=(MathCore.Vector2)(GameValue)value;
                        var culture=System.Globalization.CultureInfo.InvariantCulture;
                        value="{X:"+vector.X.ToString("R",culture)+" Y:"+vector.Y.ToString("R",culture)+"}";
                    }
                    if(key!=null && original.Type==GameValueType.GameValueList){
                        var items=new List<string>();
                        foreach(var item in Lists.GetList((GenericListId)(GameValue)value))items.Add(item.ToString());
                        value=string.Join(",",items);
                    }
                }
                if(key!=null)output.Add(key,value.ToString());
            }
            begin=end;
        }
        if(reader.Position>reader.LengthBits)throw new InvalidDataException("Native reader exceeded entry length.");
    }
    static bool SkipRemovalData(ref NetBufferIn input) {
        if(input.ReadBoolean())return false;
        int count=input.ReadInt32();if(count<0 || count>128)return false;
        for(int i=0;i<count;i++) {
            input.ReadInt32();var type=(GameValueType)input.ReadByte();
            if(type==GameValueType.GameObjectTypeId){input.ReadRangedInteger(0,16383);continue;}
            var original=new GameValue{Type=type};
            object[] args={null,input,original,null,null,null,null,2,new GameValue(),null,Lists,false,true};
            try {if(!(bool)Decode.Invoke(null,args))return false;}
            catch{return false;}
            input=(NetBufferIn)args[1];
        }
        return true;
    }
    static int Main(string[] args) {
        GameValue.InitializeConverters();
        var wire=new Dictionary<int,int>{{8071,1463164578},{2612,467463015},{8821,1606711539},{1,1}};
        var schemas=NativeArenaSchemas.Load(args[0],wire.Values.ToArray());
        var actors=new Dictionary<int,int>();var generations=new Dictionary<int,int>();
        using(var input=new BinaryReader(File.OpenRead(args[1]))) {
            int header=input.ReadInt32();input.BaseStream.Position+=(header+7)/8;
            while(input.BaseStream.Position<input.BaseStream.Length){
                int category=input.ReadByte();input.ReadSingle();input.ReadSingle();int bits=input.ReadInt32();
                var bytes=input.ReadBytes((bits+7)/8);if(category!=2||bytes.Length<8||bytes[0]!=65)continue;
                var envelope=new NetBufferIn(bytes,bits,24);
                if(!envelope.ReadBoolean())continue;
                int tick=envelope.ReadRangedInteger(0,131071),ms=envelope.ReadRangedInteger(0,4194303);
                int destroy=envelope.ReadRangedInteger(0,63);bool skip=false;
                for(int i=0;i<destroy;i++){
                    int id=envelope.ReadRangedInteger(0,1023),g=envelope.ReadRangedInteger(0,255);
                    if(actors.ContainsKey(id)){Console.WriteLine(tick+"\t"+ms+"\t"+id+"\t"+g+"\t"+actors[id]+"\tREMOVE");actors.Remove(id);}
                    if(envelope.ReadBoolean() && !SkipRemovalData(ref envelope)){skip=true;break;}
                }
                if(skip)continue;
                int count=envelope.ReadRangedInteger(0,1023);
                for(int i=0;i<count;i++) {
                    int length=envelope.ReadRangedInteger(0,16383);var e=new NetBufferIn(envelope.ReadBytes((length+7)/8),length,0);
                    bool spawn=e.ReadBoolean();int index=e.ReadRangedInteger(0,1023),kind;
                    if(spawn){
                        int gen=e.ReadRangedInteger(0,255),w=e.ReadRangedInteger(0,16383);if(args.Length>2 && tick>=5974 && tick<=5982)Console.Error.WriteLine("KILL_SPAWN "+tick+" "+index+" "+gen+" "+w);if(!wire.TryGetValue(w,out kind)){actors.Remove(index);continue;}
                        actors[index]=kind;generations[index]=gen;
                    }
                    if(!actors.TryGetValue(index,out kind))continue;
                    var fields=new Dictionary<string,string>();
                    try{Fields(ref e,schemas[kind],fields);ok++;}
                    catch(Exception ex){failed++;if(failed<7)Console.Error.WriteLine("Failed "+tick+" actor "+index+" "+ex.GetBaseException().Message);}
                    if(spawn || fields.Count>0)Console.WriteLine(tick+"\t"+ms+"\t"+index+"\t"+generations[index]+"\t"+kind+"\t"+(spawn?"SPAWN":"UPDATE")+"\t"+string.Join("|",fields.Select(p=>p.Key+"="+p.Value)));
                }
            }
        }
        Console.Error.WriteLine("Decoded="+ok+" failed="+failed+" local="+priv+" public="+pub);return 0;
    }
}
