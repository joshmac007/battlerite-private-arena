using System;
using System.Globalization;
using System.IO;
using Gameplay;
using Gameplay.GameObjects;

// Read-only QA for local and remote ability-system children in the running retail client.
public static partial class TrainingWireProfile
{
    static StreamWriter stockSlots,stockCasts,stockBar;
    static int lastAbilityBarTick=-1;
    public static void ObserveStockAbilityBar(BloodGUI.Data_AbilityBar data,object binding){
        if(mixedSeat<0 || mixedSeat>=mixedCount || mixedTick<=0 || lastAbilityBarTick==mixedTick || data.Abilities==null)return;
        lastAbilityBarTick=mixedTick;
        if(stockBar==null)stockBar=LogFile("mixed-owner-hud.csv","tick,actor,slot,id,icon,cooldownTime,cooldownFill");
        foreach(var a in data.Abilities){
            if(a.SlotIndex<0 || a.SlotIndex>6)continue;
            stockBar.WriteLine(string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4},{5:R},{6:R}",
                mixedTick,mixedIds[mixedSeat],a.SlotIndex,a.Id,a.Icon!=null?1:0,a.CooldownTime??-1,a.CooldownFill??-1));
        }
    }
    static GameValue StockServerField(object tables,StateTableId row,string name){
        var type=tables.GetType();
        var lookup=type.GetMethod("#2Yb",Any,null,new[]{typeof(StateTableId),typeof(int),typeof(int).MakeByRefType()},null);
        object[] query={row,StunShared.MurMurHash3.Hash(name),0};
        if(!(bool)lookup.Invoke(tables,query))throw new InvalidDataException("Unregistered ability field "+name);
        return (GameValue)Call(tables,"#PXb",(int)query[2],true);
    }
    static int lastOwnerCastType=-1;
    static bool ownerHudCapture;
    static readonly System.Reflection.MethodInfo readListItem=typeof(GameClient).Assembly.GetType("#vNb.#TZb").GetMethod("#KZb",Any,null,new[]{typeof(StateListId),typeof(ushort)},null);
    static readonly System.Reflection.MethodInfo readTableField=typeof(GameClient).Assembly.GetType("#vNb.#50b").GetMethod("#DZb",Any,null,new[]{typeof(StateTableId),typeof(int)},null);
    static GameValue StockRow(object lists,StateListId id,int index){return (GameValue)readListItem.Invoke(lists,new object[]{id,(ushort)index});}
    static GameValue StockValue(object tables,StateTableId id,string key){return (GameValue)readTableField.Invoke(tables,new object[]{id,StunShared.MurMurHash3.Hash(key)});}
    static readonly int[] observedStockSlots={0,1,2,3,4,5,6,8,14,15,16};
    static void ObserveStockSlots(GameClient world,GameObjectId viewer,GameObjectId hero,int tick)
    {
        if(viewer.Index==hero.Index){
            GameObjectTypeId cast=MixedState(world,hero,"CastingAbilityType");int index=MixedState(world,hero,"CastingAbilityIndex");
            if(cast.Id!=lastOwnerCastType){
                lastOwnerCastType=cast.Id;
                if(stockCasts==null)stockCasts=LogFile("mixed-owner-casts.csv","tick,actor,type,index");
                stockCasts.WriteLine(tick+","+hero.Index+","+cast.Id+","+index);
            }
        }
        bool blazeWindow=gripDrill && mixedTypes[mixedSeat]==1 && viewer.Index==hero.Index && tick-mixedFightStart>=230 && tick-mixedFightStart<=315;
        bool whipWindow=whipDrill && viewer.Index==hero.Index && mixedTypes[mixedSeat]==1463164578;
        if(tick%20!=0 && !whipWindow && !blazeWindow && !(viewer.Index==hero.Index && mixedTypes[mixedSeat]==467463015 && tick%5==0) && !(riposteDrill && viewer.Index==212 && hero.Index==212 && tick-mixedFightStart>=270 && tick-mixedFightStart<345))return;
        GameObjectId child=MixedState(world,hero,"AbilityStateSystem");
        if(child.Generation==0)return;
        int valid;if(!TryType(world,child,out valid) || valid!=836664685)return;
        if(stockSlots==null)stockSlots=LogFile("mixed-owner-slots.csv","tick,viewer,hero,slots,abilities,groups,slot,abilityIndex,abilityType,cooldown,predictedEnd,end,charges");
        string stage="counts";
        try {
            var tables=Call(world,"#X1b");
            var lists=Call(tables,"#SYb");
            StateListId slots=MixedState(world,child,"AbilitySlots"), abilities=MixedState(world,child,"Abilities"), groups=MixedState(world,child,"AbilityGroups");
            int ns=Convert.ToInt32(Call(lists,"GetCount",slots)),na=Convert.ToInt32(Call(lists,"GetCount",abilities)),ng=Convert.ToInt32(Call(lists,"GetCount",groups));
            string prefix=tick+","+viewer.Index+","+hero.Index+","+ns+","+na+","+ng+",";
            stockSlots.WriteLine(prefix+"-1,-1,0,0,0,0");if(ns==0 || na==0)return;
            foreach(int i in observedStockSlots) {
                if(i>=ns)continue;
                stage="slot "+i; StateTableId slot=StockRow(lists,slots,i);
                int ai=StockValue(tables,slot,"SlotId");
                if(ai<0 || ai>=na)continue;
                stage="ability "+ai; StateTableId ability=StockRow(lists,abilities,ai);
                var type=(GameObjectTypeId)Field(ability,"Gameplay.GameObjects.GameObjectTypeId","#a");
                float cd=StockValue(tables,ability,"Cooldown");
                float predicted=StockValue(tables,ability,"CooldownEndTime");float end=StockServerField(tables,ability,"CooldownEndTime");
                if(!ownerHudCapture && end>0 && viewer.Index==hero.Index && Array.IndexOf(mixedArgs,"-ownerHudProof")>=0){
                    ownerHudCapture=true;UnityEngine.Application.CaptureScreenshot(ResultFile("native-owner-hotbar.png"));
                }
                int charges=type.Id==1672526758?(int)StockServerField(tables,ability,"Charges"):0;
                stockSlots.WriteLine(prefix+string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3:R},{4:R},{5:R},{6}",i,ai,type.Id,cd,predicted,end,charges));
            }
        } catch(Exception ex) {stockSlots.WriteLine(tick+","+viewer.Index+","+hero.Index+",error,"+stage+" "+ex.GetBaseException().ToString().Replace(Environment.NewLine," "));}
    }
}
