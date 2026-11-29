using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;
using StunNetwork;

internal static partial class NativeTrainingFrames
{
    internal static void ExerciseStockFrames(string game)
    {
        GameValue.InitializeConverters();
        string path=Path.Combine(game,@"Battlerite\NetworkStructure.bin");
        var types=new[]{1422481252,1463164578,467463015,1606711539,1,StockWarAxe,StockWarAxeSecond,StockBloodAxe};
        var rows=NativeArenaSchemas.Load(path,types.Concat(ThornEffects).Concat(new[]{ThornChannel,ThornProjectile,ThornBarbs,1447505334,1029498819,34,1902894321,84456417,46,1054338869}).ToArray());
        var wire=ArenaWireTypes(path);
        var owner=new GameObjectId(20,1);
        var targets=new[]{new GameObjectId(26,1),new GameObjectId(38,3)};
        foreach(int travel in new[]{46,1054338869})foreach(int? duration in new int?[]{42,null}){
            var effect=new ArenaBakkoStatus{Type=travel,Object=targets[0],Update=true,HasEndpoint=true,
                Endpoint=new Vector2(1,2),LeapDirection=new Vector2(1,0),TravelDurationHundredths=duration};
            var bits=new Bits();ArenaWriteSwing(bits,rows,wire,effect);
            var input=ExtractEntry(bits);
            Check(!input.ReadBoolean() && input.ReadRangedInteger(0,1023)==26,"Searing travel update identity");
            int sourceAbility;
            var fields=ReadStockFields(ref input,rows[travel],null,out sourceAbility);
            Check(fields.ContainsKey("Duration")==duration.HasValue &&
                (!duration.HasValue || Math.Abs((float)fields["Duration"]-.42)<.0001),"retarget duration");
            Check(((Vector2)fields["TargetPosition"]-effect.Endpoint).Length()<.02 &&
                ((Vector2)fields["Direction"]-effect.LeapDirection.Value).Length()<.02 &&
                input.ReadBoolean() && input.Position==input.LengthBits,"retarget position, direction or component alignment");
        }
        Console.WriteLine("Retail decoder verified short and full-distance retarget updates for both Searing travel objects.");
        foreach(int champion in new[]{1422481252,1463164578,467463015,1606711539,1})
        for(int phase=0;phase<3;phase++) {
            var hero=new ArenaActor{Entity=20,Generation=1,Position=new Vector2(2.5f,-1.5f)};
            var e=new Bits();
            var cast=new ArenaCastState{Index=phase==2?-1:0,AbilityWire=wire[StockWarAbility],
                Elapsed=phase==0?.22:.1,Post=phase==1,CastCount=phase==0?2:3};
            ArenaWriteVitalsEntry(e,rows,hero,new ArenaVitals{Type=champion,Health=99.5,Energy=36,Charges=2,
                Aim=new Vector2(.6f,.8f),CommandTime=4.25f,Cast=cast});
            var input=ExtractEntry(e);
            Check(!input.ReadBoolean() && input.ReadRangedInteger(0,1023)==20,"actor update");
            int castWire;var v=ReadStockFields(ref input,rows[champion],null,out castWire);
            Check((float)v["Health"]==99.5f && (float)v["Energy"]==36f && (int)v["Rage"]==2,"HP, energy or rage");
            Check(castWire==(phase==2?0:wire[StockWarAbility]) && (int)v["CastingAbilityIndex"]==cast.Index &&
                (bool)v["IsCasting"]==(phase!=2) && (bool)v["IsPostCasting"]==(phase==1) &&
                (bool)v["CastingAbilityIsCasting"]==(phase==0) && (bool)v["CastingAbilityIsPostCasting"]==(phase==1) &&
                Math.Abs((float)v["CastingAbilityCastTime"]-(phase==0?.22:0))<.0001 &&
                Math.Abs((float)v["CastingAbilityPostCastTime"]-(phase==1?.1:0))<.0001 &&
                (int)v["AbilityCastCount"]==cast.CastCount,"recorded cast-phase fields");
            var aim=(Vector2)v["AimDirectionOffset"];
            Check(Math.Abs(aim.X-.6)<.0001 && Math.Abs(aim.Y-.8)<.0001 && (float)v["LastCommandTime"]==4.25f,"aim or command time");
            Check(input.ReadBoolean() && input.ReadBoolean() && input.ReadBoolean(),"transform flags");
            Check(input.ReadFloat()==2.5f && input.ReadFloat()==-1.5f && input.Position==input.LengthBits,"transform and field alignment");
            if(phase==2)Console.WriteLine("Retail row "+champion+" decoded HP 99.5, energy 36, rage 2, aim (0.6,0.8), command time 4.25, position (2.5,-1.5) and windup/postcast/clear.");
        }
        foreach(bool alt in new[]{false,true})foreach(bool hit in new[]{false,true}) {
            var swing=new ArenaSwing{Object=new GameObjectId(500,4),Owner=owner,Team=2,Alternate=alt,
                Targets=hit?targets:new GameObjectId[0]};
            var e=new Bits();ArenaWriteSwing(e,rows,wire,swing);
            var input=ExtractEntry(e);
            Check(input.ReadBoolean(),"spawn header");
            var id=ReadId(ref input);
            Check(id.Index==500 && id.Generation==4 && input.ReadRangedInteger(0,16383)==wire[alt?StockWarAxeSecond:StockWarAxe],"object or type");
            int ability;var v=ReadStockFields(ref input,rows[alt?StockWarAxeSecond:StockWarAxe],hit?targets:null,out ability);
            Check((int)v["Team"]==2 && (GameObjectId)v["Owner"]==owner && ability==wire[alt?StockWarSecondAbility:StockWarAbility],"team, caster or source ability "+v["Team"]+" / "+v["Owner"]+" / "+ability+" expected "+owner+" "+wire[alt?StockWarSecondAbility:StockWarAbility]);
            Check(v.ContainsKey("TargetsHit")==hit && !input.ReadBoolean() && input.Position==input.LengthBits,"end of swing state");
        }
        var remove=new Bits();ArenaWriteRemovals(remove,targets);
        var delete=new NetBufferIn(remove.Bytes(),remove.Length,0);
        Check(delete.ReadRangedInteger(0,32)==2,"despawn count");
        foreach(var target in targets) Check(ReadId(ref delete)==target && !delete.ReadBoolean(),"despawn generation or data");
        Check(delete.Position==delete.LengthBits,"despawn end");
        Console.WriteLine("Both original War Axe cast objects decoded cleanly on hit and miss. Native GameValueSerializer read both hit targets, including generation 3. Destruction objects preserved generations.");
        for(int phase=0;phase<3;phase++)foreach(bool hit in new[]{false,true}) {
            var swing=new ArenaMeleeSwing{Type=ThornEffects[phase],Ability=ThornAbilities[phase],Object=new GameObjectId(61,1),Team=1,Owner=owner,ServerSeconds=19.19,
                GrippedTarget=hit && phase==2?(GameObjectId?)targets[0]:null,Targets=hit?targets:new GameObjectId[0]};
            var e=new Bits();ArenaWriteSwing(e,rows,wire,swing);var input=ExtractEntry(e);
            Check(input.ReadBoolean() && ReadId(ref input)==swing.Object && input.ReadRangedInteger(0,16383)==wire[ThornEffects[phase]],"Root Claw object");
            int ability;var v=ReadStockFields(ref input,rows[ThornEffects[phase]],hit?targets:null,out ability);
            Check(ability==wire[ThornAbilities[phase]] && (GameObjectId)v["Owner"]==owner && (int)v["Team"]==1 &&
                Math.Abs((float)v["ServerCreateTime"]-19.19)<.001 && v.ContainsKey("TargetsHit")==hit &&
                v.ContainsKey("GrippedTarget")==swing.GrippedTarget.HasValue &&
                (!swing.GrippedTarget.HasValue || (GameObjectId)v["GrippedTarget"]==targets[0]) &&
                !input.ReadBoolean() && input.Position==input.LengthBits,"Root Claw source, clock, victims and gripped target");
        }
        Console.WriteLine("Retail reader decoded all three Thorn Root Claw release entities on hit/miss and the separate GrippedTarget for Root Grip.");
        var projectile=new ArenaProjectile{Object=new GameObjectId(264,1),Owner=owner,Start=new Vector2(15.81f,25.68f),
            Heading=new Vector2(-.82f,-.55f),Range=9.3,ServerSeconds=53.10,Charges=3,Team=2};
        var shot=new Bits();ArenaWriteProjectile(shot,rows,wire,projectile);
        var fly=ExtractEntry(shot);
        Check(fly.ReadBoolean() && ReadId(ref fly)==projectile.Object && fly.ReadRangedInteger(0,16383)==wire[StockBloodAxe],"projectile identity");
        int source;var state=ReadStockFields(ref fly,rows[StockBloodAxe],null,out source);
        var start=(Vector2)state["StartPosition"];var direction=(Vector2)state["Direction"];
        Check(source==wire[StockBloodAbility] && (GameObjectId)state["Owner"]==owner && (GameObjectId)state["OriginalOwner"]==owner &&
            (int)state["RageOnCast"]==3 && (int)state["Team"]==2 && Math.Abs((float)state["Range"]-9.3)<.001 &&
            Math.Abs((float)state["ServerCreateTime"]-53.1)<.001 && (start-projectile.Start).Length()<.001 &&
            (direction-projectile.Heading).Length()<.001 && !fly.ReadBoolean() && fly.Position==fly.LengthBits,"original Blood Axe spawn values");
        projectile.DireThorns=true;projectile.Range=8.5;shot=new Bits();ArenaWriteProjectile(shot,rows,wire,projectile);
        fly=ExtractEntry(shot);
        Check(fly.ReadBoolean() && ReadId(ref fly)==projectile.Object && fly.ReadRangedInteger(0,16383)==wire[ThornProjectile],"Dire projectile id");
        state=ReadStockFields(ref fly,rows[ThornProjectile],null,out source);
        Check(source==wire[ThornVolleyAbility] && !state.ContainsKey("RageOnCast") && (float)state["Range"]==8.5f &&
            (GameObjectId)state["OriginalOwner"]==owner && !fly.ReadBoolean() && fly.Position==fly.LengthBits,"Dire projectile source and range");
        foreach(bool applied in new[]{false,true}) {
            var status=new ArenaThornStatus{Object=projectile.Object,Owner=owner,Team=1,Debuff=applied,
                Duration=applied?4:.7,ServerSeconds=96.37,Target=applied?targets[0]:owner};
            var bytes=new Bits();ArenaWriteSwing(bytes,rows,wire,status);var f=ExtractEntry(bytes);
            int type=applied?ThornBarbs:ThornChannel;
            Check(f.ReadBoolean() && ReadId(ref f)==projectile.Object && f.ReadRangedInteger(0,16383)==wire[type],"Dire status id");
            var values=ReadStockFields(ref f,rows[type],null,out source);
            Check(source==wire[ThornVolleyAbility] && (GameObjectId)values["Owner"]==owner && (GameObjectId)values["Target"]==status.Target &&
                Math.Abs((float)values["Duration"]-status.Duration)<.001 && !f.ReadBoolean() && f.Position==f.LengthBits,"status target/timer");
        }
        Console.WriteLine("Retail reader decoded Dire Thorns' original channel, projectile and 4s Barbs entity.");
        foreach(int type in new[]{1447505334,1029498819,34,1902894321}) {
            bool dash=type==1029498819,shield=type==1447505334;
            var status=new ArenaBakkoStatus{Type=type,Ability=shield?1445018825:1546404495,Object=projectile.Object,
                Target=shield||dash?owner:targets[0],Owner=owner,Team=1,ServerSeconds=66.28,
                Duration=shield?1.5:dash?.5:type==34?.45:.36,Endpoint=new Vector2(-28.81f,-1.34f)};
            var bytes=new Bits();ArenaWriteSwing(bytes,rows,wire,status);var f=ExtractEntry(bytes);
            Check(f.ReadBoolean() && ReadId(ref f)==status.Object && f.ReadRangedInteger(0,16383)==wire[type],"Bakko status identity");
            var v=ReadStockFields(ref f,rows[type],null,out source);
            Check(source==wire[status.Ability] && (GameObjectId)v["Target"]==status.Target && (GameObjectId)v["Owner"]==owner &&
                Math.Abs((float)v["Duration"]-status.Duration)<.001 && (!dash||((Vector2)v["TargetPosition"]-status.Endpoint).Length()<.001) &&
                !f.ReadBoolean() && f.Position==f.LengthBits,"Bakko shield/dash/carry/stun fields");
            if(!dash)continue;
            bytes=new Bits();status.Update=true;status.Companion=targets[0];ArenaWriteSwing(bytes,rows,wire,status);f=ExtractEntry(bytes);
            Check(!f.ReadBoolean() && f.ReadRangedInteger(0,1023)==(int)status.Object.Index,"carry bound to current dash");
            v=ReadStockFields(ref f,rows[type],null,out source);
            Check((GameObjectId)v["TravelingCompanion"]==targets[0]&&!f.ReadBoolean()&&f.Position==f.LengthBits,"captured companion update");
        }
        foreach(bool dire in new[]{false,true}) {
            projectile.DireThorns=dire;projectile.Redirect=true;projectile.ReflectSeconds=.06;
            var bytes=new Bits();ArenaWriteProjectile(bytes,rows,wire,projectile);var f=ExtractEntry(bytes);
            Check(!f.ReadBoolean() && f.ReadRangedInteger(0,1023)==(int)projectile.Object.Index,"redirection is same projectile");
            var v=ReadStockFields(ref f,rows[dire?ThornProjectile:StockBloodAxe],null,out source);
            Check((GameObjectId)v["Owner"]==owner && (int)v["Team"]==2 && Math.Abs((float)v["ReflectTime"]-.06)<.001 &&
                !v.ContainsKey("OriginalOwner") && !f.ReadBoolean() && f.Position==f.LengthBits,"redirection changed owner while preserving original owner");
        }
        Check(rows.EffectWidth==12 && rows.ReflectEffectCode==686,"actual v409 impact 685 and current v410 GUID registry");
        foreach(bool reflected in new[]{false,true}) {
            var fx=new ArenaBakkoStatus{Type=84456417,Owner=owner,Target=owner,Object=projectile.Object,
                ServerSeconds=106.1,ReflectImpact=reflected,ImpactHeading=new Vector2(.95f,-.3f)};
            var bytes=new Bits();ArenaWriteSwing(bytes,rows,wire,fx);var f=ExtractEntry(bytes);
            Check(f.ReadBoolean() && ReadId(ref f)==fx.Object && f.ReadRangedInteger(0,16383)==wire[fx.Type],"actual guard impact effect event");
            var v=ReadStockFields(ref f,rows[fx.Type],null,out source);
            Check((int)v["Effect"]==(reflected?rows.ReflectEffectCode:rows.StunEffectCode)-1 && (bool)v["PlayInUpdate"] &&
                (GameObjectId)v["Target"]==owner && !f.ReadBoolean() && f.Position==f.LengthBits,"native effect asset, activation and target");
            var shield=new ArenaBakkoStatus{Type=1447505334,Object=targets[0],Update=true,ReflectImpact=reflected,ImpactEvent=fx.Object};
            bytes=new Bits();ArenaWriteSwing(bytes,rows,wire,shield);f=ExtractEntry(bytes);
            Check(!f.ReadBoolean() && f.ReadRangedInteger(0,1023)==(int)shield.Object.Index,"impact attached to live shield");
            v=ReadStockFields(ref f,rows[shield.Type],null,out source);
            Check((GameObjectId)v[reflected?"ReflectEffectId":"MeleeEffectId"]==fx.Object && !f.ReadBoolean() && f.Position==f.LengthBits,"impact event reference");
        }
        Console.WriteLine("Genuine Bulwark reflect and melee event GUID indices, native activation flag and shield event links verified.");
        Console.WriteLine("Retail reader decoded Bulwark, Shield Dash, grabbed target, stun, and same-entity owner transfer on both reflectable projectiles.");
        foreach(bool isHit in new[]{true,false}){
            var stop=new ArenaProjectileStop{Object=projectile.Object,FlightSeconds=isHit?.06781387329f:.33949279785f,
                Target=isHit?(GameObjectId?)targets[0]:null};
            var payload=new Bits();ArenaWriteCombatRemovals(payload,null,new[]{stop});
            var input=new NetBufferIn(payload.Bytes(),payload.Length,0);
            Check(input.ReadRangedInteger(0,32)==1 && ReadId(ref input)==projectile.Object && input.ReadBoolean() &&
                input.Position>0,"projectile destroy header");
            var realTableCopy=input;
            var assembly=typeof(GameClient).Assembly;
            var poolsType=assembly.GetType("Gameplay.DataTableSystem");
            var pools=Activator.CreateInstance(poolsType,CheckFlags,null,new object[]{16,64,16,false,"Impact audit"},null);
            var tableType=assembly.GetType("Gameplay.DataTable");
            var table=Activator.CreateInstance(tableType,CheckFlags,null,new[]{pools,(object)new GameObjectTypeId(0)},null);
            var inner=Activator.CreateInstance(assembly.GetType("Gameplay.GameDataInner"),true);
            object[] decode={inner,table,realTableCopy,null,null};
            tableType.GetMethod("Deserialize",CheckFlags).Invoke(null,decode);
            realTableCopy=(NetBufferIn)decode[2];
            var read=tableType.GetMethods(CheckFlags).Single(m=>m.Name=="Get" && !m.IsGenericMethod && m.GetParameters().Length==1 && m.GetParameters()[0].ParameterType==typeof(int));
            bool stockMiss=(bool)assembly.GetType("#f.#Lo").GetMethod("#Tn",CheckFlags).Invoke(null,new[]{table});
            Check(stockMiss==!isHit && realTableCopy.Position==realTableCopy.LengthBits,"original effect helper miss classification");
            Check((float)(GameValue)read.Invoke(table,new object[]{-845891075})==stop.FlightSeconds,"stock table's impact time");
            if(isHit)Check((GameObjectId)(GameValue)read.Invoke(table,new object[]{-2094430326})==targets[0],"stock table's target");
            Check(!input.ReadBoolean() && input.ReadInt32()==2,"untyped two-entry impact table");
            if(isHit) Check(input.ReadInt32()==-2094430326 && input.ReadByte()==6 && ReadId(ref input)==targets[0],"hit target");
            Check(input.ReadInt32()==-845891075 && input.ReadByte()==4,"projectile elapsed type");
            input.ReadPadBits();Check(input.ReadFloat()==stop.FlightSeconds,"elapsed raw seconds");
            if(!isHit)Check(input.ReadInt32()==-1913042087 && input.ReadByte()==1 && input.ReadBoolean(),"range miss");
            Check(input.Position==input.LengthBits,"end of destroy table");
        }
        Console.WriteLine("Original Blood Axe fields matched captured spawn 264/1 and both terminal record layouts. Native readers consumed the full payload.");
    }
    static NetBufferIn ExtractEntry(Bits data)
    {
        var world=new NetBufferIn(data.Bytes(),data.Length,0);
        int n=world.ReadRangedInteger(0,16383);
        return new NetBufferIn(world.ReadBytes((n+7)/8),n,0);
    }
    const BindingFlags CheckFlags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    static GameObjectId ReadId(ref NetBufferIn input)
    {
        var read=typeof(GameClient).Assembly.GetType("#vNb.#e6b").GetMethod("DeserializeGameObject",CheckFlags);
        object[] args={input,1023};var id=(GameObjectId)read.Invoke(null,args);input=(NetBufferIn)args[0];return id;
    }
    static Dictionary<string,GameValue> ReadStockFields(ref NetBufferIn input,NativeArenaSchemas.Row row,
        GameObjectId[] expectedTargets,out int ability)
    {
        ability=0;var values=new Dictionary<string,GameValue>();
        var lists=new GenericListSystem<GameValue,GameValueType>(1,16,64,1,16,false,"stock wire regression");
        var de=typeof(GameClient).Assembly.GetType("Gameplay.GameValueSerializer").GetMethod("Deserialize",CheckFlags);
        var labels=new Dictionary<int,string>();
        foreach(string s in new[]{"Health","Energy","Rage","LastCommandTime","AimDirectionOffset","Team","Owner","AbilityType","TargetsHit",
            "PlayInUpdate","Effect","ReflectEffectId","MeleeEffectId","ReflectTime","TravelingCompanion","TargetPosition","Duration","Target","GrippedTarget","RageOnCast","OriginalOwner","Range","StartPosition","Direction","ServerCreateTime",
            "CastingAbilityIndex","CastingAbilityType","IsCasting","IsPostCasting","CastingAbilityIsCasting","CastingAbilityIsPostCasting",
            "CastingAbilityCastTime","CastingAbilityPostCastTime","AbilityCastCount"})
            labels[StunShared.MurMurHash3.Hash(s)]=s;
        Check(input.ReadBoolean()&&!input.ReadBoolean(),"public state header");
        int start=0;
        foreach(int end in row.Ends){
            bool included=start==0 || input.ReadBoolean();
            for(int i=start;included && i<end;i++){
                if(Array.IndexOf(row.Skip,i)>=0 || !input.ReadBoolean())continue;
                object field=row.Descriptors[i];
                string name=labels[(int)NativeArenaSchemas.Field(field,"System.Int32","#a")];
                if(name=="AbilityType" || name=="CastingAbilityType"){ability=input.ReadRangedInteger(0,16383);continue;}
                if(name=="Effect"){values[name]=GameValue.Create(input.ReadRangedInteger(-1,3294));continue;}
                var original=(GameValue)NativeArenaSchemas.Field(field,"Gameplay.GameValue","#a");
                object[] args={null,input,original,NativeArenaSchemas.Field(field,"Gameplay.GameValue","#b"),
                    NativeArenaSchemas.Field(field,"Gameplay.GameValue","#c"),original,
                    NativeArenaSchemas.Field(field,"Gameplay.GameValueType","#a"),NativeArenaSchemas.Field(field,"System.Int32","#b"),
                    original,null,lists,true,true};
                Check((bool)de.Invoke(null,args),"retail decode "+name);
                input=(NetBufferIn)args[1];
                var result=(GameValue)args[2];values.Add(name,result);
                if(name=="TargetsHit"){
                    var get=lists.GetType().GetMethod("GetList",CheckFlags);
                    var nativeList=get.Invoke(lists,new object[]{(GenericListId)result});
                    Check((int)nativeList.GetType().GetProperty("Count").GetValue(nativeList,null)==expectedTargets.Length,"target count");
                    for(int j=0;j<expectedTargets.Length;j++){
                        var value=(GameValue)nativeList.GetType().GetProperty("Item").GetValue(nativeList,new object[]{j});
                        Check((GameObjectId)value==expectedTargets[j],"hit list entity "+j);
                    }
                }
            }
            start=end;
        }
        return values;
    }
    static void Check(bool p,string label){if(!p)throw new InvalidDataException(label);}
}
internal static class StockFrameChecks
{
    static void Main(string[] args){NativeTrainingFrames.ExerciseStockFrames(args[0]);}
}
