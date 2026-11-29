using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using StunNetwork;

// Use the installed game's descriptor order, ranges, precision and value reader.
// In a typed destruction table only SyncType.All fields have presence bits.
public static class RetailRemovalReader
{
    const BindingFlags All=BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
    static readonly Assembly Game=typeof(GameClient).Assembly;
    static readonly MethodInfo Deserialize=Game.GetType("Gameplay.GameValueSerializer").GetMethod("Deserialize",All);
    static object Field(object row,string type,string name)
    {
        return row.GetType().GetFields(All).Single(f=>f.Name==name && f.FieldType.FullName==type).GetValue(row);
    }
    static object Value(GameValue v,object net,GenericListSystem<GameValue,GameValueType> lists)
    {
        switch(v.Type){
            case GameValueType.Bool:return (bool)v;
            case GameValueType.Int:return (int)v;
            case GameValueType.Byte:return (byte)v;
            case GameValueType.Short:return (short)v;
            case GameValueType.Long:return (long)v;
            case GameValueType.ULong:return (ulong)v;
            case GameValueType.Float:return (float)v;
            case GameValueType.Vector2:var p=(MathCore.Vector2)v;return new[]{p.X,p.Y};
            case GameValueType.GameObjectId:var id=(GameObjectId)v;return new[]{id.Index,(uint)id.Generation};
            case GameValueType.GameObjectTypeId:return 1+(int)net.GetType().GetMethod("#iOb",All).Invoke(net,new object[]{(GameObjectTypeId)v});
            case GameValueType.GameValueList:
                var items=lists.GetList((GenericListId)v);
                var result=new List<object>();
                for(int i=0;i<items.Count;i++)result.Add(Value(items[i],net,lists));
                return result;
            default:return v.ToString();
        }
    }
    static object Decode(object registry,object net,string line)
    {
        var parts=line.Split(' ');
        int wire=int.Parse(parts[0]),length=int.Parse(parts[1]),start=int.Parse(parts[2]);
        var data=Convert.FromBase64String(parts[3]);
        if(start<0 || start>length || length>8*data.Length)throw new InvalidDataException("Invalid bit extent");
        var buffer=new NetBufferIn(data,length,0);buffer.Position=start;
        if(wire<1 || wire>(int)net.GetType().GetMethod("#8Nb",All).Invoke(net,null))
            throw new InvalidDataException("Unknown destruction table "+wire);
        var rowId=net.GetType().GetMethod("#gOb",All).Invoke(net,new object[]{wire-1});
        object[] lookup={rowId,null};
        if(!(bool)registry.GetType().GetMethod("TryGetGameObject",All).Invoke(registry,lookup))
            throw new InvalidDataException("Unknown destruction table "+wire);
        var fields=new List<object>();
        var lists=new GenericListSystem<GameValue,GameValueType>(1,16,64,1,16,false,"Replay destruction fields");
        foreach(var slot in (Array)Field(lookup[1],"#vNb.#TOb[]","#a")){
            if(Convert.ToInt32(Field(slot,"Gameplay.DataIO.SyncType","#a"))!=2)continue;
            if(buffer.Position>=length)throw new EndOfStreamException();
            if(!buffer.ReadBoolean())continue;
            var def=(GameValue)Field(slot,"Gameplay.GameValue","#a");
            object[] args={net,buffer,new GameValue{Type=def.Type},Field(slot,"Gameplay.GameValue","#b"),
                Field(slot,"Gameplay.GameValue","#c"),def,Field(slot,"Gameplay.GameValueType","#a"),
                Field(slot,"System.Int32","#b"),new GameValue(),null,lists,false,true};
            if(!(bool)Deserialize.Invoke(null,args))throw new InvalidDataException("Unsupported destruction value "+def.Type);
            buffer=(NetBufferIn)args[1];
            if(buffer.Position>length)throw new EndOfStreamException();
            fields.Add(new object[]{Field(slot,"System.Int32","#a"),(int)def.Type,Value((GameValue)args[2],net,lists)});
        }
        return new{end=buffer.Position,fields};
    }
    public static void Run(string path)
    {
        System.Threading.Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        GameValue.InitializeConverters();
        object registry;
        using(var file=File.OpenRead(path))
            registry=Game.GetType("Gameplay.DataIO.DataIO").GetMethod("#4ic",All,null,new[]{typeof(Stream)},null).Invoke(null,new object[]{file});
        object net=Activator.CreateInstance(Game.GetType("#vNb.#DPb"),All,null,new[]{registry,null},null);
        var json=new JavaScriptSerializer();
        string line;
        while((line=Console.ReadLine())!=null){
            try{Console.WriteLine(json.Serialize(Decode(registry,net,line)));}
            catch(Exception ex){Console.WriteLine(json.Serialize(new{error=ex.GetBaseException().Message}));}
        }
    }
}
